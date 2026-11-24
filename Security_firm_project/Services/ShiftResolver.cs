using Microsoft.EntityFrameworkCore;
using Security_firm_project.Data;
using Security_firm_project.Models;
using System.Security.Claims;

namespace Security_firm_project.Services
{
    /// <summary>
    /// Decides which shift is in progress right now from the organization's ShiftSchedule,
    /// day-of-week shift definitions, and holiday shift schedules on the Kenya (EAT) clock.
    /// Guard check-in and the guard dashboard use this to pre-pick the active shift.
    /// </summary>
    public static class ShiftResolver
    {
        /// <summary>Guard check-in this close before a shift starts counts as that (upcoming) shift.</summary>
        public static readonly TimeSpan EarlyCheckInTolerance = TimeSpan.FromMinutes(30);

        public sealed record ShiftSlotOption(string Name, TimeSpan Start, TimeSpan End)
        {
            public string Window => $"{Format(Start)} – {Format(End)}" + (End <= Start ? " next day" : "");
            public string Display => $"{Name} ({Window})";
            private static string Format(TimeSpan t) => t.ToString(@"hh\:mm");
        }

        public sealed record CurrentShift(
            string Name,
            TimeSpan Start,
            TimeSpan End,
            bool OnHolidayHours,
            string? HolidayName,
            DateTime At,
            IReadOnlyList<ShiftSlotOption>? AvailableShifts = null,
            string? Note = null)
        {
            /// <summary>Read-only label for guards, e.g. "Night shift (19:00-07:00)".</summary>
            public string Label => $"{Name}{(Name.Contains("shift", StringComparison.OrdinalIgnoreCase) ? "" : " shift")} ({Format(Start)}-{Format(End)})";

            /// <summary>True when today is a saved holiday, whether or not alternate hours are switched on.</summary>
            public bool IsHoliday => HolidayName != null;

            public string Window => $"{Format(Start)} – {Format(End)}" + (End <= Start ? " next day" : "");

            public string Display => $"{Name} shift · {Window}" + (OnHolidayHours ? " · holiday hours" : "");
        }

        /// <summary>OrganizationId claim, or -1 when the caller carries none (never matches a tenant row).</summary>
        public static int OrgIdOf(ClaimsPrincipal user) =>
            int.TryParse(user.FindFirst("OrganizationId")?.Value, out var orgId) && orgId > 0 ? orgId : -1;

        /// <summary>Org id from the cookie, falling back to the user row when the claim is missing.</summary>
        public static async Task<int> ResolveOrgIdAsync(Security_firm_projectContext db, ClaimsPrincipal user)
        {
            var claimOrgId = OrgIdOf(user);
            if (claimOrgId > 0) return claimOrgId;

            var credential = (user.FindFirst(ClaimTypes.Name)?.Value ?? "").Trim().ToLowerInvariant();
            if (credential.Length == 0) return -1;
            var userRow = await db.Users.FirstOrDefaultAsync(u =>
                (u.Username != null && u.Username.ToLower() == credential) ||
                (u.Email != null && u.Email.ToLower() == credential));
            return userRow?.OrganizationId ?? -1;
        }

        /// <summary>Every-day shifts a property set for itself (ShiftDefinition.PropertyId), in display order. Empty when none.</summary>
        public static async Task<List<ShiftDefinition>> PropertyShiftsAsync(Security_firm_projectContext db, int organizationId, int? propertyId)
        {
            if (organizationId <= 0 || propertyId is not int pid || pid <= 0) return new List<ShiftDefinition>();
            return await db.ShiftDefinitions.AsNoTracking()
                .Where(s => s.OrganizationId == organizationId && s.PropertyId == pid && s.HolidayId == null && s.DayOfWeek == null)
                .OrderBy(s => s.DisplayOrder).ThenBy(s => s.StartTime)
                .ToListAsync();
        }

