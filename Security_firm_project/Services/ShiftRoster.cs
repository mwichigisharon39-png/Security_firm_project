using System.Security.Claims;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Security_firm_project.Data;
using Security_firm_project.Models;

namespace Security_firm_project.Services
{
    /// <summary>
    /// Per-day shift roster: assign one or many guards to a property+shift without changing User.AssignedProperty.
    /// Hard-blocks double-booking (same date+shift) and back-to-back shifts without MinRestHours rest.
    /// </summary>
    public static class ShiftRoster
    {
        public const string NotifType = "ShiftRoster";
        public const int DefaultMinRestHours = 8;
        public const string ConfigKey = "Roster:MinRestHours";

        public static int MinRestHours(IConfiguration? config)
        {
            var v = config?.GetValue<int?>(ConfigKey);
            return v is int h && h >= 0 ? h : DefaultMinRestHours;
        }

        /// <summary>Oldest check-in time that can still be on duty (36h system limit). Use <see cref="OnDuty"/> for the full on-duty rule.</summary>
        public static DateTime StaleCutoffUtc(DateTime? nowUtc = null) => OnDuty.HardCutUtc(nowUtc);

        /// <summary>Length assumed for an open check-in that matches no roster row.</summary>
        public static readonly TimeSpan FallbackShiftLength = TimeSpan.FromHours(12);

        /// <summary>
        /// EAT interval an open check-in occupies: from check-in to the end of the matching roster row (same property and shift name,
        /// starting within 2h of check-in), else check-in + 12h. An overdue shift occupies time only up to now (the guard is still in).
        /// </summary>
        public static (DateTime Start, DateTime End) OccupiedEat(Attendance a, IEnumerable<ShiftAssignment>? roster, DateTime? nowUtc = null)
        {
            var start = PatrolService.ToEat(a.Timestamp);
            var end = start + FallbackShiftLength;
            var row = roster?.Where(r => r.PropertyId == a.PropertyId && string.Equals(r.ShiftName, a.Shift, StringComparison.OrdinalIgnoreCase))
                .Select(r => Interval(r.Date, r.StartTime, r.EndTime))
                .Where(iv => iv.Start - TimeSpan.FromHours(2) <= start && start < iv.End)
                .Cast<(DateTime Start, DateTime End)?>().FirstOrDefault();
            if (row != null) end = row.Value.End;
            var nowEat = PatrolService.ToEat(nowUtc ?? DateTime.UtcNow);
            // Still on site after the planned end only occupies the rest of *today*, not every future roster date.
            if (end < nowEat && start.Date == nowEat.Date) end = nowEat;
            return (start, end);
        }

        /// <summary>
        /// NAN-43: planned end (UTC) of a new check-in: the guard's roster row at this property for the same shift (starting within 2h of
        /// check-in), else the shift slot's interval around check-in, else check-in + 12h. Never more than 36h after check-in.
        /// </summary>
        public static async Task<DateTime> PlannedEndUtcAsync(Security_firm_projectContext db, Attendance att, int? guardUserId, ShiftResolver.ShiftSlotOption? slot)
        {
            var inEat = PatrolService.ToEat(att.Timestamp);
            DateTime? endEat = null;
            if (guardUserId is int gid && att.PropertyId is int pid)
            {
                var day = inEat.Date;
                var rows = await db.ShiftAssignments.AsNoTracking()
                    .Where(r => r.GuardUserId == gid && r.PropertyId == pid && r.Date >= day.AddDays(-1) && r.Date <= day).ToListAsync();
                var iv = rows.Where(r => string.Equals(r.ShiftName, att.Shift, StringComparison.OrdinalIgnoreCase))
                    .Select(r => Interval(r.Date, r.StartTime, r.EndTime))
                    .Where(i => i.Start - TimeSpan.FromHours(2) <= inEat && inEat < i.End)
                    .OrderBy(i => i.Start).Cast<(DateTime Start, DateTime End)?>().FirstOrDefault();
                if (iv != null) endEat = iv.Value.End;
            }
            if (endEat == null && slot != null && slot.Start != slot.End)
            {
                foreach (var day in new[] { inEat.Date, inEat.Date.AddDays(-1), inEat.Date.AddDays(1) })
                {
                    var i = Interval(day, slot.Start, slot.End);
                    if (i.Start - TimeSpan.FromHours(2) <= inEat && inEat < i.End) { endEat = i.End; break; }
                }
            }
            var end = endEat is DateTime e ? PatrolService.FromEat(e) : att.Timestamp.AddHours(OnDuty.FallbackShiftHours);
            if (end <= att.Timestamp) end = att.Timestamp.AddHours(OnDuty.FallbackShiftHours);
            var cap = att.Timestamp.AddHours(OnDuty.HardCapHours);
            return end > cap ? cap : end;
        }

