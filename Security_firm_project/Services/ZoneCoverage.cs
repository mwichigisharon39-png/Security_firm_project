using Microsoft.EntityFrameworkCore;
using Security_firm_project.Data;
using Security_firm_project.Models;

namespace Security_firm_project.Services
{
    /// <summary>
    /// NAN-47: zone and region cover is "ticked only".
    /// Giving a supervisor a zone, cluster or region keeps the SupervisorZones / SupervisorRegions row (for the "via zone" label and the
    /// new-property prompt) but the supervisor only covers the properties Ops ticked, stored as normal PropertySupervisors links.
    /// A new property added to (or moved into) a covered zone does not reach anybody until Ops answers the prompt.
    /// </summary>
    public static class ZoneCoverage
    {
        /// <summary>Ops bell type for "a new property is in a zone that supervisors cover".</summary>
        public const string PromptType = "NewPropertyInZone";
        /// <summary>Supervisor bell type for "you were given a new property" (offers Give it to a site manager).</summary>
        public const string GivenType = "NewPropertyGiven";

        public static string PromptLink(int propertyId) => $"/Ops/Coverage/NewProperty/{propertyId}";
        public static string GiveLink(int propertyId) => $"/Supervisor/Managers/Give?propertyId={propertyId}";

        /// <summary>One property offered in the tick list.</summary>
        public sealed record PropertyTick(int Id, string Name, string Group, bool AlreadyLinked);

        /// <summary>Zone ids reached from the chosen zones and regions: the zones themselves, their clusters, and every zone (and cluster) under a region.</summary>
        public static async Task<List<int>> ExpandZoneIdsAsync(Security_firm_projectContext db, int orgId, IEnumerable<int>? zoneIds, IEnumerable<int>? regionIds)
        {
            var z = (zoneIds ?? Enumerable.Empty<int>()).Distinct().ToList();
            var r = (regionIds ?? Enumerable.Empty<int>()).Distinct().ToList();
            var zones = await db.Zones.IgnoreQueryFilters().AsNoTracking().Where(x => x.OrganizationId == orgId)
                .Select(x => new { x.Id, x.RegionId, x.ParentZoneId }).ToListAsync();
            var ids = zones.Where(x => z.Contains(x.Id) || (x.RegionId is int rid && r.Contains(rid))).Select(x => x.Id).ToHashSet();
            foreach (var c in zones.Where(x => x.ParentZoneId is int p && ids.Contains(p))) ids.Add(c.Id);   // clusters inside chosen zones
            return ids.ToList();
        }

        /// <summary>The org's properties inside the chosen zones / regions (with clusters), for the tick list. Ordered by group then name.</summary>
        public static async Task<List<PropertyTick>> PropertiesForTicksAsync(Security_firm_projectContext db, int orgId, IEnumerable<int>? zoneIds, IEnumerable<int>? regionIds, int? supervisorId)
        {
            var zids = await ExpandZoneIdsAsync(db, orgId, zoneIds, regionIds);
            if (zids.Count == 0) return new();
            var zoneNames = await db.Zones.IgnoreQueryFilters().AsNoTracking().Where(x => zids.Contains(x.Id))
                .Select(x => new { x.Id, x.Name, Parent = x.ParentZone != null ? x.ParentZone.Name : null }).ToListAsync();
            var props = await db.Properties.IgnoreQueryFilters().AsNoTracking()
                .Where(p => p.OrganizationId == orgId && p.ZoneId != null && zids.Contains(p.ZoneId.Value))
                .Select(p => new { p.Id, p.Name, p.ZoneId }).ToListAsync();
            var linked = supervisorId is int sid ? (await PropertySupervisorLinks.PropertyIdsAsync(db, sid)).ToHashSet() : new HashSet<int>();
            return props.Select(p =>
                {
                    var zn = zoneNames.FirstOrDefault(x => x.Id == p.ZoneId);
                    var group = zn == null ? "" : (zn.Parent != null ? $"{zn.Parent} › {zn.Name}" : zn.Name);
                    return new PropertyTick(p.Id, p.Name ?? $"Property {p.Id}", group, linked.Contains(p.Id));
                })
                .OrderBy(t => t.Group, StringComparer.OrdinalIgnoreCase).ThenBy(t => t.Name, StringComparer.OrdinalIgnoreCase).ToList();
        }