        /// <summary>Property shifts for the property a property belongs to (empty when the property has no property or the property uses company shifts).</summary>
        public static async Task<List<ShiftDefinition>> PropertyShiftsForPropertyAsync(Security_firm_projectContext db, int organizationId, int? propertyId)
        {
            return await PropertyShiftsAsync(db, organizationId, propertyId);
        }

        /// <summary>
        /// Shift in progress for the organisation. With <paramref name="propertyId"/>, a property's own shifts (if it set any)
        /// replace the company's day shifts for that property; company holiday shifts still win on a holiday.
        /// </summary>
        public static async Task<CurrentShift> ResolveForOrgAsync(Security_firm_projectContext db, int organizationId, TimeSpan? earlyTolerance = null, int? propertyId = null)
        {
            var today = KenyaTime.Today();
            var now = KenyaTime.Now();

            var schedule = organizationId > 0
                ? await db.ShiftSchedules.FirstOrDefaultAsync(s => s.OrganizationId == organizationId)
                : null;

            var holiday = organizationId > 0
                ? await db.Holidays.Include(h => h.Shifts).FirstOrDefaultAsync(h => h.OrganizationId == organizationId && h.Date == today)
                : null;

            var dayOfWeek = today.DayOfWeek;
            var dayShifts = organizationId > 0
                ? await db.ShiftDefinitions
                    .Where(s => s.OrganizationId == organizationId && s.DayOfWeek == dayOfWeek && s.HolidayId == null)
                    .OrderBy(s => s.DisplayOrder)
                    .ThenBy(s => s.StartTime)
                    .ToListAsync()
                : new List<ShiftDefinition>();

            var propertyShifts = await PropertyShiftsForPropertyAsync(db, organizationId, propertyId);
            // A property that defined its own shifts ignores the company default entirely (day-of-week AND holiday shifts).
            if (propertyShifts.Count > 0) { dayShifts = propertyShifts; holiday = null; }

            var result = EvaluateAdvanced(schedule ?? new ShiftSchedule(), holiday, dayShifts, now, earlyTolerance);
            if (schedule == null && dayShifts.Count == 0 && !(holiday?.Shifts?.Any() ?? false))
                result = result with { Note = "No shift hours are configured for your company yet; default hours (07:00-19:00 / 19:00-07:00) were used." + (result.Note == null ? "" : " " + result.Note) };
            return result;
        }

        /// <summary>
        /// Evaluates current active shift considering holiday-specific shifts, day-of-week custom shifts,
        /// and fallback global schedule.
        /// </summary>
        public static CurrentShift EvaluateAdvanced(
            ShiftSchedule schedule,
            Holiday? holiday,
            IEnumerable<ShiftDefinition>? dayShifts,
            DateTime eatNow,
            TimeSpan? earlyTolerance = null)
        {
            var now = eatNow.TimeOfDay;
            List<ShiftSlotOption> slots;
            bool onHolidayHours = false;

            if (holiday != null && holiday.Shifts != null && holiday.Shifts.Any())
            {
                // 1. Holiday with custom shifts defined (supports >2 shifts per holiday)
                slots = holiday.Shifts
                    .OrderBy(s => s.DisplayOrder)
                    .ThenBy(s => s.StartTime)
                    .Select(s => new ShiftSlotOption(s.ShiftName, s.StartTime, s.EndTime))
                    .ToList();
                onHolidayHours = true;
            }
            else if (holiday != null && schedule.UseHolidayTimes)
            {
                // 2. Holiday using legacy 2-shift holiday hours
                slots = new List<ShiftSlotOption>
                {
                    new("Day", schedule.HolidayDayStart, schedule.HolidayDayEnd),
                    new("Night", schedule.HolidayNightStart, schedule.HolidayNightEnd)
                };
                onHolidayHours = true;
            }
            else if (dayShifts != null && dayShifts.Any())
            {
                // 3. Day of week with custom shifts defined (supports different shifts on different days)
                slots = dayShifts
                    .OrderBy(s => s.DisplayOrder)
                    .ThenBy(s => s.StartTime)
                    .Select(s => new ShiftSlotOption(s.ShiftName, s.StartTime, s.EndTime))
                    .ToList();
                onHolidayHours = (holiday != null);
            }
            else
            {
                // 4. Default fallback ordinary day shifts
                slots = new List<ShiftSlotOption>
                {
                    new("Day", schedule.DayStart, schedule.DayEnd),
                    new("Night", schedule.NightStart, schedule.NightEnd)
                };
                onHolidayHours = (holiday != null);
            }

            var active = PickActiveSlot(slots, now, earlyTolerance, out var note);
            return new CurrentShift(active.Name, active.Start, active.End, onHolidayHours, holiday?.Name, eatNow, slots, note);
        }

