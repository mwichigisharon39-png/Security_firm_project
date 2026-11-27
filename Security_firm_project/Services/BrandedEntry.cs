using Microsoft.EntityFrameworkCore;
using Security_firm_project.Data;
using Security_firm_project.Models;

namespace Security_firm_project.Services
{
    /// <summary>
    /// NAN-38: the one place that decides where an old sign-in address (/portal, /client/login, /guard/login, /supervisor/login)
    /// or a signed-in client on an old /Client/* page is sent: the branded /nanosec/{company}/{property} page, the company page
    /// when the property is unknown, or /nanosec when there is no single company. The old portal chooser page no longer exists.
    /// </summary>
    public static class BrandedEntry
    {
        /// <summary>Nobody known: the company page when exactly one active company exists, else /nanosec.</summary>
        public static async Task<string> DefaultAsync(Security_firm_projectContext db)
        {
            var slugs = await db.Organizations.AsNoTracking()
                .Where(o => o.AccountStatus == OrganizationAccountStatus.Active && o.Slug != null && o.Slug != "")
                .Select(o => o.Slug)
                .Take(2)
                .ToListAsync();
            return slugs.Count == 1 ? CompanyUrls.Portal(slugs[0]) : CompanyUrls.SuperAdminLogin;
        }

        /// <summary>Old /guard/login goes to the company's guard sign-in (one company) or the guard finder; every other old page to <see cref="DefaultAsync"/>.</summary>
        public static async Task<string> LegacyLoginAsync(Security_firm_projectContext db, string? portalKey)
        {
            var def = await DefaultAsync(db);
            if (string.Equals(portalKey, "guard", StringComparison.OrdinalIgnoreCase))
            {
                const string prefix = "/nanosec/";
                if (def.StartsWith(prefix, StringComparison.Ordinal) && def.Length > prefix.Length)
                    return CompanyUrls.GuardLogin(def.Substring(prefix.Length));
                return CompanyUrls.GuardFinder;
            }
            return def;
        }

        public static async Task<string> ForUserIdAsync(Security_firm_projectContext db, int userId)
        {
            var u = userId > 0 ? await db.Users.IgnoreQueryFilters().AsNoTracking().FirstOrDefaultAsync(x => x.Id == userId) : null;
            return u == null ? await DefaultAsync(db) : await ForUserAsync(db, u);
        }

        /// <summary>
        /// A client's branded property page: their assigned property first, else the first open property linked to them
        /// (Properties.ClientUserId). A client without an open property gets their company page; others get the company page too.
        /// </summary>
        public static async Task<string> ForUserAsync(Security_firm_projectContext db, User u)
        {
            var org = u.OrganizationId is int oid
                ? await db.Organizations.IgnoreQueryFilters().AsNoTracking().FirstOrDefaultAsync(o => o.Id == oid)
                : null;
            if (org == null || string.IsNullOrEmpty(org.Slug)) return await DefaultAsync(db);
            if (string.Equals(u.Role, "Client", StringComparison.OrdinalIgnoreCase))
            {
                var props = await db.Properties.IgnoreQueryFilters().AsNoTracking()
                    .Where(p => p.OrganizationId == org.Id && p.IsActive && p.IsLoginEnabled && p.Slug != null && p.Slug != ""
                        && (p.ClientUserId == u.Id || p.Id == u.AssignedPropertyId))
                    .OrderBy(p => p.Id == u.AssignedPropertyId ? 0 : 1).ThenBy(p => p.Name)
                    .Take(1).ToListAsync();
                if (props.Count > 0) return PropertyPortal.Url(org.Slug, props[0].Slug);
            }
            return CompanyUrls.Portal(org.Slug);
        }
    }
}
