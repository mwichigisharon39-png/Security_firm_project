using System.Security.Claims;
using Microsoft.EntityFrameworkCore;
using Security_firm_project.Data;
using Security_firm_project.Models;

namespace Security_firm_project.Services
{
    /// <summary>
    /// Temporary shift cover for a property. Persists as Digital OB "Guard Cover" + audit + notifications.
    /// Never changes User.AssignedProperty — cover is for this shift/property only; on-site counts after check-in.
    /// </summary>
    public static class GuardCoverAssignment
    {
        public const string Category = "Guard Cover";

        public sealed class Candidate
        {
            public int UserId { get; set; }
            public string Id { get; set; } = "";
            public string Name { get; set; } = "";
            public string? HomeProperty { get; set; }
            public bool SameProperty { get; set; }
            /// <summary>Dropdown label (includes "From other property: …" when cross-site).</summary>
            public string Label { get; set; } = "";
            public User User { get; set; } = null!;
            /// <summary>NAN-43: amber warning (off day / leave / resting after a long shift): still selectable.</summary>
            public string? Warning { get; set; }
        }

        public sealed class MissingGuard
        {
            public int UserId { get; set; }
            public string Id { get; set; } = "";
            public string Name { get; set; } = "";
        }

        public sealed class PropertyCoverState
        {
            public Property Property { get; set; } = null!;
            public int Required { get; set; }
            public int OnPropertyCount { get; set; }
            public int Missing => Math.Max(0, Required - OnPropertyCount);
            public List<Candidate> Candidates { get; set; } = new();
            public List<MissingGuard> NotOnProperty { get; set; } = new();
            public List<DigitalOB> Covers { get; set; } = new();
            public string ShiftName { get; set; } = "";
        }

        private static string ActorOf(ClaimsPrincipal u) =>
            u.FindFirstValue(ClaimTypes.Name) ?? u.Identity?.Name ?? "Unknown";

