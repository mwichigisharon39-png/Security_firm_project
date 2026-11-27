namespace Security_firm_project.Services
{
    /// <summary>
    /// NAN-38: only /staff/login and /ops/login are still sign-in pages here (Admin, Office and legacy Ops accounts have no branded page).
    /// /portal, /client/login, /guard/login and /supervisor/login are redirects to the branded /nanosec/... pages (see BrandedEntry);
    /// the Guard, Supervisor and Client records below are kept only so existing links and role checks keep resolving.
    /// </summary>
    public static class LoginPortals
    {
        public sealed record Portal(string Key, string Path, string Short, string Title, string Subtitle, string Card,
            string Accent, string Icon, bool Light, string Bg, string CardBg, string Fg, string Muted, string LinkColor);

        public static readonly Portal Guard = new("guard", "/guard/login", "Guard", "Guard Portal", "Sign in to start your shift",
            "On-duty guards: check-in, OB, incidents", "#ff7a00", "shield-fill-check", false, "#0b1630", "#12204a", "#fff", "#9fb0d0", "#ff7a00");
        public static readonly Portal Supervisor = new("supervisor", "/supervisor/login", "Supervisor", "Supervisor Portal", "Oversee properties, guards and incidents",
            "Property oversight and guard management", "#14b8a6", "binoculars-fill", false, "#0c1f1d", "#12302c", "#fff", "#9cc9c2", "#14b8a6");
        public static readonly Portal Client = new("client", "/client/login", "Client", "Client Portal", "View your property's service and raise requests",
            "Your property's service and requests", "#0d6efd", "building", true, "#f4f7fc", "#fff", "#1a2b49", "#5a6b85", "#0d6efd");
        public static readonly Portal Staff = new("staff", "/staff/login", "Staff/Admin", "Staff & Admin Login", "Operations, HR and administration",
            "Operations, HR and administration", "#8b5cf6", "gear-wide-connected", false, "#1b1b1f", "#26262c", "#eee", "#a1a1aa", "#b197fc");
        public static readonly Portal Ops = new("ops", "/ops/login", "Security Operations", "Security Operations", "Sign in. We'll open the right workspace for your account.",
            "Security operations", "#6b9ac4", "grid-1x2-fill", false, "#0e141c", "#182230", "#eef2f6", "#93a4b8", "#8eb4d4");

        /// <summary>Portals shown on /portal and in "other portals" links. Does not include Ops.</summary>
        public static readonly Portal[] All = { Guard, Supervisor, Client, Staff };

        private static readonly Portal[] Registered = { Guard, Supervisor, Client, Staff, Ops };

        public const string ChooserPath = "/portal";   // NAN-38: no page behind it any more; /portal redirects to the branded entry

        public static Portal? ByKey(string? key) => Registered.FirstOrDefault(p => string.Equals(p.Key, key, StringComparison.OrdinalIgnoreCase));

        public static bool IsOpsRole(string? role) =>
            string.Equals(role, "OpsAdmin", StringComparison.OrdinalIgnoreCase)
            || string.Equals(role, "PropertyAdmin", StringComparison.OrdinalIgnoreCase);

        /// <summary>
        /// The portal an account with this role must use.
        /// Admin, SuperAdmin, Office and any other unrecognized office role use Staff.
        /// OpsAdmin and PropertyAdmin use Ops and are not accepted on Staff.
        /// </summary>
        public static Portal ForRole(string? role) => role switch
        {
            _ when string.Equals(role, "Guard", StringComparison.OrdinalIgnoreCase) => Guard,
            _ when string.Equals(role, "Supervisor", StringComparison.OrdinalIgnoreCase) => Supervisor,
            _ when string.Equals(role, "Client", StringComparison.OrdinalIgnoreCase) => Client,
            _ when IsOpsRole(role) => Ops,
            _ => Staff
        };

        /// <summary>Where cookie auth sends a signed-out visitor, by the area they tried to open.</summary>
        public static string LoginPathFor(string? requestPath)
        {
            var p = requestPath ?? "";
            bool Under(string prefix) => p.Equals(prefix, StringComparison.OrdinalIgnoreCase) || p.StartsWith(prefix + "/", StringComparison.OrdinalIgnoreCase);
            if (Under("/Guard")) return Guard.Path;
            // Patrol screens used by guards (incl. the printed checkpoint QR link) go to the guard login.
            if (Under("/Patrol/Run") || Under("/Patrol/Scan")) return Guard.Path;
            // Guard check-in & verification also goes to the guard login, not the /portal chooser.
            if (Under("/AttendancePages")) return Guard.Path;
            if (Under("/Supervisor") || Under("/SupervisorVisitPages")) return Supervisor.Path;
            if (Under("/Client")) return Client.Path;
            if (Under("/Ops")) return Ops.Path;
            if (Under("/SuperAdmin")) return CompanyUrls.SuperAdminLogin;   // /nanosec; /staff/login still signs a super admin in too
            if (Under("/Admin")) return Staff.Path;
            return ChooserPath;
        }
    }
}