        /// <summary>Time math on its own so the midnight and gap cases can be reasoned about without a database.</summary>
        public static CurrentShift Evaluate(ShiftSchedule schedule, Holiday? holiday, DateTime eatNow)
        {
            return EvaluateAdvanced(schedule, holiday, null, eatNow);
        }

        public static ShiftSlotOption PickActiveSlot(IEnumerable<ShiftSlotOption> slots, TimeSpan now) => PickActiveSlot(slots, now, null, out _);

        /// <summary>
        /// Active slot at <paramref name="now"/>. With an early tolerance, a shift starting within that window wins
        /// (early check-in). In a gap, the nearest shift (by time to its start or since its end) is used and a note is set.
        /// </summary>
        public static ShiftSlotOption PickActiveSlot(IEnumerable<ShiftSlotOption> slots, TimeSpan now, TimeSpan? earlyTolerance, out string? note)
        {
            note = null;
            var list = slots.Where(s => s.Start != s.End).ToList();
            if (!list.Any())
            {
                note = "No shift hours are configured; the Day shift (07:00-19:00) was used.";
                return new ShiftSlotOption("Day", new TimeSpan(7, 0, 0), new TimeSpan(19, 0, 0));
            }

            if (earlyTolerance is TimeSpan tol && tol > TimeSpan.Zero)
            {
                var upcoming = list.Where(s => !InProgress(now, s.Start, s.End) && UntilStart(now, s.Start) <= tol)
                                   .OrderBy(s => UntilStart(now, s.Start)).FirstOrDefault();
                if (upcoming != null) return upcoming;
            }

            // Slots currently in progress
            var matching = list.Where(s => InProgress(now, s.Start, s.End)).ToList();
            if (matching.Count == 1)
                return matching[0];

            if (matching.Count > 1)
            {
                // Overlapping windows: the shift that started most recently is the one in progress
                return matching.OrderBy(s => ElapsedSince(now, s.Start)).First();
            }

            // Gap between shifts: the nearest shift (closest start ahead or end behind) wins
            var nearest = list.OrderBy(s => UntilStart(now, s.Start) < ElapsedSince(now, s.End) ? UntilStart(now, s.Start) : ElapsedSince(now, s.End)).First();
            note = $"The current time falls between shift hours; the nearest shift ({nearest.Name}) was used.";
            return nearest;
        }

        /// <summary>Time until this shift next starts, wrapping across midnight.</summary>
        public static TimeSpan UntilStart(TimeSpan now, TimeSpan start) => ElapsedSince(start, now);

        /// <summary>Supports overnight shifts: an end at or before the start runs into the next day.</summary>
        public static bool InProgress(TimeSpan now, TimeSpan start, TimeSpan end) =>
            end > start ? now >= start && now < end : now >= start || now < end;

        /// <summary>How long ago this shift last started, wrapping across midnight.</summary>
        public static TimeSpan ElapsedSince(TimeSpan now, TimeSpan start)
        {
            var dayTicks = TimeSpan.TicksPerDay;
            return TimeSpan.FromTicks(((now.Ticks - start.Ticks) % dayTicks + dayTicks) % dayTicks);
        }

        private static string Format(TimeSpan t) => t.ToString(@"hh\:mm");
    }
}