        /// <summary>
        /// Build cover state for the given properties (already scope-filtered). Same-site candidates preferred;
        /// when <paramref name="allowCrossProperty"/> is true, other org guards not checked in anywhere are
        /// appended with a clear label. Never includes anyone with an open check-in.
        /// </summary>
        public static async Task<List<PropertyCoverState>> LoadStatesAsync(
            Security_firm_projectContext db,
            ClaimsPrincipal principal,
            IReadOnlyList<Property> properties,
            bool allowCrossProperty)
        {
            var result = new List<PropertyCoverState>();
            if (properties.Count == 0) return result;

            var orgId = await ShiftResolver.ResolveOrgIdAsync(db, principal);
            var shift = await ShiftResolver.ResolveForOrgAsync(db, orgId);
            var night = shift.Name.Contains("night", StringComparison.OrdinalIgnoreCase);
            var propertyIds = properties.Select(s => s.Id).ToList();
            var shiftByProp = new Dictionary<int, string>();
            var windowByProp = new Dictionary<int, (DateTime Start, DateTime End)>();
            var nowEat = PatrolService.ToEat(DateTime.UtcNow);
            foreach (var sp in properties)
            {
                ShiftResolver.CurrentShift cs;
                try { cs = await ShiftResolver.ResolveForOrgAsync(db, orgId, null, sp.Id); } catch { cs = shift; }
                shiftByProp[sp.Id] = cs.Name;
                // NAN-43: the cover window runs from now to the end of the shift running at the property.
                var end = nowEat.AddHours(OnDuty.FallbackShiftHours);
                if (cs.Start != cs.End)
                {
                    var iv = ShiftRoster.Interval(PatrolService.ShiftDay(nowEat, cs.Start, cs.End), cs.Start, cs.End);
                    if (iv.End > nowEat) end = iv.End;
                }
                windowByProp[sp.Id] = (nowEat, end);
            }
            var requiredNow = await GuardAllocationService.RequiredNowAsync(db, properties, shiftByProp, KenyaTime.Today());

            var guardsQ = db.Users.Where(u => u.Role == "Guard" && u.OrganizationId == orgId && !u.IsDisabled);
            if (!allowCrossProperty)
                guardsQ = guardsQ.Where(u => u.AssignedPropertyId != null && propertyIds.Contains(u.AssignedPropertyId.Value));
            var guards = await guardsQ.ToListAsync();

            var open = await db.Attendance.Where(a => a.CheckOutTimestamp == null && a.Timestamp >= OnDuty.HardCutUtc() && (a.ExtendedUntilUtc ?? a.PlannedEndUtc ?? a.Timestamp.AddHours(OnDuty.FallbackShiftHours)) >= OnDuty.GraceCutUtc()).ToListAsync();
            var shiftStartUtc = DateTime.UtcNow.AddHours(-16);
            var covers = await db.DigitalOB.Where(o => o.IncidentType == Category && propertyIds.Contains(o.PropertyId)
                && o.Timestamp >= shiftStartUtc && o.Shift == shift.Name)
                .OrderByDescending(o => o.Timestamp).ToListAsync();
            var coveringIds = covers.Select(c => (c.GuardId ?? "").ToLower()).ToHashSet();
            // NAN-43: roster rows that clash with the cover window (rostered at another property) block a guard.
            var rosterRows = await db.ShiftAssignments.AsNoTracking().Include(a => a.Property)
                .Where(a => a.OrganizationId == orgId && a.Date >= nowEat.Date.AddDays(-1) && a.Date <= nowEat.Date.AddDays(1)).ToListAsync();

            foreach (var s in properties)
            {
                var myShift = shiftByProp.TryGetValue(s.Id, out var msn) ? msn : shift.Name;
                var required = requiredNow.TryGetValue(s.Id, out var rqn) ? rqn : (night ? s.NightGuardsRequired : s.DayGuardsRequired);
                var onPropertyOpen = open.Where(a => a.PropertyId == s.Id).ToList();
                var onPropertyCount = onPropertyOpen
                    .Select(a => a.GuardId)
                    .Where(g => !string.IsNullOrWhiteSpace(g))
                    .Distinct(StringComparer.OrdinalIgnoreCase)
                    .Count();

                var propertyName = (s.Name ?? "").Trim();
                // Roster overrides the home property for expected-on-duty math (does not mutate the allocation).
                var mine = await ShiftRoster.ExpectedGuardsAsync(db, s, KenyaTime.Today(), myShift);
                if (mine.Count == 0)
                {
                    mine = guards.Where(g => g.AssignedPropertyId == s.Id).ToList();
                }

                var notOnProperty = new List<MissingGuard>();
                foreach (var g in mine)
                {
                    var keys = EmergencyExitService.GuardKeys(g);
                    var gOpen = open.Where(a => keys.Contains(a.GuardId.ToLower())).OrderByDescending(a => a.Timestamp).FirstOrDefault();
                    if (gOpen?.PropertyId == s.Id) continue;
                    notOnProperty.Add(new MissingGuard
                    {
                        UserId = g.Id,
                        Id = GuardIdentity.CanonicalId(g),
                        Name = g.Username ?? g.Email ?? GuardIdentity.CanonicalId(g)
                    });
                }

                var window = windowByProp.TryGetValue(s.Id, out var wv) ? wv : (nowEat, nowEat.AddHours(OnDuty.FallbackShiftHours));
                var avail = await GuardAvailability.ForAsync(db, orgId, guards, window.Item1, window.Item2);
                var candidates = new List<Candidate>();
                void TryAdd(User g, bool sameProperty)
                {
                    if (avail.TryGetValue(g.Id, out var av0) && av0.Blocked) return; // suspended / disabled
                    if (rosterRows.Any(r => r.GuardUserId == g.Id && r.PropertyId != s.Id
                            && ShiftRoster.Overlaps(ShiftRoster.Interval(r.Date, r.StartTime, r.EndTime), window))) return; // rostered elsewhere now
                    var keys = EmergencyExitService.GuardKeys(g);
                    var gOpen = open.Where(a => keys.Contains(a.GuardId.ToLower())).OrderByDescending(a => a.Timestamp).FirstOrDefault();
                    // Never offer anyone currently checked in (anywhere).
                    if (gOpen != null) return;
                    var cid = GuardIdentity.CanonicalId(g);
                    if (coveringIds.Contains(cid.ToLower())) return;
                    if (candidates.Any(c => c.UserId == g.Id)) return;
                    var name = g.Username ?? g.Email ?? cid;
                    var home = PropertyAllocation.HomeName(g);
                    var label = sameProperty
                        ? name
                        : (home == null ? $"{name} (unassigned — temp cover only)" : $"{name} (from {home} — temp cover only)");
                    var warning = avail.TryGetValue(g.Id, out var av) ? av.Warning : null;
                    if (warning != null) label += " ⚠ " + warning;
                    candidates.Add(new Candidate
                    {
                        UserId = g.Id,
                        Id = cid,
                        Name = name,
                        HomeProperty = home,
                        SameProperty = sameProperty,
                        Label = label,
                        User = g,
                        Warning = warning
                    });
                }

                foreach (var g in mine) TryAdd(g, sameProperty: true);
                if (allowCrossProperty)
                {
                    foreach (var g in guards.Where(g => g.AssignedPropertyId != s.Id))
                        TryAdd(g, sameProperty: false);
                }

                result.Add(new PropertyCoverState
                {
                    Property = s,
                    Required = required,
                    OnPropertyCount = onPropertyCount,
                    Candidates = candidates,
                    NotOnProperty = notOnProperty,
                    Covers = covers.Where(c => c.PropertyId == s.Id).ToList(),
                    ShiftName = myShift
                });
            }

            return result;
        }

