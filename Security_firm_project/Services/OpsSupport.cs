using Microsoft.EntityFrameworkCore;
using Security_firm_project.Data;
using Security_firm_project.Models;

namespace Security_firm_project.Services
{
    /// <summary>Shared queries for the Operations Admin portal (org-scoped by existing tenant filters).</summary>
    public static class OpsSupport
    {
        public const int FeedTake = 25;

        public sealed class PropertyLiveRow
        {
            public int PropertyId { get; set; }
            public string PropertyName { get; set; } = "";
            public string Address { get; set; } = "";
            public int? RegionId { get; set; }
            public string RegionName { get; set; } = "Unassigned";
            public int? ZoneId { get; set; }
            public string ZoneName { get; set; } = "Unassigned";
            public int Required { get; set; }
            /// <summary>The property's own current shift (e.g. Morning, Night) that Required and Rostered refer to.</summary>
            public string ShiftName { get; set; } = "";
            public int OnDuty { get; set; }
            public int Rostered { get; set; }
            public List<string> GuardsOnShift { get; set; } = new();
            public DateTime? LastScanUtc { get; set; }
            public int OpenIncidents { get; set; }
            public string Coverage =>
                Required <= 0 && OnDuty <= 0 ? "idle" :
                OnDuty <= 0 && Required > 0 ? "uncovered" :
                OnDuty >= Required ? "covered" : "short";
        }

        public sealed class AlertItem
        {
            public DateTime AtUtc { get; set; }
            public string Kind { get; set; } = "";
            public string Message { get; set; } = "";
            public string? Href { get; set; }
        }

        public static bool IsNightShift(string? name) =>
            !string.IsNullOrWhiteSpace(name) &&
            name.Contains("night", StringComparison.OrdinalIgnoreCase);

        public static int RequiredFor(Property property, string? shiftName) =>
            IsNightShift(shiftName) ? property.NightGuardsRequired : property.DayGuardsRequired;

        public static IEnumerable<string> GuardKeys(User g)
        {
            if (!string.IsNullOrWhiteSpace(g.Username)) yield return g.Username.Trim();
            if (!string.IsNullOrWhiteSpace(g.Email)) yield return g.Email.Trim();
            yield return GuardIdentity.CanonicalId(g);
        }

        public static bool MatchesGuard(IEnumerable<string> keys, string? guardId) =>
            !string.IsNullOrWhiteSpace(guardId) &&
            keys.Any(k => string.Equals(k, guardId.Trim(), StringComparison.OrdinalIgnoreCase));

        public static async Task<List<Property>> OrgPropertiesAsync(Security_firm_projectContext db, int orgId) =>
            await db.Properties.AsNoTracking()
                .Include(s => s.Zone)!.ThenInclude(z => z!.Region)
                
                .Where(s => s.OrganizationId == orgId)
                .OrderBy(s => s.Name)
                .ToListAsync();

