using Microsoft.EntityFrameworkCore;
using Security_firm_project.Data;
using Security_firm_project.Models;

namespace Security_firm_project.Services
{
    /// <summary>
    /// Late check-in detection + notification. A check-in is late when it lands inside the shift it was
    /// recorded for, more than the grace period (appsettings "Attendance:LateGraceMinutes", default 15)
    /// after that shift started. Times are on the Kenya (EAT) clock, the same clock ShiftResolver uses.
    /// Early check-ins (ShiftResolver's early tolerance picks the upcoming shift) are never late.
    /// </summary>
    public static class LateCheckIn
    {
        public const string NotifType = "LateCheckIn";
        public const int DefaultGraceMinutes = 15;

        public static int GraceMinutes(IConfiguration? config)
        {
            var v = config?.GetValue<int?>("Attendance:LateGraceMinutes");
            return v is int g && g >= 0 ? g : DefaultGraceMinutes;
        }

        /// <summary>Minutes late (> grace) for a check-in at <paramref name="eatAt"/> into <paramref name="slot"/>; null when on time, early, or outside the slot.</summary>
        public static int? MinutesLate(ShiftResolver.ShiftSlotOption? slot, DateTime eatAt, int graceMinutes)
        {
            if (slot == null || slot.Start == slot.End) return null;
            var now = eatAt.TimeOfDay;
            // Outside the slot (early check-in before start, or a gap after it ended) is not "late".
            if (!ShiftResolver.InProgress(now, slot.Start, slot.End)) return null;
            // ElapsedSince wraps midnight, so a Night shift 19:00-07:00 checked into at 01:10 is 370 min late.
            var mins = (int)Math.Floor(ShiftResolver.ElapsedSince(now, slot.Start).TotalMinutes);
            return mins > graceMinutes ? mins : null;
        }

        /// <summary>Finds the shift slot the attendance was recorded for (by name) in the resolved shift list.</summary>
        public static ShiftResolver.ShiftSlotOption? SlotFor(ShiftResolver.CurrentShift current, string? shiftName)
        {
            var name = (shiftName ?? current.Name).Trim();
            var slot = current.AvailableShifts?.FirstOrDefault(s => string.Equals(s.Name, name, StringComparison.OrdinalIgnoreCase));
            if (slot == null && string.Equals(current.Name, name, StringComparison.OrdinalIgnoreCase))
                slot = new ShiftResolver.ShiftSlotOption(current.Name, current.Start, current.End);
            return slot;
        }

        public static string ShiftLabel(string name) => name.Contains("shift", StringComparison.OrdinalIgnoreCase) ? name : name + " shift";

        /// <summary>Human lateness: "45 min late", "1 hour late", "2 hours late", "1 hour 20 min late".</summary>
        public static string FormatLate(int minutes)
        {
            if (minutes < 60) return $"{minutes} min late";
            var h = minutes / 60; var m = minutes % 60;
            var hours = h == 1 ? "1 hour" : $"{h} hours";
            return m == 0 ? $"{hours} late" : $"{hours} {m} min late";
        }

        /// <summary>One wording used everywhere (check-in banner, admin + supervisor + guard notifications, audit).</summary>
        public static string Message(string guardName, string propertyName, ShiftResolver.ShiftSlotOption slot, int minutesLate, DateTime checkedInEat, bool holidayHours) =>
            $"{guardName} checked in {FormatLate(minutesLate)} at {propertyName} ({ShiftLabel(slot.Name)}, started {slot.Start:hh\\:mm}, checked in {checkedInEat:HH\\:mm}{(holidayHours ? ", holiday hours" : "")}).";