        /// <summary>
        /// Gives a supervisor zones and/or regions with ticked-only cover: adds the SupervisorZones / SupervisorRegions rows and links only
        /// the ticked properties. <paramref name="tickedPropertyIds"/> null = Ops did not untick anything (every property in those areas).
        /// Ticked ids outside the chosen areas are ignored. The caller saves. Returns how many properties were linked and offered.
        /// </summary>
        public static async Task<(int Linked, int Offered)> ApplyTickedAsync(Security_firm_projectContext db, User sup, IEnumerable<int>? zoneIds, IEnumerable<int>? regionIds,
            IEnumerable<int>? tickedPropertyIds, string actor)
        {
            if (sup.OrganizationId is not int orgId) return (0, 0);
            var z = (zoneIds ?? Enumerable.Empty<int>()).Distinct().ToList();
            var r = (regionIds ?? Enumerable.Empty<int>()).Distinct().ToList();
            var orgZones = await db.Zones.IgnoreQueryFilters().Where(x => x.OrganizationId == orgId && z.Contains(x.Id)).Select(x => x.Id).ToListAsync();
            var orgRegions = await db.Regions.IgnoreQueryFilters().Where(x => x.OrganizationId == orgId && r.Contains(x.Id)).Select(x => x.Id).ToListAsync();
            var haveZones = await db.SupervisorZones.IgnoreQueryFilters().Where(x => x.UserId == sup.Id).Select(x => x.ZoneId).ToListAsync();
            var haveRegions = await db.SupervisorRegions.IgnoreQueryFilters().Where(x => x.UserId == sup.Id).Select(x => x.RegionId).ToListAsync();
            foreach (var zid in orgZones.Where(x => !haveZones.Contains(x)))
                db.SupervisorZones.Add(new SupervisorZone { UserId = sup.Id, ZoneId = zid, AssignedAt = DateTime.UtcNow });
            foreach (var rid in orgRegions.Where(x => !haveRegions.Contains(x)))
                db.SupervisorRegions.Add(new SupervisorRegion { UserId = sup.Id, RegionId = rid, AssignedAt = DateTime.UtcNow });

            var offered = await PropertiesForTicksAsync(db, orgId, orgZones, orgRegions, null);
            var ticked = tickedPropertyIds == null ? null : tickedPropertyIds.ToHashSet();
            var give = offered.Where(t => ticked == null || ticked.Contains(t.Id)).Select(t => t.Id).ToList();
            var linked = 0;
            foreach (var pid in give)
            {
                var prop = await db.Properties.IgnoreQueryFilters().FirstOrDefaultAsync(p => p.Id == pid);
                if (prop == null) continue;
                var res = await SupervisorManagement.AllocateAsync(db, sup, prop, actor);
                if (res.Ok) linked++;
            }
            return (linked, offered.Count);
        }

        /// <summary>
        /// Takes a zone away from a supervisor: removes the SupervisorZones row and the supervisor's links to properties in that zone
        /// (and its clusters). Links to properties elsewhere are kept. The caller saves.
        /// </summary>
        public static async Task<int> RemoveZoneAsync(Security_firm_projectContext db, User sup, int zoneId, string actor)
        {
            var rows = await db.SupervisorZones.IgnoreQueryFilters().Where(x => x.UserId == sup.Id && x.ZoneId == zoneId).ToListAsync();
            db.SupervisorZones.RemoveRange(rows);
            return await UnlinkAreaAsync(db, sup, new[] { zoneId }, Array.Empty<int>(), actor);
        }

        /// <summary>Same as <see cref="RemoveZoneAsync"/> for a region (removes links to properties in the region's zones and clusters).</summary>
        public static async Task<int> RemoveRegionAsync(Security_firm_projectContext db, User sup, int regionId, string actor)
        {
            var rows = await db.SupervisorRegions.IgnoreQueryFilters().Where(x => x.UserId == sup.Id && x.RegionId == regionId).ToListAsync();
            db.SupervisorRegions.RemoveRange(rows);
            return await UnlinkAreaAsync(db, sup, Array.Empty<int>(), new[] { regionId }, actor);
        }

        private static async Task<int> UnlinkAreaAsync(Security_firm_projectContext db, User sup, int[] zoneIds, int[] regionIds, string actor)
        {
            if (sup.OrganizationId is not int orgId) return 0;
            var props = await PropertiesForTicksAsync(db, orgId, zoneIds, regionIds, sup.Id);
            var n = 0;
            foreach (var t in props.Where(t => t.AlreadyLinked))
            {
                var prop = await db.Properties.IgnoreQueryFilters().FirstOrDefaultAsync(p => p.Id == t.Id);
                if (prop == null) continue;
                if (SupervisorManagement.Remove(db, sup, prop, actor).Ok) n++;
            }
            return n;
        }

