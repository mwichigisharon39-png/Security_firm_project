using System.Security.Claims;
using Microsoft.EntityFrameworkCore;
using Security_firm_project.Data;
using Security_firm_project.Models;

namespace Security_firm_project.Services
{
    /// <summary>
    /// Central supervisor scoping: a supervisor only sees the properties they are linked to.
    /// NAN-47 (ticked-only cover): visible properties = properties the supervisor is linked to in PropertySupervisors
    ///                 (giving a zone, cluster or region links only the properties Ops ticked)
    ///                 + fallbacks: the old single field Properties.SupervisorUserId, and the legacy AssignedProperty name match while User.AssignedPropertyId is unset.
    /// Holding a zone or region (SupervisorZones / SupervisorRegions) no longer grants its properties by itself; it is kept for the
    /// "via zone" label and for the Ops prompt when a new property arrives in the zone.
    /// Visible zones / regions = the zones / regions of the visible properties.
    /// Admins / SuperAdmins (and non-supervisors) are not restricted (null = no restriction).
    /// Same "property supervisor and zone supervisors" link used by LateCheckIn / GuardNotifications.
    /// </summary>
    public static class SupervisorScope
    {
        /// <summary>True when the caller is a supervisor (and not an admin), i.e. must be restricted.</summary>
        public static bool IsScoped(ClaimsPrincipal u) =>
            u.IsInRole("Supervisor") && !u.IsInRole("Admin") && !u.IsInRole("SuperAdmin");

        private static string NameOf(ClaimsPrincipal u) => u.FindFirstValue(ClaimTypes.Name) ?? u.Identity?.Name ?? "";

        /// <summary>Resolve the supervisor's DB user by login name / email (same matching as IncidentAssignment).</summary>
        public static async Task<User?> FindAsync(Security_firm_projectContext db, string? name)
        {
            var key = (name ?? "").Trim().ToLower();
            if (key.Length == 0) return null;
            var local = key.Contains('@') ? key.Split('@')[0] : key;
            return await db.Users.FirstOrDefaultAsync(u => u.Role == "Supervisor" &&
                ((u.Email != null && u.Email.ToLower() == key) || (u.Username != null && u.Username.ToLower() == key)
                 || (u.Email != null && u.Email.ToLower() == local + "@security.com")));
        }

        /// <summary>Zone ids the supervisor heads directly (SupervisorZones).</summary>
        public static Task<List<int>> HeadedZoneIdsAsync(Security_firm_projectContext db, User sup) =>
            db.SupervisorZones.Where(sz => sz.UserId == sup.Id).Select(sz => sz.ZoneId).Distinct().ToListAsync();

        /// <summary>Region ids the supervisor heads (SupervisorRegions).</summary>
        public static Task<List<int>> HeadedRegionIdsAsync(Security_firm_projectContext db, User sup) =>
            db.SupervisorRegions.Where(sr => sr.UserId == sup.Id).Select(sr => sr.RegionId).Distinct().ToListAsync();

        /// <summary>Zone ids under regions the supervisor heads.</summary>
        public static async Task<List<int>> ZoneIdsUnderHeadedRegionsAsync(Security_firm_projectContext db, User sup)
        {
            var regionIds = await HeadedRegionIdsAsync(db, sup);
            if (regionIds.Count == 0) return new();
            return await db.Zones.Where(z => z.RegionId.HasValue && regionIds.Contains(z.RegionId.Value))
                .Select(z => z.Id).Distinct().ToListAsync();
        }

        /// <summary>All zone ids that count as headed: direct SupervisorZones UNION zones under headed regions.</summary>
        public static async Task<List<int>> EffectiveHeadedZoneIdsAsync(Security_firm_projectContext db, User sup)
        {
            var direct = await HeadedZoneIdsAsync(db, sup);
            var viaRegion = await ZoneIdsUnderHeadedRegionsAsync(db, sup);
            var ids = direct.Concat(viaRegion).Distinct().ToList();
            if (ids.Count == 0) return ids;
            // NAN-41: a zone supervisor also covers the clusters (child zones) inside the zones they head.
            var clusterIds = await db.Zones.Where(z => z.ParentZoneId.HasValue && ids.Contains(z.ParentZoneId.Value)).Select(z => z.Id).ToListAsync();
            return ids.Concat(clusterIds).Distinct().ToList();
        }

        /// <summary>Properties the supervisor heads, in their organization, ordered by name.</summary>
        public static async Task<List<Property>> PropertiesAsync(Security_firm_projectContext db, User? sup)
        {
            if (sup?.OrganizationId == null) return new();
            var legacy = (sup.AssignedProperty ?? "").Trim().ToLower();
            // NAN-47: links in PropertySupervisors only (ticked properties); Properties.SupervisorUserId and the legacy name are fallbacks.
            var linked = await PropertySupervisorLinks.PropertyIdsAsync(db, sup.Id);
            return await db.Properties.Where(s => s.OrganizationId == sup.OrganizationId &&
                    (s.SupervisorUserId == sup.Id
                     || linked.Contains(s.Id)
                     || (sup.AssignedPropertyId == null && legacy != "" && s.Name != null && s.Name.ToLower() == legacy)))
                .OrderBy(s => s.Name).ToListAsync();
        }