        public static bool Overlaps((DateTime Start, DateTime End) a, (DateTime Start, DateTime End) b) => a.Start < b.End && b.Start < a.End;

        public sealed class GuardStatus
        {
            public int UserId { get; set; }
            public string Id { get; set; } = "";
            public string Name { get; set; } = "";
            public string? HomeProperty { get; set; }
            /// <summary>Free | OnDuty | OnDutyElsewhere | Covering | AlreadyRostered | RestBlocked</summary>
            public string Status { get; set; } = "Free";
            public string StatusLabel { get; set; } = "Free";
            public string? Detail { get; set; }
            public bool Selectable { get; set; } = true;
            public User User { get; set; } = null!;
            /// <summary>NAN-43: amber warning (off day / leave / resting): still selectable, an optional note is saved with the roster row.</summary>
            public string? Warning { get; set; }
        }

        public sealed class SlotInfo
        {
            public string Name { get; set; } = "";
            public TimeSpan Start { get; set; }
            public TimeSpan End { get; set; }
            public string Display => $"{Name} ({Start:hh\\:mm}–{End:hh\\:mm}" + (End <= Start ? " next day)" : ")");
        }

        private static string ActorOf(ClaimsPrincipal u) =>
            u.FindFirstValue(ClaimTypes.Name) ?? u.Identity?.Name ?? "Unknown";

        /// <summary>Shift slots available on an EAT date (holiday / day-of-week / default Day+Night).</summary>
        public static async Task<List<SlotInfo>> SlotsForDateAsync(Security_firm_projectContext db, int orgId, DateTime eatDate, int? propertyId = null)
        {
            var day = eatDate.Date;
            var schedule = orgId > 0
                ? await db.ShiftSchedules.AsNoTracking().FirstOrDefaultAsync(s => s.OrganizationId == orgId)
                : null;
            schedule ??= new ShiftSchedule();

            var holiday = orgId > 0
                ? await db.Holidays.AsNoTracking().Include(h => h.Shifts)
                    .FirstOrDefaultAsync(h => h.OrganizationId == orgId && h.Date == day)
                : null;

            var dayShifts = orgId > 0
                ? await db.ShiftDefinitions.AsNoTracking()
                    .Where(s => s.OrganizationId == orgId && s.DayOfWeek == day.DayOfWeek && s.HolidayId == null)
                    .OrderBy(s => s.DisplayOrder).ThenBy(s => s.StartTime).ToListAsync()
                : new List<ShiftDefinition>();

            // A property's own shifts (if it set any) replace the company's day shifts at its properties.
            var propertyShifts = await ShiftResolver.PropertyShiftsAsync(db, orgId, propertyId);
            if (propertyShifts.Count > 0) { dayShifts = propertyShifts; holiday = null; } // property-defined shifts ignore the company default, holidays included

            // Reuse ShiftResolver slot picking without needing "now".
            var fakeNow = day.Add(schedule.DayStart.Add(TimeSpan.FromHours(1)));
            var current = ShiftResolver.EvaluateAdvanced(schedule, holiday, dayShifts, fakeNow);
            var slots = current.AvailableShifts?.ToList();
            if (slots == null || slots.Count == 0)
            {
                // Nothing configured for this weekday: reuse the company's configured shifts from any weekday (one setup everywhere) ...
                var anyDay = orgId > 0
                    ? await db.ShiftDefinitions.AsNoTracking()
                        .Where(s => s.OrganizationId == orgId && s.HolidayId == null && s.PropertyId == null)
                        .OrderBy(s => s.DisplayOrder).ThenBy(s => s.StartTime).ToListAsync()
                    : new List<ShiftDefinition>();
                slots = anyDay.GroupBy(s => s.ShiftName.Trim(), StringComparer.OrdinalIgnoreCase)
                    .Select(g => new ShiftResolver.ShiftSlotOption(g.First().ShiftName.Trim(), g.First().StartTime, g.First().EndTime)).ToList();
            }
            if (slots.Count == 0)
                // ... and only for a company with no shifts at all, its saved day/night hours.
                slots = new List<ShiftResolver.ShiftSlotOption>
                {
                    new("Day", schedule.DayStart, schedule.DayEnd),
                    new("Night", schedule.NightStart, schedule.NightEnd)
                };
            return slots.Select(s => new SlotInfo { Name = s.Name, Start = s.Start, End = s.End }).ToList();
        }