        public static async Task<List<PropertyLiveRow>> LiveBoardAsync(
            Security_firm_projectContext db, int orgId, string shiftName, DateTime eatToday,
            int? regionId = null, int? zoneId = null)
        {
            var properties = await OrgPropertiesAsync(db, orgId);
            if (regionId == 0)
                properties = properties.Where(s => s.ZoneId == null || s.Zone?.RegionId == null).ToList();
            else if (regionId is int rid)
                properties = properties.Where(s => s.Zone?.RegionId == rid).ToList();
            if (zoneId == 0)
                properties = properties.Where(s => s.ZoneId == null).ToList();
            else if (zoneId is int zid)
                properties = properties.Where(s => s.ZoneId == zid).ToList();

            var propertyIds = properties.Select(s => s.Id).ToList();
            var openAtt = await db.Attendance.AsNoTracking()
                .Where(a => a.CheckOutTimestamp == null && a.Timestamp >= ShiftRoster.StaleCutoffUtc() && a.PropertyId != null && propertyIds.Contains(a.PropertyId.Value))
                .ToListAsync();

            // Each property has its own shifts (Morning/Noon/Night, Day/Night...): resolve the current one per property, then read its
            // required headcount from the Guard allocation requirements (shift + day type), falling back to the property's Day/Night counts.
            var shiftByProp = new Dictionary<int, string>();
            foreach (var s in properties)
            {
                try
                {
                    var cs = await ShiftResolver.ResolveForOrgAsync(db, orgId, null, s.Id);
                    shiftByProp[s.Id] = string.IsNullOrWhiteSpace(cs.Name) ? shiftName : cs.Name;
                }
                catch { shiftByProp[s.Id] = shiftName; }
            }
            var requiredNow = await GuardAllocationService.RequiredNowAsync(db, properties, shiftByProp, eatToday);

            var roster = await db.ShiftAssignments.AsNoTracking()
                .Include(a => a.GuardUser)
                .Where(a => a.OrganizationId == orgId && a.Date == eatToday
                    && propertyIds.Contains(a.PropertyId))
                .ToListAsync();

            var openInc = await db.DigitalOB.AsNoTracking()
                .Where(o => o.Status != "Resolved" && propertyIds.Contains(o.PropertyId))
                .GroupBy(o => o.PropertyId)
                .Select(g => new { PropertyId = g.Key, Count = g.Count() })
                .ToDictionaryAsync(x => x.PropertyId, x => x.Count);

            var lastScans = await db.PatrolScans.AsNoTracking()
                .Where(s => s.PatrolRound != null && propertyIds.Contains(s.PatrolRound.PropertyId))
                .GroupBy(s => s.PatrolRound!.PropertyId)
                .Select(g => new { PropertyId = g.Key, At = g.Max(x => x.ScannedAt) })
                .ToDictionaryAsync(x => x.PropertyId, x => x.At);

            var rows = new List<PropertyLiveRow>();
            foreach (var s in properties)
            {
                var attHere = openAtt.Where(a => a.PropertyId == s.Id).ToList();
                var myShift = shiftByProp.TryGetValue(s.Id, out var msn) ? msn : shiftName;
                var rosHere = roster.Where(a => a.PropertyId == s.Id && a.GuardUser != null && string.Equals(a.ShiftName, myShift, StringComparison.OrdinalIgnoreCase)).Select(a => a.GuardUser!).ToList();
                var names = new List<string>();
                foreach (var a in attHere)
                {
                    if (!string.IsNullOrWhiteSpace(a.GuardId) &&
                        !names.Any(n => string.Equals(n, a.GuardId, StringComparison.OrdinalIgnoreCase)))
                        names.Add(a.GuardId);
                }
                foreach (var g in rosHere)
                {
                    var label = GuardIdentity.CanonicalId(g);
                    if (!names.Any(n => MatchesGuard(GuardKeys(g).Concat(new[] { label }), n)))
                        names.Add(label);
                }

                rows.Add(new PropertyLiveRow
                {
                    PropertyId = s.Id,
                    PropertyName = s.Name,
                    Address = s.Address ?? "",
                    RegionId = s.Zone?.RegionId,
                    RegionName = s.Zone?.Region?.Name ?? "Unassigned",
                    ZoneId = s.ZoneId,
                    ZoneName = s.Zone?.Name ?? "Unassigned",
                    Required = requiredNow.TryGetValue(s.Id, out var rq) ? rq : RequiredFor(s, myShift),
                    ShiftName = myShift,
                    OnDuty = attHere.Select(a => a.GuardId).Where(x => !string.IsNullOrWhiteSpace(x))
                        .Distinct(StringComparer.OrdinalIgnoreCase).Count(),
                    Rostered = rosHere.Select(g => g.Id).Distinct().Count(),
                    GuardsOnShift = names,
                    LastScanUtc = lastScans.TryGetValue(s.Id, out var at) ? at : null,
                    OpenIncidents = openInc.TryGetValue(s.Id, out var c) ? c : 0
                });
            }
            return rows;
        }

