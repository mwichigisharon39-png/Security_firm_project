using Microsoft.EntityFrameworkCore;
using Security_firm_project.Data;
using Security_firm_project.Models;

namespace Security_firm_project.Services
{
    /// <summary>
    /// NAN-43: extend an open shift. A supervisor covering the property, a property admin of the property or the operations admin
    /// may extend (any one is enough). The new end must be later than now and than the current end, and within the company's
    /// maximum shift length (Organization.MaxShiftHours, never more than 36h from check-in). The guard is asked to confirm
    /// ("I agree" / "I can't stay") on their dashboard; a decline alerts the supervisors.
    /// </summary>
    public static class ShiftExtension
    {
        public const string NotifType = "ShiftExtended";
        public const string ReplyNotifType = "ShiftExtensionReply";

        /// <summary>Model for the shared _ExtendShift partial.</summary>
        public sealed class FormVm
        {
            public Attendance A { get; set; } = null!;
            public string GuardName { get; set; } = "";
            public string? PropertyName { get; set; }
            public string ActionUrl { get; set; } = "/Shifts/Extend";
            public string? ReturnUrl { get; set; }
            public int MaxHours { get; set; } = OnDuty.HardCapHours;
            public int RestHours { get; set; } = 12;
            /// <summary>Button style: "btn" (Bootstrap pages) or "ops" (Ops / portal pages with their own css).</summary>
            public string Style { get; set; } = "btn";
        }

        public static async Task<FormVm> FormAsync(Security_firm_projectContext db, Attendance a, string actionUrl, string? returnUrl, string style = "btn")
        {
            var prop = a.Property ?? (a.PropertyId is int pid ? await db.Properties.IgnoreQueryFilters().AsNoTracking().FirstOrDefaultAsync(p => p.Id == pid) : null);
            var org = prop == null ? null : await db.Organizations.IgnoreQueryFilters().AsNoTracking().FirstOrDefaultAsync(o => o.Id == prop.OrganizationId);
            return new FormVm
            {
                A = a, GuardName = a.GuardId, PropertyName = prop?.Name, ActionUrl = actionUrl, ReturnUrl = returnUrl,
                MaxHours = OnDuty.MaxHours(org), RestHours = OnDuty.RestHours(org), Style = style
            };
        }

        /// <summary>Synchronous form model when the company is already loaded (list pages).</summary>
        public static FormVm Form(Attendance a, Organization? org, string actionUrl, string? returnUrl, string style = "btn") => new()
        {
            A = a, GuardName = a.GuardId, PropertyName = a.Property?.Name, ActionUrl = actionUrl, ReturnUrl = returnUrl,
            MaxHours = OnDuty.MaxHours(org), RestHours = OnDuty.RestHours(org), Style = style
        };

        /// <summary>Extend form for the outgoing guard of a handover (no-relief alert), when that check-in is still on duty.</summary>
        public static async Task<FormVm?> OutgoingFormAsync(Security_firm_projectContext db, ShiftHandover h, string? returnUrl, string style = "btn")
        {
            if (h.OutgoingAttendanceId is not int aid) return null;
            var a = await db.Attendance.IgnoreQueryFilters().AsNoTracking().Include(x => x.Property).FirstOrDefaultAsync(x => x.Id == aid);
            if (a?.Property == null || !OnDuty.IsOpen(a)) return null;
            return Form(a, await OrgAsync(db, a.Property.OrganizationId), "/Shifts/Extend", returnUrl, style);
        }

        public static Task<Organization?> OrgAsync(Security_firm_projectContext db, int? orgId) =>
            orgId is int id ? db.Organizations.IgnoreQueryFilters().AsNoTracking().FirstOrDefaultAsync(o => o.Id == id) : Task.FromResult<Organization?>(null);

        /// <summary>Works out the requested end: an explicit EAT time ("yyyy-MM-ddTHH:mm") wins, else +hours from the later of now and the current end.</summary>
        public static DateTime? RequestedEndUtc(Attendance a, int? addHours, string? untilEat, DateTime? nowUtc = null)
        {
            var now = nowUtc ?? DateTime.UtcNow;
            if (!string.IsNullOrWhiteSpace(untilEat)
                && DateTime.TryParseExact(untilEat.Trim(), new[] { "yyyy-MM-ddTHH:mm", "yyyy-MM-dd HH:mm", "yyyy-MM-ddTHH:mm:ss" },
                    System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out var eat))
                return PatrolService.FromEat(eat);
            if (addHours is int h && h > 0 && h <= OnDuty.HardCapHours)
            {
                var from = OnDuty.EndsAt(a) > now ? OnDuty.EndsAt(a) : now;
                return from.AddHours(h);
            }
            return null;
        }

