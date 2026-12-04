using System.Globalization;
using Microsoft.EntityFrameworkCore;
using Security_firm_project.Data;
using Security_firm_project.Models;

namespace Security_firm_project.Services
{
    /// <summary>
    /// NAN-43: weekly off days and leave / time off for a guard (mockup 4). Ops Admin, the supervisor covering the guard and the
    /// property admin of the guard's property may change them; each caller checks access before calling. Off days and leave are
    /// amber warnings in the pickers (still selectable); only Suspended blocks.
    /// </summary>
    public static class GuardTimeOffService
    {
        /// <summary>Model for the shared _GuardOffDays partial.</summary>
        public sealed class Vm
        {
            public User Guard { get; set; } = null!;
            public HashSet<string> OffDays { get; set; } = new(StringComparer.OrdinalIgnoreCase);
            public List<GuardTimeOff> Leave { get; set; } = new();
            /// <summary>Form actions: {Base}/offdays, {Base}/leave, {Base}/leave/cancel (or page handlers via Handler* urls).</summary>
            public string OffDaysUrl { get; set; } = "";
            public string AddLeaveUrl { get; set; } = "";
            public string CancelLeaveUrl { get; set; } = "";
            public string? ReturnUrl { get; set; }
            public bool CanEdit { get; set; } = true;
            public string Style { get; set; } = "btn";
            public string? Message { get; set; }
            public bool MessageOk { get; set; }
        }

        public static async Task<Vm> LoadAsync(Security_firm_projectContext db, User guard, string offDaysUrl, string addLeaveUrl, string cancelLeaveUrl, string? returnUrl, string style = "btn")
        {
            var since = KenyaTime.Today().AddDays(-30);
            var leave = await db.GuardTimeOffs.IgnoreQueryFilters().AsNoTracking()
                .Where(t => t.GuardUserId == guard.Id && t.EndDate >= since)
                .OrderByDescending(t => t.CancelledAt == null).ThenBy(t => t.StartDate).Take(50).ToListAsync();
            return new Vm
            {
                Guard = guard, OffDays = GuardAvailability.OffDays(guard.WeeklyOffDays), Leave = leave,
                OffDaysUrl = offDaysUrl, AddLeaveUrl = addLeaveUrl, CancelLeaveUrl = cancelLeaveUrl, ReturnUrl = returnUrl, Style = style
            };
        }

        public static async Task<(bool Ok, string Message)> SaveOffDaysAsync(Security_firm_projectContext db, User guard, IEnumerable<string>? days, string actor)
        {
            var before = guard.WeeklyOffDays;
            var after = GuardAvailability.NormalizeOffDays(days);
            if (before == after) return (true, "No change.");
            guard.WeeklyOffDays = after;
            AuditTrail.Add(db, "Supervision", "Weekly Off Days Changed", actor,
                $"Guard: {GuardIdentity.CanonicalId(guard)} | Off days: {before ?? "none"} -> {after ?? "none"}", "Success", guard.OrganizationId, guard.AssignedPropertyId);
            await db.SaveChangesAsync();
            return (true, after == null ? $"{GuardIdentity.CanonicalId(guard)} has no weekly off days." : $"Weekly off days saved: {after.Replace(",", ", ")}.");
        }

        public static async Task<(bool Ok, string Message)> AddLeaveAsync(Security_firm_projectContext db, User guard, string? type, string? start, string? end, string? note, string actor)
        {
            if (string.IsNullOrWhiteSpace(type) || !GuardTimeOff.Types.Contains(type)) return (false, "Choose the type of leave.");
            if (!DateTime.TryParseExact(start, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var s))
                return (false, "Choose the first day.");
            var e = DateTime.TryParseExact(end, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var ee) ? ee : s;
            if (e < s) return (false, "The last day must be on or after the first day.");
            if ((e - s).TotalDays > 366) return (false, "Leave can be at most a year; add another entry for longer.");
            if (type == GuardTimeOff.Other && string.IsNullOrWhiteSpace(note)) return (false, "Add a short note when the type is Other.");
            var orgId = guard.OrganizationId ?? 0;
            var row = new GuardTimeOff
            {
                OrganizationId = orgId, GuardUserId = guard.Id, Type = type, StartDate = s.Date, EndDate = e.Date,
                Note = string.IsNullOrWhiteSpace(note) ? null : EmergencyExitService.Trunc(note.Trim(), 500),
                CreatedBy = EmergencyExitService.Trunc(actor, 256), CreatedAt = DateTime.UtcNow
            };
            db.GuardTimeOffs.Add(row);
            var clashes = await db.ShiftAssignments.IgnoreQueryFilters().AsNoTracking().Include(a => a.Property)
                .Where(a => a.GuardUserId == guard.Id && a.Date >= s.Date && a.Date <= e.Date).OrderBy(a => a.Date).ThenBy(a => a.StartTime).ToListAsync();
            var name = GuardIdentity.CanonicalId(guard);
            var range = s.Date == e.Date ? s.ToString("ddd d MMM", CultureInfo.InvariantCulture) : $"{s:ddd d MMM} – {e:ddd d MMM}".Replace("  ", " ");
            AuditTrail.Add(db, "Supervision", "Guard Leave Added", actor,
                $"Guard: {name} | {GuardTimeOff.Label(type)} | {s:yyyy-MM-dd} to {e:yyyy-MM-dd}" + (row.Note != null ? $" | Note: {row.Note}" : "")
                + (clashes.Count > 0 ? $" | Rostered on {clashes.Count} shift(s) in this time" : ""), "Success", orgId, guard.AssignedPropertyId);
            GuardNotifications.Add(db, guard, "GuardLeave", $"{GuardTimeOff.Label(type)} recorded for you: {range}.", "/Guard/Notifications");
            await db.SaveChangesAsync();
            var msg = $"{GuardTimeOff.Label(type)} saved for {name}: {range}.";
            if (clashes.Count > 0)
                msg += (type == GuardTimeOff.Suspended ? " They are still on the roster for: " : " Heads up, they are still on the roster for: ")
                    + string.Join("; ", clashes.Take(8).Select(a => $"{a.Date:ddd d MMM} {a.ShiftName} at {a.Property?.Name}"))
                    + (clashes.Count > 8 ? $" and {clashes.Count - 8} more" : "") + ". Change the roster if they should not work.";
            return (true, msg);
        }

        public static async Task<(bool Ok, string Message)> CancelLeaveAsync(Security_firm_projectContext db, User guard, int timeOffId, string actor)
        {
            var row = await db.GuardTimeOffs.IgnoreQueryFilters().FirstOrDefaultAsync(t => t.Id == timeOffId && t.GuardUserId == guard.Id);
            if (row == null) return (false, "That leave entry was not found.");
            if (row.CancelledAt != null) return (true, "That leave was already cancelled.");
            row.CancelledAt = DateTime.UtcNow;
            row.CancelledBy = EmergencyExitService.Trunc(actor, 256);
            AuditTrail.Add(db, "Supervision", "Guard Leave Cancelled", actor,
                $"Guard: {GuardIdentity.CanonicalId(guard)} | {GuardTimeOff.Label(row.Type)} | {row.StartDate:yyyy-MM-dd} to {row.EndDate:yyyy-MM-dd} | Entry #{row.Id}", "Success", row.OrganizationId, guard.AssignedPropertyId);
            await db.SaveChangesAsync();
            return (true, $"{GuardTimeOff.Label(row.Type)} {row.StartDate:d MMM}–{row.EndDate:d MMM} cancelled.");
        }
    }
}