        public static SlotInfo? FindSlot(IEnumerable<SlotInfo> slots, string? name) =>
            slots.FirstOrDefault(s => string.Equals(s.Name, (name ?? "").Trim(), StringComparison.OrdinalIgnoreCase));

        /// <summary>Absolute EAT interval for a roster row (handles overnight).</summary>
        public static (DateTime Start, DateTime End) Interval(DateTime eatDate, TimeSpan start, TimeSpan end)
        {
            var day = eatDate.Date;
            var s = day + start;
            var e = end > start ? day + end : day.AddDays(1) + end;
            return (s, e);
        }

        /// <summary>Hours of rest between two intervals; negative/zero means overlap or back-to-back.</summary>
        public static double RestHoursBetween((DateTime Start, DateTime End) a, (DateTime Start, DateTime End) b)
        {
            // Order so a ends before b starts when possible.
            if (a.Start > b.Start) (a, b) = (b, a);
            if (b.Start < a.End) return (b.Start - a.End).TotalHours; // overlap → negative
            return (b.Start - a.End).TotalHours;
        }

        public static string? RestConflictMessage(
            IEnumerable<ShiftAssignment> existing,
            DateTime eatDate,
            string shiftName,
            TimeSpan start,
            TimeSpan end,
            int minRestHours)
        {
            var neu = Interval(eatDate, start, end);
            foreach (var row in existing)
            {
                if (string.Equals(row.ShiftName, shiftName, StringComparison.OrdinalIgnoreCase)
                    && row.Date.Date == eatDate.Date)
                    return $"Already rostered for {row.ShiftName} on {eatDate:yyyy-MM-dd} ({row.Property?.Name ?? "another property"}).";

                var old = Interval(row.Date, row.StartTime, row.EndTime);
                var gap = RestHoursBetween(old, neu);
                if (gap < minRestHours)
                {
                    var propertyBit = row.Property != null ? $" at {row.Property.Name}" : "";
                    return $"Needs at least {minRestHours}h rest after {row.ShiftName} on {row.Date:yyyy-MM-dd}{propertyBit} "
                         + $"(only {Math.Max(0, gap):0.#}h between shifts).";
                }
            }
            return null;
        }

        /// <summary>
        /// Guards expected on duty at a property for a date+shift: roster rows if any exist for that property/date/shift;
        /// otherwise the guards allocated to the property (User.AssignedPropertyId).
        /// </summary>
        public static async Task<List<User>> ExpectedGuardsAsync(
            Security_firm_projectContext db, Property property, DateTime eatDate, string shiftName)
        {
            var day = eatDate.Date;
            var shift = (shiftName ?? "Day").Trim();
            var rostered = await db.ShiftAssignments.AsNoTracking()
                .Include(a => a.GuardUser)
                .Where(a => a.PropertyId == property.Id && a.Date == day
                    && a.ShiftName.ToLower() == shift.ToLower()
                    && a.GuardUser != null)
                .Select(a => a.GuardUser!)
                .ToListAsync();
            if (rostered.Count > 0)
                return rostered.GroupBy(g => g.Id).Select(g => g.First()).ToList();

            return await db.Users.AsNoTracking()
                .Where(u => u.Role == "Guard" && u.OrganizationId == property.OrganizationId
                    && u.AssignedPropertyId == property.Id)
                .ToListAsync();
        }