        public static async Task<(bool Ok, string Message)> ExtendAsync(Security_firm_projectContext db, Attendance att, DateTime? newEndUtc,
            string? reason, string? note, string actor, string actorRole)
        {
            if (att.CheckOutTimestamp != null) return (false, $"{att.GuardId} has already signed out.");
            if (!OnDuty.IsOpen(att)) return (false, $"{att.GuardId}'s check-in is no longer on duty; close it instead.");
            if (newEndUtc == null) return (false, "Choose how long to extend the shift.");
            if (string.IsNullOrWhiteSpace(reason) || !OnDuty.Reasons.Contains(reason)) return (false, "Choose a reason for the extension.");
            if (reason == OnDuty.Other && string.IsNullOrWhiteSpace(note)) return (false, "Add a short note when the reason is Other.");
            var now = DateTime.UtcNow;
            var end = DateTime.SpecifyKind(newEndUtc.Value, DateTimeKind.Unspecified);
            end = new DateTime(end.Year, end.Month, end.Day, end.Hour, end.Minute, 0);
            if (end <= now) return (false, "The new end time must be later than now.");
            if (end <= OnDuty.EndsAt(att)) return (false, $"The new end must be later than the current end ({EmergencyExitService.Eat(OnDuty.EndsAt(att))}).");

            var prop = att.Property ?? (att.PropertyId is int pid ? await db.Properties.IgnoreQueryFilters().FirstOrDefaultAsync(p => p.Id == pid) : null);
            var org = prop == null ? null : await db.Organizations.IgnoreQueryFilters().AsNoTracking().FirstOrDefaultAsync(o => o.Id == prop.OrganizationId);
            var max = OnDuty.MaxHours(org);
            var limit = att.Timestamp.AddHours(max);
            if (end > limit)
                return (false, $"That is more than the company maximum of {max} hours from check-in. The latest allowed end is {EmergencyExitService.Eat(limit)}.");

            var previous = att.ExtendedUntilUtc;
            att.ExtendedUntilUtc = end;
            att.ExtendedBy = EmergencyExitService.Trunc($"{actor} ({actorRole})", 256);
            att.ExtendedAt = now;
            att.ExtensionReason = reason;
            att.ExtensionNote = string.IsNullOrWhiteSpace(note) ? null : EmergencyExitService.Trunc(note.Trim(), 500);
            att.ExtensionGuardReply = null; // asked again for every new end
            att.ExtensionGuardReplyAt = null;

            var hours = (end - att.Timestamp).TotalHours;
            var endEat = PatrolService.ToEat(end);
            var where = prop?.Name ?? "site";
            var msg = $"Your shift at {where} was extended to {endEat:ddd HH:mm} ({OnDuty.ReasonShort(reason)}) by {actor}. Please confirm on your dashboard.";
            var guard = await GuardIdentity.FindGuardAsync(db, att.GuardId);
            GuardNotifications.Add(db, guard, NotifType, msg, $"/Guard/Dashboard#extend-{att.Id}", urgent: true);
            if (prop != null)
                await NotifySupervisorsAsync(db, prop, $"{att.GuardId}'s shift at {where} was extended to {endEat:ddd HH:mm} ({OnDuty.ReasonShort(reason)}) by {actor}.", $"/Supervisor/Attendance#att-{att.Id}", actor);

            db.AuditLogs.Add(new AuditLog
            {
                Actor = EmergencyExitService.Trunc(actor, 256), Category = "Attendance", Action = "Shift extended",
                Detail = EmergencyExitService.Trunc($"Attendance #{att.Id} | Guard: {att.GuardId} | Property: {where} | Until: {endEat:yyyy-MM-dd HH:mm} EAT"
                    + (previous != null ? $" (was {PatrolService.ToEat(previous.Value):yyyy-MM-dd HH:mm})" : "")
                    + $" | Total: {hours:0.#}h of max {max}h | Reason: {OnDuty.ReasonLabel(reason)}"
                    + (att.ExtensionNote != null ? $" | Note: {att.ExtensionNote}" : "") + $" | By role: {actorRole}", 2000),
                Status = "Success", Timestamp = now, PropertyId = att.PropertyId
            });
            await db.SaveChangesAsync();
            return (true, $"Shift extended: {att.GuardId} now ends {endEat:ddd HH:mm} ({hours:0.#}h in total). The guard has been asked to confirm.");
        }

