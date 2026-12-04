using System.Globalization;
using Microsoft.EntityFrameworkCore;
using Security_firm_project.Data;
using Security_firm_project.Models;

namespace Security_firm_project.Services
{
    /// <summary>
    /// NAN-43: is a guard off for a shift window? Used by every roster / allocation / cover picker and at check-in.
    /// Blocked: disabled account or a Suspended period. Warning only (amber, still selectable, optional note): weekly off day,
    /// leave / sick / off duty / training, or resting after a shift that ran past its planned end (Organization.RestAfterLongShiftHours).
    /// </summary>
    public static class GuardAvailability
    {
        public sealed class Info
        {
            public bool Blocked { get; set; }
            /// <summary>Short amber text, e.g. "Off day (Tue)", "On leave until Sun 6 Dec", "Resting until Wed 02:00".</summary>
            public string? Warning { get; set; }
            /// <summary>Longer reason, e.g. "Did 20 h at Main Gate (Mon 18:00 – Tue 14:00)".</summary>
            public string? Detail { get; set; }
            public bool IsWarning => !Blocked && Warning != null;
        }

        public static readonly string[] WeekDays = { "Mon", "Tue", "Wed", "Thu", "Fri", "Sat", "Sun" };

        public static string Day(DateTime d) => d.ToString("ddd", CultureInfo.InvariantCulture);