        /// <summary>
        /// Zone or region supervisors of the property's zone (the zone, its parent zone for a cluster, and the zone's region) who are NOT linked
        /// to the property yet. These are the people Ops is asked about when a property arrives in the zone.
        /// </summary>
        public static async Task<List<User>> ZoneHoldersWithoutLinkAsync(Security_firm_projectContext db, Property property)
        {
            var holders = await ZoneHolderIdsAsync(db, property);
            if (holders.Count == 0) return new();
            var linked = await PropertySupervisorLinks.SupervisorIdsAsync(db, property.Id);
            var ids = holders.Where(h => !linked.Contains(h)).ToList();
            if (ids.Count == 0) return new();
            return await db.Users.IgnoreQueryFilters().Where(u => ids.Contains(u.Id) && u.Role == "Supervisor" && !u.IsDisabled
                    && u.OrganizationId == property.OrganizationId && u.ReportsToUserId == null)
                .OrderBy(u => u.Username ?? u.Email).ToListAsync();
        }

        /// <summary>Supervisor ids holding the property's zone, its parent zone (clusters) or the zone's region.</summary>
        public static async Task<List<int>> ZoneHolderIdsAsync(Security_firm_projectContext db, Property property)
        {
            if (property.ZoneId is not int zid) return new();
            var zone = await db.Zones.IgnoreQueryFilters().AsNoTracking().Where(z => z.Id == zid).Select(z => new { z.Id, z.ParentZoneId, z.RegionId }).FirstOrDefaultAsync();
            if (zone == null) return new();
            var parentRegion = zone.ParentZoneId is int pz
                ? await db.Zones.IgnoreQueryFilters().AsNoTracking().Where(z => z.Id == pz).Select(z => z.RegionId).FirstOrDefaultAsync() : null;
            var ids = await db.SupervisorZones.IgnoreQueryFilters().Where(sz => sz.ZoneId == zone.Id || (zone.ParentZoneId != null && sz.ZoneId == zone.ParentZoneId))
                .Select(sz => sz.UserId).ToListAsync();
            var regionIds = new[] { zone.RegionId, parentRegion }.Where(x => x != null).Select(x => x!.Value).Distinct().ToList();
            if (regionIds.Count > 0)
                ids.AddRange(await db.SupervisorRegions.IgnoreQueryFilters().Where(sr => regionIds.Contains(sr.RegionId)).Select(sr => sr.UserId).ToListAsync());
            return ids.Distinct().ToList();
        }

        /// <summary>"via Westlands zone" (or "via Nairobi region") when the supervisor got this property from a zone or region they hold; else null.</summary>
        public static string? ViaLabel(int propertyZoneId, int? propertyParentZoneId, int? propertyRegionId,
            IReadOnlyDictionary<int, string> heldZones, IReadOnlyDictionary<int, string> heldRegions)
        {
            if (heldZones.TryGetValue(propertyZoneId, out var zn)) return $"via {zn} zone";
            if (propertyParentZoneId is int pz && heldZones.TryGetValue(pz, out var pn)) return $"via {pn} zone";
            if (propertyRegionId is int rid && heldRegions.TryGetValue(rid, out var rn)) return $"via {rn} region";
            return null;
        }

