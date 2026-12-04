using Microsoft.AspNetCore.Http;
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
        /// <summary>
        /// NAN12: the company this browser last opened at /nanosec/{company}/... (set in Program.cs). With more than one company
        /// registered, signed-out fallbacks (expired session, old sign-in links, /Account/Login) used to land on /nanosec, the
        /// super admin page, so the company address disappeared. They now go back to this company's page when it is still active.
        /// </summary>
        public const string CompanyCookie = "nanosec_company";

        private static IHttpContextAccessor? _accessor;
        public static void Init(IHttpContextAccessor accessor) => _accessor = accessor;

        /// <summary>Remembers the company slug from a /nanosec/{company}/... request (format check only; DefaultAsync checks the database).</summary>
        public static void RememberCompany(HttpContext ctx)
        {
            var segs = (ctx.Request.Path.Value ?? "").Split('/', StringSplitOptions.RemoveEmptyEntries);
            if (segs.Length < 2 || !string.Equals(segs[0], "nanosec", StringComparison.OrdinalIgnoreCase)) return;
            var slug = segs[1].ToLowerInvariant();
            if (slug is "guard" or "choose" || slug.Length > 64 || !System.Text.RegularExpressions.Regex.IsMatch(slug, "^[a-z0-9][a-z0-9-]*$")) return;
            if (ctx.Request.Cookies[CompanyCookie] == slug) return;
            ctx.Response.Cookies.Append(CompanyCookie, slug, new CookieOptions
            {
                HttpOnly = true, Secure = ctx.Request.IsHttps, SameSite = SameSiteMode.Lax, Path = "/", Expires = DateTimeOffset.UtcNow.AddDays(60)
            });
        }

        /// <summary>Nobody known: the company page when exactly one active company exists, else the company this browser last used, else /nanosec.</summary>
        public static async Task<string> DefaultAsync(Security_firm_projectContext db)
        {
            var slugs = await db.Organizations.AsNoTracking()
                .Where(o => o.AccountStatus == OrganizationAccountStatus.Active && o.Slug != null && o.Slug != "")
                .Select(o => o.Slug)
                .Take(2)
                .ToListAsync();
            if (slugs.Count == 1) return CompanyUrls.Portal(slugs[0]);
            var remembered = _accessor?.HttpContext?.Request.Cookies[CompanyCookie];
            if (!string.IsNullOrEmpty(remembered))
            {
                var known = await db.Organizations.IgnoreQueryFilters().AsNoTracking()
                    .AnyAsync(o => o.Slug == remembered && o.AccountStatus == OrganizationAccountStatus.Active);
                if (known) return CompanyUrls.Portal(remembered);
            }
            return CompanyUrls.SuperAdminLogin;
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
