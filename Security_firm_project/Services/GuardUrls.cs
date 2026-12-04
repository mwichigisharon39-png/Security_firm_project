using System.Security.Claims;
using Microsoft.AspNetCore.Http;

namespace Security_firm_project.Services
{
    /// <summary>
    /// Addresses for a signed-in guard. The sign-in pages already live under the company
    /// (/nanosec/{company}/guard) or the property (/nanosec/{company}/{property}). These helpers
    /// keep the same prefix on the guard dashboard and every page the guard opens afterwards.
    /// A guard who signed in on a property page keeps that property in the address; everyone
    /// else stays under the company only.
    /// </summary>
    public static class GuardUrls
    {
        public const string DashboardPath = "/Guard/Dashboard";

        /// <summary>First path segment of every page a signed-in guard uses (and static files when those pages are prefixed).</summary>
        public static readonly string[] AppPrefixes =
        {
            "Guard", "AttendancePages", "DigitalOBPages", "Patrol", "Handovers",
            "Shifts", "Messages", "Account"
        };

        public static readonly string[] StaticPrefixes =
        {
            "css", "js", "lib", "uploads", "images", "img", "fonts", "favicon.ico", "sw.js"
        };

        /// <summary>Company-only or company+property prefix, with no trailing slash. Empty when the company slug is missing.</summary>
        public static string Prefix(string? company, string? property = null)
        {
            var c = Key(company);
            if (c.Length == 0) return "";
            var p = Key(property);
            return p.Length == 0 ? "/nanosec/" + c : "/nanosec/" + c + "/" + p;
        }

        /// <summary>Prefix taken from the signed-in guard's claims (company, and property when they signed in on a property page).</summary>
        public static string Prefix(ClaimsPrincipal? user) =>
            Prefix(Company(user), Property(user));

        /// <summary>Full address for a guard app path such as /Guard/Dashboard or /AttendancePages/CheckIn.</summary>
        public static string Path(string? company, string appPath, string? property = null)
        {
            var path = NormalizeApp(appPath);
            var prefix = Prefix(company, property);
            return prefix.Length == 0 ? path : prefix + path;
        }

        public static string Path(ClaimsPrincipal? user, string appPath) =>
            Path(Company(user), appPath, Property(user));

        public static string Dashboard(string? company, string? property = null) =>
            Path(company, DashboardPath, property);

        public static string Dashboard(ClaimsPrincipal? user) =>
            Path(user, DashboardPath);

        public static string? Company(ClaimsPrincipal? user) =>
            user?.FindFirst(PropertyPortal.CompanySlugClaim)?.Value;

        /// <summary>Property they signed in on, if any. Empty when they signed in at the company guard page or the generic finder.</summary>
        public static string? Property(ClaimsPrincipal? user) =>
            user?.FindFirst(PropertyPortal.LoginViaSlugClaim)?.Value;

        public static bool IsAppPrefix(string? segment) =>
            Matches(AppPrefixes, segment);

        public static bool IsStaticPrefix(string? segment) =>
            Matches(StaticPrefixes, segment);

        public static bool IsGuardAppPath(PathString path)
        {
            var segs = Segments(path);
            return segs.Length > 0 && IsAppPrefix(segs[0]);
        }

        public static string[] Segments(PathString path)
        {
            var v = path.Value ?? "";
            return v.Split('/', StringSplitOptions.RemoveEmptyEntries);
        }

        internal static string Key(string? s) => (s ?? "").Trim().Trim('/').ToLowerInvariant();

        internal static string NormalizeApp(string? appPath)
        {
            var p = (appPath ?? "").Trim();
            if (p.Length == 0) return "/";
            if (p[0] != '/') p = "/" + p;
            return p;
        }

        private static bool Matches(string[] set, string? segment) =>
            !string.IsNullOrEmpty(segment) && set.Any(s => string.Equals(s, segment, StringComparison.OrdinalIgnoreCase));
    }
}