        public static async Task<List<ShiftAssignment>> ForPropertyDateAsync(
            Security_firm_projectContext db, int propertyId, DateTime eatDate, string? shiftName = null)
        {
            var day = eatDate.Date;
            var q = db.ShiftAssignments.AsNoTracking()
                .Include(a => a.GuardUser).Include(a => a.Property)
                .Where(a => a.PropertyId == propertyId && a.Date == day);
            if (!string.IsNullOrWhiteSpace(shiftName))
            {
                var sn = shiftName.Trim().ToLower();
                q = q.Where(a => a.ShiftName.ToLower() == sn);
            }
            return await q.OrderBy(a => a.ShiftName).ThenBy(a => a.GuardUser!.Username).ToListAsync();
        }

        public static async Task<List<ShiftAssignment>> UpcomingForGuardAsync(
            Security_firm_projectContext db, int guardUserId, int take = 14)
        {
            var today = KenyaTime.Today();
            return await db.ShiftAssignments.AsNoTracking()
                .Include(a => a.Property)
                .Where(a => a.GuardUserId == guardUserId && a.Date >= today)
                .OrderBy(a => a.Date).ThenBy(a => a.StartTime)
                .Take(take).ToListAsync();
        }

        /// <summary>Candidate list with status badges for the Roster page multi-select.</summary>
        public static async Task<List<GuardStatus>> CandidatesAsync(
            Security_firm_projectContext db,
            int orgId,
            Property property,
            DateTime eatDate,
            SlotInfo slot,
            int minRestHours)
        {
            var day = eatDate.Date;
            var guards = await db.Users.AsNoTracking()
                .Where(u => u.Role == "Guard" && u.OrganizationId == orgId && !u.IsDisabled)
                .OrderBy(u => u.Username).ToListAsync();

            var open = await db.Attendance.AsNoTracking().Where(OnDuty.Open()).ToListAsync();
            var nowUtc = DateTime.UtcNow;
            var newSlot = Interval(day, slot.Start, slot.End);

            var existing = await db.ShiftAssignments.AsNoTracking().Include(a => a.Property)
                .Where(a => a.OrganizationId == orgId
                    && a.Date >= day.AddDays(-1) && a.Date <= day.AddDays(1))
                .ToListAsync();

            var shiftStartUtc = DateTime.UtcNow.AddHours(-16);
            var covers = await db.DigitalOB.AsNoTracking()
                .Where(o => o.IncidentType == GuardCoverAssignment.Category
                    && o.PropertyId == property.Id && o.Timestamp >= shiftStartUtc
                    && o.Shift.ToLower() == slot.Name.ToLower())
                .Select(o => o.GuardId.ToLower()).ToListAsync();
            var coveringIds = covers.ToHashSet(StringComparer.OrdinalIgnoreCase);

            // NAN-43: off days, leave, rest after a long shift (warnings) and Suspended (blocked).
            var avail = await GuardAvailability.ForAsync(db, orgId, guards, newSlot.Start, newSlot.End);

            var result = new List<GuardStatus>();
            foreach (var g in guards)
            {
                var cid = GuardIdentity.CanonicalId(g);
                var name = g.Username ?? g.Email ?? cid;
                var home = PropertyAllocation.HomeName(g);
                var keys = EmergencyExitService.GuardKeys(g);
                var gOpen = open.Where(a => keys.Contains(a.GuardId.ToLower()))
                    .OrderByDescending(a => a.Timestamp).FirstOrDefault();

                var mine = existing.Where(a => a.GuardUserId == g.Id).ToList();
                // NAN-43: an open check-in only blocks a slot that overlaps the time it occupies (a Noon check-in today does not block tomorrow).
                if (gOpen != null && !Overlaps(OccupiedEat(gOpen, mine, nowUtc), newSlot)) gOpen = null;
                var alreadySame = mine.Any(a => a.Date.Date == day
                    && string.Equals(a.ShiftName, slot.Name, StringComparison.OrdinalIgnoreCase));
                var restMsg = RestConflictMessage(mine, day, slot.Name, slot.Start, slot.End, minRestHours);

                var st = new GuardStatus
                {
                    UserId = g.Id, Id = cid, Name = name, HomeProperty = home, User = g
                };

                if (gOpen != null && gOpen.PropertyId != property.Id)
                {
                    st.Status = "OnDutyElsewhere";
                    st.StatusLabel = "On duty elsewhere";
                    st.Detail = "Checked in at another property — cannot assign for this shift.";
                    st.Selectable = false;
                }
                else if (gOpen != null && gOpen.PropertyId == property.Id)
                {
                    st.Status = "OnDuty";
                    st.StatusLabel = "On duty";
                    st.Detail = "Already checked in at this property.";
                    // Still selectable so they can be formally rostered; they are already covering the slot live.
                    st.Selectable = !alreadySame && restMsg == null;
                }
                else if (alreadySame)
                {
                    st.Status = "AlreadyRostered";
                    st.StatusLabel = "Already rostered";
                    var row = mine.First(a => a.Date.Date == day
                        && string.Equals(a.ShiftName, slot.Name, StringComparison.OrdinalIgnoreCase));
                    st.Detail = row.PropertyId == property.Id ? "On this property's roster for this shift." : $"Rostered at {row.Property?.Name ?? "another property"} for this shift.";
                    st.Selectable = false;
                }
                else if (restMsg != null)
                {
                    st.Status = "RestBlocked";
                    st.StatusLabel = "Rest blocked";
                    st.Detail = restMsg;
                    st.Selectable = false;
                }
                else if (coveringIds.Contains(cid))
                {
                    st.Status = "Covering";
                    st.StatusLabel = "Covering";
                    st.Detail = "Temporary Guard Cover already recorded for this shift.";
                    st.Selectable = true;
                }
                else
                {
                    st.Status = "Free";
                    st.StatusLabel = "Free";
                    st.Detail = home == null ? "No permanent property." : $"Home: {home}";
                    st.Selectable = true;
                }

                if (avail.TryGetValue(g.Id, out var av))
                {
                    if (av.Blocked)
                    {
                        st.Status = "Suspended"; st.StatusLabel = av.Warning ?? "Suspended"; st.Detail = av.Detail; st.Selectable = false;
                    }
                    else if (st.Selectable)
                    {
                        st.Warning = av.Warning;
                        st.StatusLabel = "⚠ " + av.Warning;
                        st.Detail = av.Detail ?? st.Detail;
                    }
                }

                result.Add(st);
            }

            return result;
        }

