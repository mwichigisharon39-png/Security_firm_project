using System.Security.Claims;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Security_firm_project.Data;
using Security_firm_project.Models;
using Security_firm_project.Services;

namespace Security_firm_project.Pages.Patrol
{
    /// <summary>Shared Region -> Zone -> Property / guard / date filter for the patrol admin pages (scoped to the caller).</summary>
    public class PatrolFilter
    {
        [FromQuery] public int? RegionId { get; set; }
        [FromQuery] public int? ZoneId { get; set; }
        [FromQuery] public int? PropertyId { get; set; }
        [FromQuery] public string? Guard { get; set; }
        [FromQuery] public DateTime? From { get; set; }
        [FromQuery] public DateTime? To { get; set; }
        [FromQuery] public string? Status { get; set; }

        public List<Region> Regions { get; private set; } = new();
        public List<Zone> Zones { get; private set; } = new();
        public List<Property> Properties { get; private set; } = new();

        /// <summary>Loads the scoped option lists and returns the property ids the filter selects.</summary>
        public async Task<List<int>> LoadAsync(Security_firm_projectContext db, ClaimsPrincipal user)
        {
            Properties = await PatrolService.ScopedPropertiesAsync(db, user);
            var zoneIds = await SupervisorScope.VisibleZoneIdsAsync(db, user);
            var regionIds = await SupervisorScope.VisibleRegionIdsAsync(db, user);
            Zones = await db.Zones.AsNoTracking().Where(z => zoneIds == null || zoneIds.Contains(z.Id)).OrderBy(z => z.Name).ToListAsync();
            Regions = await db.Regions.AsNoTracking().Where(r => regionIds == null || regionIds.Contains(r.Id)).OrderBy(r => r.Name).ToListAsync();
            var zoneRegion = Zones.ToDictionary(z => z.Id, z => z.RegionId);
            foreach (var s in Properties) if (s.Zone == null && s.ZoneId.HasValue) s.Zone = Zones.FirstOrDefault(z => z.Id == s.ZoneId);

            IEnumerable<Property> q = Properties;
            if (PropertyId.HasValue) q = q.Where(s => s.Id == PropertyId);
            if (ZoneId == 0) q = q.Where(s => s.ZoneId == null);
            else if (ZoneId.HasValue) q = q.Where(s => s.ZoneId == ZoneId);
            if (RegionId == 0) q = q.Where(s => s.ZoneId == null || zoneRegion.GetValueOrDefault(s.ZoneId.Value) == null);
            else if (RegionId.HasValue) q = q.Where(s => s.ZoneId.HasValue && zoneRegion.GetValueOrDefault(s.ZoneId.Value) == RegionId);
            return q.Select(s => s.Id).ToList();
        }

        public DateTime FromUtc => PatrolService.FromEat((From ?? PatrolService.ToEat(DateTime.UtcNow).Date.AddDays(-6)).Date);
        public DateTime ToUtc => PatrolService.FromEat((To ?? PatrolService.ToEat(DateTime.UtcNow).Date).Date.AddDays(1));

        public IQueryable<PatrolRound> Apply(IQueryable<PatrolRound> q, List<int> propertyIds)
        {
            var from = FromUtc; var to = ToUtc;
            q = q.Where(r => propertyIds.Contains(r.PropertyId))
                 .Where(r => (r.StartedAt ?? r.ScheduledFor ?? r.FinishedAt) >= from && (r.StartedAt ?? r.ScheduledFor ?? r.FinishedAt) < to);
            if (!string.IsNullOrWhiteSpace(Guard))
            {
                var g = Guard.Trim().ToLower();
                q = q.Where(r => r.GuardId.ToLower().Contains(g));
            }
            if (!string.IsNullOrWhiteSpace(Status)) q = q.Where(r => r.Status == Status);
            return q;
        }

        public string ZoneRegionAttr(Property s) => s.ZoneId == null ? "0" : (Zones.FirstOrDefault(z => z.Id == s.ZoneId)?.RegionId?.ToString() ?? "0");

        public string Query(string? extra = null)
        {
            var parts = new List<string>();
            void Add(string k, object? v) { if (v != null && v.ToString() != "") parts.Add(k + "=" + Uri.EscapeDataString(v.ToString()!)); }
            Add("RegionId", RegionId); Add("ZoneId", ZoneId); Add("PropertyId", PropertyId); Add("Guard", Guard);
            Add("From", From?.ToString("yyyy-MM-dd")); Add("To", To?.ToString("yyyy-MM-dd")); Add("Status", Status);
            if (!string.IsNullOrEmpty(extra)) parts.Add(extra);
            return parts.Count == 0 ? "" : "?" + string.Join("&", parts);
        }
    }
}