        /// <summary>
        /// True when this supervisor covers the property, by the same rules as <see cref="PropertiesAsync"/>: it is a property
        /// they are linked to (PropertySupervisors, or the old SupervisorUserId field as a fallback). NAN-47: holding the property's zone
        /// or region is not enough; Ops must have ticked the property.
        /// Ignores tenant filters (used on the public property sign-in page, where nobody is signed in yet) and requires the
        /// same organisation.
        /// </summary>
        public static async Task<bool> CoversPropertyAsync(Security_firm_projectContext db, User sup, Property property)
        {
            if (!string.Equals(sup.Role, "Supervisor", StringComparison.OrdinalIgnoreCase)) return false;
            if (sup.OrganizationId == null || sup.OrganizationId != property.OrganizationId) return false;
            if (property.SupervisorUserId == sup.Id) return true;
            // Main or covering link in PropertySupervisors (this is what lets a covering supervisor sign in to the property).
            if (await db.PropertySupervisors.IgnoreQueryFilters().AnyAsync(x => x.PropertyId == property.Id && x.SupervisorUserId == sup.Id)) return true;
            if (sup.AssignedPropertyId == null && !string.IsNullOrWhiteSpace(sup.AssignedProperty)
                && string.Equals(sup.AssignedProperty.Trim(), property.Name?.Trim(), StringComparison.OrdinalIgnoreCase)) return true;
            return false;   // NAN-47: no whole-zone or whole-region grant any more
        }

        /// <summary>NAN-47: zones of the properties the supervisor covers (ticked-only; holding a zone alone shows nothing).</summary>
        public static async Task<List<int>> ZoneIdsAsync(Security_firm_projectContext db, User? sup)
        {
            if (sup == null) return new();
            return (await PropertiesAsync(db, sup)).Where(s => s.ZoneId.HasValue).Select(s => s.ZoneId!.Value).Distinct().ToList();
        }

        /// <summary>Null = unrestricted (admin/staff); otherwise the visible property ids (empty = sees nothing).</summary>
        public static async Task<List<int>?> VisiblePropertyIdsAsync(Security_firm_projectContext db, ClaimsPrincipal u)
        {
            if (!IsScoped(u)) return null;
            // NAN-26: narrowed to the property chosen in the supervisor's "Viewing" switcher (validated against this list).
            var name = NameOf(u);
            return SupervisorView.Apply(await PropertiesAsync(db, await FindAsync(db, name)), name).Select(s => s.Id).ToList();
        }

        /// <summary>Null = unrestricted (admin/staff); otherwise the visible zone ids (empty = sees nothing).</summary>
        public static async Task<List<int>?> VisibleZoneIdsAsync(Security_firm_projectContext db, ClaimsPrincipal u)
        {
            if (!IsScoped(u)) return null;
            // NAN-27: with one property chosen in the "Viewing" switcher, only that property's zone.
            var name = NameOf(u);
            var sup = await FindAsync(db, name);
            var all = await PropertiesAsync(db, sup);
            var chosen = SupervisorView.Apply(all, name);
            if (chosen.Count == 1 && all.Count > 1) return chosen.Where(p => p.ZoneId.HasValue).Select(p => p.ZoneId!.Value).ToList();
            return await ZoneIdsAsync(db, sup);
        }

        /// <summary>Null = unrestricted; otherwise visible region ids (NAN-47: regions of the visible zones only).</summary>
        public static async Task<List<int>?> VisibleRegionIdsAsync(Security_firm_projectContext db, ClaimsPrincipal u)
        {
            if (!IsScoped(u)) return null;
            var name = NameOf(u);
            var sup = await FindAsync(db, name);
            if (sup == null) return new();
            // NAN-27: with one property chosen, only the region of that property's zone.
            var all = await PropertiesAsync(db, sup);
            var chosen = SupervisorView.Apply(all, name);
            if (chosen.Count == 1 && all.Count > 1)
            {
                var zid = chosen[0].ZoneId;
                return zid == null ? new() : await db.Zones.Where(z => z.Id == zid && z.RegionId.HasValue).Select(z => z.RegionId!.Value).ToListAsync();
            }
            var zoneIds = await ZoneIdsAsync(db, sup);
            return await db.Zones.Where(z => zoneIds.Contains(z.Id) && z.RegionId.HasValue)
                .Select(z => z.RegionId!.Value).Distinct().ToListAsync();
        }

        /// <summary>Restrict a property query to the caller's scope (no-op for admins).</summary>
        public static async Task<IQueryable<Property>> ApplyAsync(Security_firm_projectContext db, ClaimsPrincipal u, IQueryable<Property> q)
        {
            var ids = await VisiblePropertyIdsAsync(db, u);
            return ids == null ? q : q.Where(s => ids.Contains(s.Id));
        }

        /// <summary>True if the caller may see/act on this property.</summary>
        public static async Task<bool> CanSeePropertyAsync(Security_firm_projectContext db, ClaimsPrincipal u, int? propertyId)
        {
            // NAN-42: a property of another company is never visible, whatever the supervisor/admin scope says.
            if (propertyId.HasValue && !await OrgScope.PropertyInOrgAsync(db, propertyId)) return false;
            var ids = await VisiblePropertyIdsAsync(db, u);
            return ids == null || (propertyId.HasValue && ids.Contains(propertyId.Value));
        }
    }
}