        /// <summary>
        /// Notifies the org's admins (AdminNotification bell) and the property's supervisors (UserNotification:
        /// Property.SupervisorUserId + supervisors covering the property's zone) and writes an audit entry.
        /// One notification per attendance id (dedup on Link). Never throws.
        /// </summary>
        public static async Task NotifyAsync(Security_firm_projectContext db, ILogger logger, Attendance a, Property property,
            User? guard, ShiftResolver.ShiftSlotOption slot, int minutesLate, bool holidayHours, string actor, DateTime? checkedInEat = null)
        {
            try
            {
                var orgId = guard?.OrganizationId ?? property.OrganizationId;
                var guardName = guard?.Username ?? a.GuardId;
                // Attendance.Timestamp is UTC; Kenya (EAT) is UTC+3 with no DST.
                var msg = Message(guardName, property.Name, slot, minutesLate, checkedInEat ?? a.Timestamp.AddHours(3), holidayHours);
                var adminLink = $"/Admin/Attendance?guardFilter={Uri.EscapeDataString(a.GuardId)}#att-{a.Id}";
                var supLink = $"/Supervisor/Dashboard#late-{a.Id}";

                if (orgId > 0 && !await db.AdminNotifications.AnyAsync(n => n.OrganizationId == orgId && n.Type == NotifType && n.Link == adminLink))
                {
                    db.AdminNotifications.Add(new AdminNotification
                    {
                        OrganizationId = orgId, Type = NotifType, Message = EmergencyExitService.Trunc(msg, 300),
                        Link = adminLink, CreatedBy = EmergencyExitService.Trunc(actor, 120), CreatedAt = DateTime.UtcNow
                    });
                }

                var supIds = new HashSet<int>();
                if (property.SupervisorUserId is int sid) supIds.Add(sid);
                foreach (var id in await PropertySupervisorLinks.SupervisorIdsAsync(db, property.Id)) supIds.Add(id); // covering too
                if (property.ZoneId is int zid)
                    foreach (var id in await db.SupervisorZones.Where(sz => sz.ZoneId == zid).Select(sz => sz.UserId).ToListAsync()) supIds.Add(id);
                var sups = supIds.Count == 0 ? new List<User>() : await db.Users
                    .Where(u => supIds.Contains(u.Id) && u.Role == "Supervisor" && (orgId <= 0 || u.OrganizationId == orgId)).ToListAsync();
                foreach (var s in sups)
                {
                    if (await db.UserNotifications.AnyAsync(n => n.UserId == s.Id && n.Type == NotifType && n.Link == supLink)) continue;
                    db.UserNotifications.Add(new UserNotification
                    {
                        OrganizationId = orgId > 0 ? orgId : (s.OrganizationId ?? 0), UserId = s.Id, Type = NotifType,
                        Message = EmergencyExitService.Trunc(msg, 300), Link = supLink
                    });
                }

                // The guard is told too (bell, /Guard/Notifications, dashboard "Unread alerts").
                var guardLink = $"/Guard/Notifications#late-{a.Id}";
                if (guard != null && !await db.UserNotifications.AnyAsync(n => n.UserId == guard.Id && n.Type == NotifType && n.Link == guardLink))
                {
                    db.UserNotifications.Add(new UserNotification
                    {
                        OrganizationId = orgId > 0 ? orgId : (guard.OrganizationId ?? 0), UserId = guard.Id, Type = NotifType,
                        Message = EmergencyExitService.Trunc(msg, 300), Link = guardLink
                    });
                }

                db.AuditLogs.Add(new AuditLog
                {
                    Actor = EmergencyExitService.Trunc(actor, 256), Category = "Attendance", Action = "Late Check-In",
                    Detail = $"{msg} Attendance #{a.Id}; notified {sups.Count} supervisor(s).", Status = "Warning", Timestamp = DateTime.UtcNow,
                    PropertyId = a.PropertyId // NAN-25: org is filled from the property by AuditScope
                });
                await db.SaveChangesAsync();
            }
            catch (Exception ex)
            {
                logger.LogWarning(ex, "Late check-in notification for attendance {Id} failed", a.Id);
            }
        }
    }
}