        /// <summary>The one roster date window used by every screen and by <see cref="AssignAsync"/>: today (Kenya time) up to 90 days ahead.</summary>
        public const int HorizonDays = 90;
        public static DateTime WindowStart() => KenyaTime.Today();
        public static DateTime WindowEnd() => KenyaTime.Today().AddDays(HorizonDays);
        public static bool InWindow(DateTime eatDate) => eatDate.Date >= WindowStart() && eatDate.Date <= WindowEnd();
        public const string WindowMessage = "Roster dates run from today up to 90 days ahead (Kenya time).";

        /// <summary>Assign many guards in one save. Hard-blocks conflicts. Optionally records Guard Cover OB.</summary>
        public static async Task<(bool Ok, string Message, int Added)> AssignAsync(
            Security_firm_projectContext db,
            ClaimsPrincipal principal,
            IConfiguration? config,
            int propertyId,
            DateTime eatDate,
            string shiftName,
            IReadOnlyList<int> guardUserIds,
            bool asCover,
            string? notes,
            string? warningNote = null)
        {
            if (guardUserIds == null || guardUserIds.Count == 0)
                return (false, "Select at least one guard.", 0);

            if (eatDate.Date < WindowStart())
                return (false, "The roster cannot assign a past date. Pick today or a future day.", 0);
            if (eatDate.Date > WindowEnd())
                return (false, "The roster only accepts dates within the next 90 days.", 0);

            if (!await SupervisorScope.CanSeePropertyAsync(db, principal, propertyId))
                return (false, "You do not have access to that property.", 0);

            var property = await db.Properties.FirstOrDefaultAsync(s => s.Id == propertyId);
            if (property == null || !db.IsInCurrentTenant(property))
                return (false, "Property not found in your organisation.", 0);

            var orgId = property.OrganizationId;
            if (orgId <= 0) return (false, "Organisation not resolved.", 0);

            var day = eatDate.Date;
            var slots = await SlotsForDateAsync(db, orgId, day, property.Id);
            var slot = FindSlot(slots, shiftName);
            if (slot == null)
                return (false, $"Shift \"{shiftName}\" is not configured for {day:yyyy-MM-dd}.", 0);

            var minRest = MinRestHours(config);
            var actor = ActorOf(principal);
            var ids = guardUserIds.Distinct().ToList();
            var guards = await db.Users.Where(u => ids.Contains(u.Id) && u.Role == "Guard" && u.OrganizationId == orgId).ToListAsync();
            if (guards.Count != ids.Count)
                return (false, "One or more selected guards were not found in your organisation.", 0);

            var candidates = await CandidatesAsync(db, orgId, property, day, slot, minRest);
            var byId = candidates.ToDictionary(c => c.UserId);
            var blocked = new List<string>();
            var toAdd = new List<User>();
            var warned = new List<string>();
            foreach (var g in guards)
            {
                if (!byId.TryGetValue(g.Id, out var st) || !st.Selectable)
                {
                    blocked.Add($"{g.Username ?? g.Email}: {st?.Detail ?? "not available"}");
                    continue;
                }
                // Re-check rest against in-memory adds in this batch.
                var batchExisting = await db.ShiftAssignments.Include(a => a.Property)
                    .Where(a => a.GuardUserId == g.Id && a.Date >= day.AddDays(-1) && a.Date <= day.AddDays(1))
                    .ToListAsync();
                // Plus rows we are about to insert for other guards? Only same guard matters for rest.
                var pendingSameGuard = toAdd.Where(x => x.Id == g.Id).ToList(); // always empty
                var msg = RestConflictMessage(batchExisting, day, slot.Name, slot.Start, slot.End, minRest);
                if (msg != null) { blocked.Add($"{g.Username ?? g.Email}: {msg}"); continue; }
                toAdd.Add(g);
            }

            if (toAdd.Count == 0)
                return (false, "No guards could be assigned. " + string.Join(" ", blocked.Take(3)), 0);

            var added = 0;
            foreach (var g in toAdd)
            {
                var row = new ShiftAssignment
                {
                    OrganizationId = orgId,
                    GuardUserId = g.Id,
                    PropertyId = property.Id,
                    Date = day,
                    ShiftName = slot.Name,
                    StartTime = slot.Start,
                    EndTime = slot.End,
                    IsCover = asCover,
                    CreatedBy = EmergencyExitService.Trunc(actor, 120),
                    CreatedAt = DateTime.UtcNow,
                    Notes = string.IsNullOrWhiteSpace(notes) ? null : EmergencyExitService.Trunc(notes.Trim(), 500)
                };
                // NAN-43: picked although off / on leave / resting: keep the warning and the optional note on the roster row.
                if (byId.TryGetValue(g.Id, out var gst) && gst.Warning != null)
                {
                    row.WarningText = EmergencyExitService.Trunc(gst.Warning, 200);
                    var wn = string.IsNullOrWhiteSpace(warningNote) ? notes : warningNote;
                    row.WarningNote = string.IsNullOrWhiteSpace(wn) ? null : EmergencyExitService.Trunc(wn.Trim(), 500);
                    warned.Add($"{g.Username ?? g.Email} ({gst.Warning})");
                }
                db.ShiftAssignments.Add(row);

                GuardNotifications.Add(db, g, NotifType,
                    $"You've been rostered for {slot.Name} shift on {day:ddd dd MMM} at {property.Name} ({slot.Start:hh\\:mm}–{slot.End:hh\\:mm})."
                    + (asCover ? " Marked as cover." : ""),
                    "/Guard/Dashboard", urgent: asCover);

                if (asCover)
                {
                    // Same category/audit trail as GuardCoverAssignment (Digital OB "Guard Cover") without
                    // mid-batch SaveChanges. Never changes AssignedProperty.
                    var cid = GuardIdentity.CanonicalId(g);
                    var gname = g.Username ?? g.Email ?? cid;
                    var desc = $"Roster cover: {gname} ({cid}) planned for {slot.Name} at {property.Name} on {day:yyyy-MM-dd}. Assigned by {actor}."
                             + (string.IsNullOrWhiteSpace(notes) ? "" : $" Note: {notes.Trim()}");
                    db.DigitalOB.Add(new DigitalOB
                    {
                        GuardId = cid,
                        PropertyId = property.Id,
                        IncidentType = GuardCoverAssignment.Category,
                        EntryType = "Incident",
                        Priority = "Low",
                        Shift = slot.Name,
                        Timestamp = DateTime.UtcNow,
                        Status = "Resolved",
                        ResolvedAt = DateTime.UtcNow,
                        ResolvedBy = EmergencyExitService.Trunc(actor, 120),
                        Description = EmergencyExitService.Trunc(desc, 1000),
                        ResolutionNotes = EmergencyExitService.Trunc($"RosterCover:{cid}|Date:{day:yyyy-MM-dd}", 1000)
                    });
                    GuardNotifications.Add(db, g, GuardNotifications.CoverAssigned,
                        $"Cover (via roster): {property.Name}, {slot.Name} on {day:ddd dd MMM}. Please check in at the property.",
                        "/AttendancePages/CheckIn", urgent: true);
                }

                added++;
            }

            db.AuditLogs.Add(new AuditLog
            {
                Actor = EmergencyExitService.Trunc(actor, 256),
                Category = "Supervision",
                Action = "Roster assigned",
                Detail = $"Property: {property.Name} | Date: {day:yyyy-MM-dd} | Shift: {slot.Name} | Guards: {added}"
                    + (asCover ? " | Cover=yes" : "")
                    + (warned.Count > 0 ? $" | Picked while off: {string.Join("; ", warned)}" : "")
                    + (blocked.Count > 0 ? $" | Skipped: {blocked.Count}" : ""),
                OrganizationId = property.OrganizationId,
                PropertyId = property.Id
            });

            await db.SaveChangesAsync();
            var skip = blocked.Count > 0 ? $" Skipped {blocked.Count}: {string.Join("; ", blocked.Take(3))}." : "";
            var warnTxt = warned.Count > 0 ? $" Warning: {string.Join("; ", warned)}." : "";
            return (true, $"Rostered {added} guard(s) for {slot.Name} at {property.Name} on {day:yyyy-MM-dd}.{warnTxt}{skip}", added);
        }

