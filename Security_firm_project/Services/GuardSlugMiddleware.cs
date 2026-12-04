using System.Security.Claims;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Security_firm_project.Data;

namespace Security_firm_project.Services
{
    /// <summary>
    /// Keeps a signed-in guard under /nanosec/{company}/... (and /{property}/... when they signed in
    /// on a property page). Already-prefixed requests are rewritten with PathBase so Razor Pages,
    /// forms and ~/ links keep the prefix. Bare /Guard/... (and the other guard pages) redirect to
    /// the prefixed address so old bookmarks do not 404.
    /// </summary>
    public static class GuardSlugMiddleware
    {
        /// <summary>
        /// Run before static files. Turns /nanosec/{company}/Guard/Dashboard (and the same with a
        /// property, plus css/js under that prefix) into the original /Guard/Dashboard or /css/...
        /// path, with PathBase set so generated links stay prefixed.
        /// </summary>
        public static async Task RewritePrefixedAsync(HttpContext ctx, Func<Task> next)
        {
            if (TrySplitPrefixed(ctx.Request.Path, out var prefix, out var rest))
            {
                ctx.Request.PathBase = ctx.Request.PathBase.Add(new PathString(prefix));
                ctx.Request.Path = new PathString(rest);
            }
            await next();
        }

        /// <summary>
        /// Run after authentication. A guard who opens the old unprefixed /Guard/Dashboard (or
        /// check-in, OB, handover, and so on) is sent to the same page under their company
        /// (and property, when that is how they signed in). Posts are left alone so a form body is not dropped.
        /// </summary>
        public static async Task RedirectBareAsync(HttpContext ctx, Func<Task> next)
        {
            if (HttpMethods.IsGet(ctx.Request.Method)
                && ctx.User?.Identity?.IsAuthenticated == true
                && ctx.User.IsInRole("Guard")
                && GuardUrls.IsGuardAppPath(ctx.Request.Path)
                && ctx.Request.PathBase.Value is not { Length: > 1 })
            {
                var company = GuardUrls.Company(ctx.User) ?? await CompanySlugFromIdAsync(ctx);
                if (!string.IsNullOrEmpty(company))
                {
                    var target = GuardUrls.Path(company, ctx.Request.Path.Value ?? "/", GuardUrls.Property(ctx.User));
                    if (!string.IsNullOrEmpty(ctx.Request.QueryString.Value))
                        target += ctx.Request.QueryString.Value;
                    ctx.Response.Redirect(target);
                    return;
                }
            }
            await next();
        }

        /// <summary>
        /// True when the path is a guard app (or static file) under /nanosec/{company} or
        /// /nanosec/{company}/{property}. Leaves the company guard sign-in (/nanosec/{company}/guard
        /// with no further segments) and every property-portal page alone.
        /// </summary>
        public static bool TrySplitPrefixed(PathString path, out string prefix, out string rest)
        {
            prefix = "";
            rest = "";
            var segs = GuardUrls.Segments(path);
            if (segs.Length < 3 || !string.Equals(segs[0], "nanosec", StringComparison.OrdinalIgnoreCase))
                return false;

            // /nanosec/{company}/guard  → the sign-in page, not the dashboard
            if (segs.Length == 3 && string.Equals(segs[2], "guard", StringComparison.OrdinalIgnoreCase))
                return false;

            if (GuardUrls.IsAppPrefix(segs[2]) || GuardUrls.IsStaticPrefix(segs[2]))
            {
                prefix = "/nanosec/" + GuardUrls.Key(segs[1]);
                rest = "/" + string.Join("/", segs.Skip(2));
                return true;
            }

            // /nanosec/{company}/{property}/Guard/Dashboard (and the same for css/js)
            if (segs.Length >= 4 && (GuardUrls.IsAppPrefix(segs[3]) || GuardUrls.IsStaticPrefix(segs[3])))
            {
                prefix = "/nanosec/" + GuardUrls.Key(segs[1]) + "/" + GuardUrls.Key(segs[2]);
                rest = "/" + string.Join("/", segs.Skip(3));
                return true;
            }

            return false;
        }

        private static async Task<string?> CompanySlugFromIdAsync(HttpContext ctx)
        {
            if (!int.TryParse(ctx.User.FindFirst("OrganizationId")?.Value, out var orgId) || orgId <= 0)
                return null;
            using var scope = ctx.RequestServices.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<Security_firm_projectContext>();
            return await db.Organizations.AsNoTracking()
                .Where(o => o.Id == orgId)
                .Select(o => o.Slug)
                .FirstOrDefaultAsync();
        }
    }
}