        /// <summary>Names of every supervisor linked to each property (links plus the legacy single field), with "via zone" labels. For lists on Ops, client and admin pages.</summary>
        public static async Task<Dictionary<int, List<(User User, string? Via)>>> SupervisorsByPropertyAsync(Security_firm_projectContext db, ICollection<int> propertyIds)
        {
            var result = propertyIds.Distinct().ToDictionary(id => id, _ => new List<(User, string?)>());
            if (result.Count == 0) return result;
            var ids = result.Keys.ToList();
            var links = await db.PropertySupervisors.IgnoreQueryFilters().AsNoTracking().Where(x => ids.Contains(x.PropertyId))
                .Select(x => new { x.PropertyId, x.SupervisorUserId }).ToListAsync();
            var props = await db.Properties.IgnoreQueryFilters().AsNoTracking().Where(p => ids.Contains(p.Id))
                .Select(p => new { p.Id, p.SupervisorUserId, p.ZoneId, Parent = p.Zone != null ? p.Zone.ParentZoneId : null, Region = p.Zone != null ? p.Zone.RegionId : null }).ToListAsync();
            var pairs = links.Select(l => (l.PropertyId, l.SupervisorUserId)).ToList();
            foreach (var p in props) if (p.SupervisorUserId is int m) pairs.Add((p.Id, m));   // legacy single field, fallback only
            pairs = pairs.Distinct().ToList();
            var supIds = pairs.Select(x => x.SupervisorUserId).Distinct().ToList();
            var users = await db.Users.IgnoreQueryFilters().AsNoTracking().Where(u => supIds.Contains(u.Id) && u.Role == "Supervisor" && !u.IsDisabled && u.ReportsToUserId == null)
                .ToDictionaryAsync(u => u.Id);
            var heldZones = await db.SupervisorZones.IgnoreQueryFilters().AsNoTracking().Where(x => supIds.Contains(x.UserId))
                .Select(x => new { x.UserId, x.ZoneId, x.Zone.Name }).ToListAsync();
            var heldRegions = await db.SupervisorRegions.IgnoreQueryFilters().AsNoTracking().Where(x => supIds.Contains(x.UserId))
                .Select(x => new { x.UserId, x.RegionId, x.Region.Name }).ToListAsync();
            foreach (var (pid, sid) in pairs)
            {
                if (!users.TryGetValue(sid, out var u)) continue;
                var p = props.First(x => x.Id == pid);
                string? via = null;
                if (p.ZoneId is int zid)
                    via = ViaLabel(zid, p.Parent, p.Region,
                        heldZones.Where(x => x.UserId == sid).GroupBy(x => x.ZoneId).ToDictionary(g => g.Key, g => g.First().Name),
                        heldRegions.Where(x => x.UserId == sid).GroupBy(x => x.RegionId).ToDictionary(g => g.Key, g => g.First().Name));
                result[pid].Add((u, via));
            }
            foreach (var k in result.Keys.ToList())
                result[k] = result[k].OrderBy(x => x.Item1.Username ?? x.Item1.Email, StringComparer.OrdinalIgnoreCase).ToList();
            return result;
        }

        public static string Display(User u) => !string.IsNullOrWhiteSpace(u.Username) ? u.Username! : (u.Email ?? $"user {u.Id}");

        /// <summary>Plain list for one property: "Mary Atieno, John Kamau (via Westlands zone)".</summary>
        public static string Joined(IEnumerable<(User User, string? Via)> list) =>
            string.Join(", ", list.Select(x => Display(x.User) + (x.Via == null ? "" : $" ({x.Via})")));

        // ------------------------------------------------------------------ new property in a covered zone

        /// <summary>Properties added to a zone, or moved into a different zone, in this save (captured before the save).</summary>
        public static List<Property> CaptureZoneArrivals(Security_firm_projectContext db)
        {
            var list = new List<Property>();
            foreach (var e in db.ChangeTracker.Entries<Property>())
            {
                if (e.State == EntityState.Added && (e.Entity.ZoneId != null || e.Entity.Zone != null)) list.Add(e.Entity);
                else if (e.State == EntityState.Modified)
                {
                    var prop = e.Property(p => p.ZoneId);
                    if (prop.IsModified && e.Entity.ZoneId != null && !Equals(prop.OriginalValue, prop.CurrentValue)) list.Add(e.Entity);
                }
            }
            return list;
        }

        /// <summary>
        /// After the save: for every arrived property whose zone (or parent zone / region) has supervisors who are not linked yet, adds one Ops
        /// bell item linking to the prompt (skipped when an unanswered one is already there). Returns the notifications added (caller saves).
        /// </summary>
        public static async Task<List<AdminNotification>> BuildPromptsAsync(Security_firm_projectContext db, List<Property> arrived, string actor, CancellationToken ct)
        {
            var added = new List<AdminNotification>();
            foreach (var p in arrived.Where(p => p.Id > 0 && p.ZoneId != null).GroupBy(p => p.Id).Select(g => g.First()))
            {
                var holders = await ZoneHoldersWithoutLinkAsync(db, p);
                if (holders.Count == 0) continue;
                var link = PromptLink(p.Id);
                if (await db.AdminNotifications.IgnoreQueryFilters().AnyAsync(n => n.Type == PromptType && n.Link == link && n.ReadAt == null, ct)) continue;
                var zoneName = await db.Zones.IgnoreQueryFilters().Where(z => z.Id == p.ZoneId).Select(z => z.Name).FirstOrDefaultAsync(ct) ?? "its zone";
                var n = new AdminNotification
                {
                    OrganizationId = p.OrganizationId, Type = PromptType, Link = link, CreatedAt = DateTime.UtcNow,
                    CreatedBy = EmergencyExitService.Trunc(string.IsNullOrWhiteSpace(actor) ? "system" : actor, 120),
                    Message = EmergencyExitService.Trunc($"New property {p.Name} is in {zoneName}. Choose which zone supervisors get it ({holders.Count} waiting).", 300)
                };
                db.AdminNotifications.Add(n);
                added.Add(n);
            }
            return added;
        }
    }
}