        /// <summary>
        /// Assign temporary cover. Does NOT modify User.AssignedProperty.
        /// </summary>
        public static async Task<(bool Ok, string Message)> AssignAsync(
            Security_firm_projectContext db,
            ClaimsPrincipal principal,
            int propertyId,
            int coverUserId,
            int? missingUserId,
            string? note,
            bool allowCrossProperty,
            bool confirmed)
        {
            if (!confirmed)
                return (false, "Tick the confirm checkbox to assign temporary cover for this shift.");

            if (!await SupervisorScope.CanSeePropertyAsync(db, principal, propertyId))
                return (false, "You do not have access to that property.");

            var property = await db.Properties.FirstOrDefaultAsync(s => s.Id == propertyId);
            if (property == null)
                return (false, "Property not found.");

            var states = await LoadStatesAsync(db, principal, new[] { property }, allowCrossProperty);
            var row = states.FirstOrDefault();
            if (row == null)
                return (false, "Property not found in scope.");

            if (row.Missing == 0)
                return (false, $"{row.Property.Name} already has {row.OnPropertyCount}/{row.Required} guards on site; no cover needed.");

            var cover = row.Candidates.FirstOrDefault(c => c.UserId == coverUserId);
            if (cover == null)
                return (false, "That guard can't cover: they must not be checked in anywhere, and not already covering this shift.");

            MissingGuard? missing = null;
            if (missingUserId.HasValue)
                missing = row.NotOnProperty.FirstOrDefault(m => m.UserId == missingUserId.Value);
            if (missing != null && missing.UserId == cover.UserId)
                return (false, "The cover guard can't be the missing guard.");

            // Re-check open check-in at assign time (race-safe-ish).
            var coverKeys = EmergencyExitService.GuardKeys(cover.User);
            var stillOpen = await db.Attendance.AnyAsync(a =>
                a.CheckOutTimestamp == null && a.Timestamp >= OnDuty.HardCutUtc() && (a.ExtendedUntilUtc ?? a.PlannedEndUtc ?? a.Timestamp.AddHours(OnDuty.FallbackShiftHours)) >= OnDuty.GraceCutUtc() && coverKeys.Contains(a.GuardId.ToLower()));
            if (stillOpen)
                return (false, "That guard just checked in and can no longer be assigned as cover.");

            var actor = ActorOf(principal);
            var now = DateTime.UtcNow;
            var shiftName = row.ShiftName;
            var forWhom = missing == null ? "a missing slot" : $"{missing.Name} ({missing.Id})";
            var desc = $"Guard cover: {cover.Name} ({cover.Id}) assigned to cover {forWhom} at {row.Property.Name}, {shiftName} shift. "
                     + $"On site {row.OnPropertyCount}/{row.Required} at assignment. Assigned by {actor} at {EmergencyExitService.Eat(now)}."
                     + (cover.Warning != null ? $" Warning when picked: {cover.Warning}." : "")
                     + (string.IsNullOrWhiteSpace(note) ? "" : $" Note: {note.Trim()}");

            var ob = new DigitalOB
            {
                GuardId = cover.Id,
                PropertyId = row.Property.Id,
                IncidentType = Category,
                EntryType = "Incident",
                Priority = "Low",
                Shift = shiftName,
                Timestamp = now,
                Status = "Resolved",
                ResolvedAt = now,
                ResolvedBy = EmergencyExitService.Trunc(actor, 120),
                Description = EmergencyExitService.Trunc(desc, 1000),
                AssignedSupervisor = EmergencyExitService.Trunc(actor, 120),
                GuardAssignedBy = EmergencyExitService.Trunc(actor, 120),
                GuardAssignedAt = now,
                ResolutionNotes = EmergencyExitService.Trunc($"Cover:{cover.Id}|For:{missing?.Id ?? "-"}", 1000)
            };
            db.DigitalOB.Add(ob);
            db.AuditLogs.Add(new AuditLog
            {
                Actor = EmergencyExitService.Trunc(actor, 256),
                Category = "Supervision",
                Action = "Guard Cover Assigned",
                Detail = $"Property: {row.Property.Name} | Shift: {shiftName} | Cover: {cover.Id} | For: {missing?.Id ?? "missing slot"} | On site {row.OnPropertyCount}/{row.Required} | Permanent property unchanged"
            });
            GuardNotifications.Add(db, cover.User, GuardNotifications.CoverAssigned,
                $"You've been assigned to cover {forWhom} at {row.Property.Name} ({shiftName} shift) by {actor}. Please check in at the property.",
                "/AttendancePages/CheckIn", urgent: true);
            if (missing != null)
            {
                var missingUser = await db.Users.FirstOrDefaultAsync(u => u.Id == missing.UserId);
                if (missingUser != null)
                    GuardNotifications.Add(db, missingUser, GuardNotifications.CoverAssigned,
                        $"{cover.Name} has been assigned to cover your slot at {row.Property.Name} ({shiftName} shift) as you're not checked in.",
                        GuardNotifications.HistoryUrl);
            }
            if (row.Property.OrganizationId is int org)
            {
                db.AdminNotifications.Add(new AdminNotification
                {
                    OrganizationId = org,
                    Type = "GuardCover",
                    CreatedBy = EmergencyExitService.Trunc(actor, 120),
                    Message = EmergencyExitService.Trunc($"{actor} assigned {cover.Name} to cover {forWhom} at {row.Property.Name} ({shiftName}).", 300),
                    Link = "/Supervisor/Coverage"
                });
            }

            // Intentionally do NOT set cover.User.AssignedProperty — temporary cover only.
            await db.SaveChangesAsync();
            return (true, $"{cover.Name} assigned to cover {forWhom} at {row.Property.Name}. They've been notified. Permanent property assignment was not changed.");
        }
    }
}