        /// <summary>The guard answers "I agree" / "I can't stay". A decline alerts the supervisors; the extension stays until someone changes it.</summary>
        public static async Task<(bool Ok, string Message)> ReplyAsync(Security_firm_projectContext db, Attendance att, string? reply, string guardName)
        {
            if (reply is not (OnDuty.Agreed or OnDuty.Declined)) return (false, "Choose I agree or I can't stay.");
            if (att.ExtendedUntilUtc == null || att.CheckOutTimestamp != null) return (false, "There is no extension waiting for your answer.");
            att.ExtensionGuardReply = reply;
            att.ExtensionGuardReplyAt = DateTime.UtcNow;
            var prop = att.Property ?? (att.PropertyId is int pid ? await db.Properties.IgnoreQueryFilters().FirstOrDefaultAsync(p => p.Id == pid) : null);
            var endEat = PatrolService.ToEat(att.ExtendedUntilUtc.Value);
            if (reply == OnDuty.Declined && prop != null)
                await NotifySupervisorsAsync(db, prop, $"{att.GuardId} can't stay until {endEat:ddd HH:mm} at {prop.Name}. Find relief.", $"/Supervisor/Attendance#att-{att.Id}", guardName, urgent: true);
            db.AuditLogs.Add(new AuditLog
            {
                Actor = EmergencyExitService.Trunc(guardName, 256), Category = "Attendance", Action = reply == OnDuty.Agreed ? "Extension agreed" : "Extension declined",
                Detail = $"Attendance #{att.Id} | Until: {endEat:yyyy-MM-dd HH:mm} EAT", Status = reply == OnDuty.Agreed ? "Success" : "Warning",
                Timestamp = DateTime.UtcNow, PropertyId = att.PropertyId
            });
            await db.SaveChangesAsync();
            return (true, reply == OnDuty.Agreed
                ? $"Thanks. You confirmed you will stay until {endEat:HH:mm}."
                : "Your supervisor has been told you can't stay. Stay on post until relief arrives or your supervisor tells you otherwise.");
        }

        /// <summary>Queues a bell item for every supervisor linked to the property (NAN-47: ticked-only); caller saves.</summary>
        public static async Task NotifySupervisorsAsync(Security_firm_projectContext db, Property property, string msg, string link, string? actor, bool urgent = false)
        {
            var supIds = new HashSet<int>();
            if (property.SupervisorUserId is int sid) supIds.Add(sid);
            foreach (var id in await PropertySupervisorLinks.SupervisorIdsAsync(db, property.Id)) supIds.Add(id);
            if (supIds.Count == 0) return;
            var sups = await db.Users.IgnoreQueryFilters().Where(u => supIds.Contains(u.Id) && u.Role == "Supervisor" && u.OrganizationId == property.OrganizationId).ToListAsync();
            var a = (actor ?? "").Trim();
            foreach (var s in sups)
            {
                if (a.Length > 0 && (string.Equals(s.Username, a, StringComparison.OrdinalIgnoreCase) || string.Equals(s.Email, a, StringComparison.OrdinalIgnoreCase))) continue;
                db.UserNotifications.Add(new UserNotification
                {
                    OrganizationId = property.OrganizationId, UserId = s.Id, Type = NotifType,
                    Message = EmergencyExitService.Trunc(msg, 300), Link = link, IsUrgent = urgent
                });
            }
        }

        /// <summary>"extended to Tue 14:00 (relief late)", or null.</summary>
        public static string? Summary(Attendance a) => a.ExtendedUntilUtc is DateTime u
            ? $"extended to {PatrolService.ToEat(u):ddd HH:mm}" + (a.ExtensionReason != null ? $" ({OnDuty.ReasonShort(a.ExtensionReason)})" : "")
            : null;
    }
}