        /// <summary>Parsed weekly off days ("Tue,Sun" -> {Tue, Sun}).</summary>
        public static HashSet<string> OffDays(string? weekly) =>
            (weekly ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Select(x => WeekDays.FirstOrDefault(w => string.Equals(w, x.Length >= 3 ? x[..3] : x, StringComparison.OrdinalIgnoreCase)))
                .Where(x => x != null).Select(x => x!).ToHashSet(StringComparer.OrdinalIgnoreCase);

        /// <summary>Canonical stored form: days in Mon..Sun order, comma separated; null when none.</summary>
        public static string? NormalizeOffDays(IEnumerable<string>? days)
        {
            var set = OffDays(string.Join(",", days ?? Array.Empty<string>()));
            var s = string.Join(",", WeekDays.Where(set.Contains));
            return s.Length == 0 ? null : s;
        }

        private static string Fmt(DateTime eat) => eat.ToString("ddd HH:mm", CultureInfo.InvariantCulture);
        private static string FmtDate(DateTime d) => d.ToString("ddd d MMM", CultureInfo.InvariantCulture);

        public static string LeaveWarning(GuardTimeOff t, DateTime fromDate)
        {
            var until = t.EndDate.Date == t.StartDate.Date ? $"({FmtDate(t.StartDate)})" : $"until {FmtDate(t.EndDate)}";
            var from = t.StartDate.Date > fromDate.Date ? $"from {FmtDate(t.StartDate)}" : until;
            return t.Type switch
            {
                GuardTimeOff.AnnualLeave => $"On leave {from}",
                GuardTimeOff.Sick => $"Sick {from}",
                GuardTimeOff.OffDuty => $"Off duty {from}",
                GuardTimeOff.Training => $"Training {from}",
                GuardTimeOff.Suspended => $"Suspended {from}",
                _ => $"Off {from}"
            };
        }

        /// <summary>
        /// Availability of each guard for the EAT window [startEat, endEat). Guards missing from the result are free.
        /// </summary>
        public static async Task<Dictionary<int, Info>> ForAsync(Security_firm_projectContext db, int orgId, IReadOnlyCollection<User> guards, DateTime startEat, DateTime endEat)
        {
            var result = new Dictionary<int, Info>();
            if (guards.Count == 0) return result;
            var ids = guards.Select(g => g.Id).ToList();
            var fromDate = startEat.Date;
            var toDate = (endEat > startEat ? endEat.AddMinutes(-1) : startEat).Date;

            var org = orgId > 0 ? await db.Organizations.IgnoreQueryFilters().AsNoTracking().FirstOrDefaultAsync(o => o.Id == orgId) : null;
            var restHours = OnDuty.RestHours(org);
            var leaves = await db.GuardTimeOffs.IgnoreQueryFilters().AsNoTracking()
                .Where(t => ids.Contains(t.GuardUserId) && t.CancelledAt == null && t.StartDate <= toDate && t.EndDate >= fromDate)
                .OrderBy(t => t.StartDate).ToListAsync();

            Dictionary<string, int> keyToGuard = new(StringComparer.OrdinalIgnoreCase);
            foreach (var g in guards) foreach (var k in EmergencyExitService.GuardKeys(g)) keyToGuard.TryAdd(k, g.Id);
            var keys = keyToGuard.Keys.ToList();
            var startUtc = PatrolService.FromEat(startEat);
            var since = startUtc.AddHours(-(OnDuty.HardCapHours + restHours + 12));
            var recent = restHours <= 0 ? new List<Attendance>() : await db.Attendance.IgnoreQueryFilters().AsNoTracking().Include(a => a.Property)
                .Where(a => a.Timestamp >= since && a.Timestamp < startUtc && keys.Contains(a.GuardId.ToLower()))
                .ToListAsync();

            foreach (var g in guards)
            {
                var warn = new List<string>();
                string? detail = null;
                if (g.IsDisabled) { result[g.Id] = new Info { Blocked = true, Warning = "Disabled", Detail = "Account disabled: can't be picked." }; continue; }
                var mine = leaves.Where(t => t.GuardUserId == g.Id).ToList();
                var susp = mine.FirstOrDefault(t => t.Type == GuardTimeOff.Suspended);
                if (susp != null) { result[g.Id] = new Info { Blocked = true, Warning = LeaveWarning(susp, fromDate), Detail = "Suspended: can't be picked." + (string.IsNullOrWhiteSpace(susp.Note) ? "" : " " + susp.Note) }; continue; }
                foreach (var t in mine) { warn.Add(LeaveWarning(t, fromDate)); detail ??= GuardTimeOff.Label(t.Type) + (string.IsNullOrWhiteSpace(t.Note) ? "" : ": " + t.Note); }
                var off = OffDays(g.WeeklyOffDays);
                if (off.Contains(Day(startEat))) { warn.Add($"Off day ({Day(startEat)})"); detail ??= "Weekly off day"; }

                // Resting after a long shift: the last shift ran 60+ min past its planned end (or 16h+), or is an approved extension still running.
                if (restHours > 0)
                {
                    var gk = EmergencyExitService.GuardKeys(g);
                    var last = recent.Where(a => gk.Contains(a.GuardId.ToLower())).OrderByDescending(a => a.Timestamp).FirstOrDefault();
                    if (last != null)
                    {
                        DateTime? endUtc = last.CheckOutTimestamp ?? (OnDuty.IsOpen(last, startUtc) && last.ExtendedUntilUtc != null ? last.ExtendedUntilUtc : null);
                        if (endUtc is DateTime e)
                        {
                            var hours = (e - last.Timestamp).TotalHours;
                            var extra = last.CheckOutTimestamp != null ? OnDuty.ExtraMinutes(last) : OnDuty.ExtraMinutesAt(last, e);
                            if (extra >= 60 || hours >= 16)
                            {
                                var restUntil = e.AddHours(restHours);
                                if (startUtc < restUntil)
                                {
                                    warn.Add($"Resting until {Fmt(PatrolService.ToEat(restUntil))}");
                                    detail ??= $"Did {Math.Round(hours):0} h at {last.Property?.Name ?? "a property"} ({Fmt(PatrolService.ToEat(last.Timestamp))} – {Fmt(PatrolService.ToEat(e))})";
                                }
                            }
                        }
                    }
                }
                if (warn.Count > 0) result[g.Id] = new Info { Warning = string.Join(" · ", warn), Detail = detail };
            }
            return result;
        }

        /// <summary>Single guard convenience.</summary>
        public static async Task<Info?> ForGuardAsync(Security_firm_projectContext db, int orgId, User guard, DateTime startEat, DateTime endEat)
        {
            var map = await ForAsync(db, orgId, new[] { guard }, startEat, endEat);
            return map.TryGetValue(guard.Id, out var i) ? i : null;
        }
    }
}
