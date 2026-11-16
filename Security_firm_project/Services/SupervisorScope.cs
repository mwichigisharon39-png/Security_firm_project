using System.Security.Claims;
using Microsoft.EntityFrameworkCore;
using Security_firm_project.Data;
using Security_firm_project.Models;

namespace Security_firm_project.Services
{
    /// <summary>
    /// Central supervisor scoping: a supervisor only sees the sites and zones they head.
    /// Visible sites = sites with Site.SupervisorUserId == supervisor (plus the legacy User.AssignedSite name match)
    ///                 + every site in a zone they head (SupervisorZones)
    ///                 + every site in zones under a region they head (SupervisorRegions).
    /// Visible zones = zones they head + zones of the sites they supervise directly + zones under headed regions.
    /// Admins / SuperAdmins (and non-supervisors) are not restricted (null = no restriction).
    /// Same "site supervisor and zone supervisors" link used by LateCheckIn / GuardNotifications.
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
            return direct.Concat(viaRegion).Distinct().ToList();
        }

        /// <summary>Sites the supervisor heads, in their organization, ordered by name.</summary>
        public static async Task<List<Site>> SitesAsync(Security_firm_projectContext db, User? sup)
        {
            if (sup?.OrganizationId == null) return new();
            var zoneIds = await EffectiveHeadedZoneIdsAsync(db, sup);
            var legacy = (sup.AssignedSite ?? "").Trim().ToLower();
            return await db.Site.Where(s => s.OrganizationId == sup.OrganizationId &&
                    (s.SupervisorUserId == sup.Id
                     || (s.ZoneId.HasValue && zoneIds.Contains(s.ZoneId.Value))
                     || (legacy != "" && s.Name != null && s.Name.ToLower() == legacy)))
                .OrderBy(s => s.Name).ToListAsync();
        }

        /// <summary>Zones the supervisor heads (direct + via region) plus zones of the sites they supervise directly.</summary>
        public static async Task<List<int>> ZoneIdsAsync(Security_firm_projectContext db, User? sup)
        {
            if (sup == null) return new();
            var ids = await EffectiveHeadedZoneIdsAsync(db, sup);
            var siteZones = (await SitesAsync(db, sup)).Where(s => s.ZoneId.HasValue).Select(s => s.ZoneId!.Value);
            return ids.Concat(siteZones).Distinct().ToList();
        }

        /// <summary>Null = unrestricted (admin/staff); otherwise the visible site ids (empty = sees nothing).</summary>
        public static async Task<List<int>?> VisibleSiteIdsAsync(Security_firm_projectContext db, ClaimsPrincipal u)
        {
            if (!IsScoped(u)) return null;
            return (await SitesAsync(db, await FindAsync(db, NameOf(u)))).Select(s => s.Id).ToList();
        }

        /// <summary>Null = unrestricted (admin/staff); otherwise the visible zone ids (empty = sees nothing).</summary>
        public static async Task<List<int>?> VisibleZoneIdsAsync(Security_firm_projectContext db, ClaimsPrincipal u)
        {
            if (!IsScoped(u)) return null;
            return await ZoneIdsAsync(db, await FindAsync(db, NameOf(u)));
        }

        /// <summary>Null = unrestricted; otherwise visible region ids (headed regions + regions of visible zones).</summary>
        public static async Task<List<int>?> VisibleRegionIdsAsync(Security_firm_projectContext db, ClaimsPrincipal u)
        {
            if (!IsScoped(u)) return null;
            var sup = await FindAsync(db, NameOf(u));
            if (sup == null) return new();
            var headed = await HeadedRegionIdsAsync(db, sup);
            var zoneIds = await ZoneIdsAsync(db, sup);
            var fromZones = await db.Zones.Where(z => zoneIds.Contains(z.Id) && z.RegionId.HasValue)
                .Select(z => z.RegionId!.Value).Distinct().ToListAsync();
            return headed.Concat(fromZones).Distinct().ToList();
        }

        /// <summary>Restrict a site query to the caller's scope (no-op for admins).</summary>
        public static async Task<IQueryable<Site>> ApplyAsync(Security_firm_projectContext db, ClaimsPrincipal u, IQueryable<Site> q)
        {
            var ids = await VisibleSiteIdsAsync(db, u);
            return ids == null ? q : q.Where(s => ids.Contains(s.Id));
        }

        /// <summary>True if the caller may see/act on this site.</summary>
        public static async Task<bool> CanSeeSiteAsync(Security_firm_projectContext db, ClaimsPrincipal u, int? siteId)
        {
            var ids = await VisibleSiteIdsAsync(db, u);
            return ids == null || (siteId.HasValue && ids.Contains(siteId.Value));
        }
    }
}