        public static async Task<List<AlertItem>> AlertsAsync(Security_firm_projectContext db, int orgId, DateTime todayUtcFrom, DateTime todayUtcTo)
        {
            var items = new List<AlertItem>();

            var notes = await db.AdminNotifications.AsNoTracking()
                .Where(Security_firm_projectContext.AdminBellAllowed)
                .Where(n => n.OrganizationId == orgId)
                .OrderByDescending(n => n.CreatedAt)
                .Take(FeedTake)
                .ToListAsync();
            foreach (var n in notes)
            {
                var href = n.Link;
                if (!string.IsNullOrEmpty(href) && href.StartsWith("/Admin", StringComparison.OrdinalIgnoreCase))
                    href = MapAdminLink(href);
                items.Add(new AlertItem { AtUtc = n.CreatedAt, Kind = n.Type, Message = RefLabels.NoIds(n.Message), Href = href });
            }

            var problem = PatrolService.ProblemStatuses;
            var rounds = await db.PatrolRounds.AsNoTracking().Include(r => r.Property)
                .Where(r => r.OrganizationId == orgId && problem.Contains(r.Status)
                    && ((r.StartedAt ?? r.ScheduledFor ?? r.FinishedAt) >= todayUtcFrom
                        && (r.StartedAt ?? r.ScheduledFor ?? r.FinishedAt) < todayUtcTo))
                .OrderByDescending(r => r.StartedAt ?? r.ScheduledFor ?? r.FinishedAt)
                .Take(FeedTake)
                .ToListAsync();
            foreach (var r in rounds)
            {
                var at = r.FinishedAt ?? r.DueAt ?? r.StartedAt ?? r.ScheduledFor ?? DateTime.UtcNow;
                items.Add(new AlertItem
                {
                    AtUtc = at,
                    Kind = "Patrol" + r.Status,
                    Message = $"{r.Status} patrol at {r.Property?.Name ?? "property"} ({r.RouteName ?? "round"})" +
                              (string.IsNullOrWhiteSpace(r.GuardId) ? "" : $" — {r.GuardId}"),
                    Href = "/Ops/Patrols"
                });
            }

            var critical = await db.DigitalOB.AsNoTracking().Include(o => o.Property)
                .Where(o => o.Priority == "Critical" && o.Status != "Resolved" && o.Property != null && o.Property.OrganizationId == orgId)
                .OrderByDescending(o => o.Timestamp)
                .Take(10)
                .ToListAsync();
            foreach (var o in critical)
            {
                items.Add(new AlertItem
                {
                    AtUtc = o.Timestamp,
                    Kind = "CriticalIncident",
                    Message = $"Critical {o.IncidentType} at {o.Property?.Name}",
                    Href = "/Ops/Incidents/" + o.Id
                });
            }

            return items
                .OrderByDescending(i => i.AtUtc)
                .Take(FeedTake)
                .ToList();
        }

        private static string? MapAdminLink(string href)
        {
            if (href.Contains("/Incidents", StringComparison.OrdinalIgnoreCase) || href.Contains("DigitalOB", StringComparison.OrdinalIgnoreCase))
                return "/Ops/Incidents";
            if (href.Contains("Patrol", StringComparison.OrdinalIgnoreCase))
                return "/Ops/Patrols";
            if (href.Contains("Attendance", StringComparison.OrdinalIgnoreCase) || href.Contains("LateCheckIn", StringComparison.OrdinalIgnoreCase))
                return "/Ops/Attendance";
            if (href.Contains("Emergency", StringComparison.OrdinalIgnoreCase))
                return "/Ops/Incidents";
            return "/Ops/Home";
        }

        public static async Task LogAuditAsync(Security_firm_projectContext db, string actor, string category, string action, string detail, string status = "Success", int? organizationId = null, int? propertyId = null)
        {
            AuditTrail.Add(db, category, action, actor, detail, status, organizationId, propertyId);
            await db.SaveChangesAsync();
        }

        public static DateTime TodayUtcStartEat() => PatrolService.FromEat(KenyaTime.Today());
        public static DateTime TodayUtcEndEat() => PatrolService.FromEat(KenyaTime.Today().AddDays(1));
    }
}
