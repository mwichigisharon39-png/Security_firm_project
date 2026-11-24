using Microsoft.EntityFrameworkCore;
using Security_firm_project.Data;

namespace Security_firm_project.Services
{
    /// <summary>
    /// One place that turns an attendance/roster shift name ("Morning", "Night", "Evening", a custom slot name ...)
    /// into the Day/Night kind used by SecurityPost.Shift and SecurityPostGuard.Shift. Unknown names never wildcard:
    /// they fall back to the org's shift definition times, then to the time of day of the check-in.
    /// </summary>
    public static class ShiftKind
    {
        public const string Day = "Day";
        public const string Night = "Night";

        private static readonly HashSet<string> DayWords = new(StringComparer.OrdinalIgnoreCase)
            { "day", "daytime", "morning", "am", "afternoon", "noon", "midday" };
        private static readonly HashSet<string> NightWords = new(StringComparer.OrdinalIgnoreCase)
            { "night", "overnight", "evening", "pm", "nocturnal" };

        /// <summary>"Day"/"Night" when the name clearly says so, otherwise null.</summary>
        public static string? FromName(string? name)
        {
            if (string.IsNullOrWhiteSpace(name)) return null;
            var tokens = System.Text.RegularExpressions.Regex.Split(name.Trim(), @"[^A-Za-z]+").Where(t => t.Length > 0).ToList();
            var day = tokens.Any(DayWords.Contains);
            var night = tokens.Any(NightWords.Contains);
            return day == night ? null : day ? Day : Night;
        }

        /// <summary>Day/Night for an instant, using the org's day/night clock.</summary>
        public static string FromClock(PatrolService.ShiftClock clock, DateTime utc) =>
            PatrolService.ShiftAt(clock, PatrolService.ToEat(utc));

        /// <summary>
        /// Day/Night kind for a shift name: 1) the name itself, 2) the org's shift definition of that name (midpoint of its hours
        /// on the org clock), 3) the time of day of the check-in (now when not given).
        /// </summary>
        public static async Task<string> ResolveAsync(Security_firm_projectContext db, int orgId, string? shiftName, DateTime? checkInUtc = null)
        {
            var byName = FromName(shiftName);
            if (byName != null) return byName;
            var clock = await PatrolService.ClockAsync(db, orgId);
            var name = (shiftName ?? "").Trim();
            if (name.Length > 0 && orgId > 0)
            {
                var def = await db.ShiftDefinitions.IgnoreQueryFilters().AsNoTracking()
                    .Where(d => d.OrganizationId == orgId && d.HolidayId == null && d.ShiftName.ToLower() == name.ToLower())
                    .Select(d => new { d.StartTime, d.EndTime }).FirstOrDefaultAsync();
                if (def != null)
                {
                    var len = def.EndTime > def.StartTime ? def.EndTime - def.StartTime : def.EndTime + TimeSpan.FromHours(24) - def.StartTime;
                    var mid = def.StartTime + TimeSpan.FromTicks(len.Ticks / 2);
                    if (mid >= TimeSpan.FromHours(24)) mid -= TimeSpan.FromHours(24);
                    return PatrolService.ShiftAt(clock, DateTime.Today.Add(mid));
                }
            }
            return FromClock(clock, checkInUtc ?? DateTime.UtcNow);
        }
    }
}