        public static async Task<(bool Ok, string Message)> RemoveAsync(
            Security_firm_projectContext db, ClaimsPrincipal principal, int assignmentId)
        {
            var row = await db.ShiftAssignments.Include(a => a.Property).Include(a => a.GuardUser)
                .FirstOrDefaultAsync(a => a.Id == assignmentId);
            if (row == null) return (false, "Roster row not found.");
            if (!await SupervisorScope.CanSeePropertyAsync(db, principal, row.PropertyId))
                return (false, "You do not have access to that property.");

            var actor = ActorOf(principal);
            var label = row.GuardUser != null ? (row.GuardUser.Username ?? row.GuardUser.Email) : "Unknown guard";
            db.ShiftAssignments.Remove(row);
            db.AuditLogs.Add(new AuditLog
            {
                Actor = EmergencyExitService.Trunc(actor, 256),
                Category = "Supervision",
                Action = "Roster removed",
                Detail = $"Removed {label} from {row.Property?.Name} {row.ShiftName} on {row.Date:yyyy-MM-dd}",
                OrganizationId = row.Property?.OrganizationId,
                PropertyId = row.PropertyId
            });
            if (row.GuardUser != null)
                GuardNotifications.Add(db, row.GuardUser, NotifType,
                    $"Your {row.ShiftName} roster at {row.Property?.Name} on {row.Date:ddd dd MMM} was removed by {actor}.",
                    "/Guard/Dashboard");
            await db.SaveChangesAsync();
            return (true, $"Removed {label} from the roster.");
        }
    }
}
