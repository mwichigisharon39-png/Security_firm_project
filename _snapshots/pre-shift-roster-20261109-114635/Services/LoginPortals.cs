namespace Security_firm_project.Services
{
    /// <summary>
    /// The four role login portals (/guard/login, /supervisor/login, /client/login, /staff/login) and the
    /// portal chooser (/portal). Each portal only signs in accounts whose role belongs to it.
    /// </summary>
    public static class LoginPortals
    {
        public sealed record Portal(string Key, string Path, string Short, string Title, string Subtitle, string Card,
            string Accent, string Icon, bool Light, string Bg, string CardBg, string Fg, string Muted, string LinkColor);

        public static readonly Portal Guard = new("guard", "/guard/login", "Guard", "Guard Portal", "Sign in to start your shift",
            "On-duty guards: check-in, OB, incidents", "#ff7a00", "shield-fill-check", false, "#0b1630", "#12204a", "#fff", "#9fb0d0", "#ff7a00");
        public static readonly Portal Supervisor = new("supervisor", "/supervisor/login", "Supervisor", "Supervisor Portal", "Oversee sites, guards and incidents",
            "Site oversight and guard management", "#14b8a6", "binoculars-fill", false, "#0c1f1d", "#12302c", "#fff", "#9cc9c2", "#14b8a6");
        public static readonly Portal Client = new("client", "/client/login", "Client", "Client Portal", "View your site's service and raise requests",
            "Your site's service and requests", "#0d6efd", "building", true, "#f4f7fc", "#fff", "#1a2b49", "#5a6b85", "#0d6efd");
        public static readonly Portal Staff = new("staff", "/staff/login", "Staff/Admin", "Staff & Admin Login", "Operations, HR and administration",
            "Operations, HR and administration", "#8b5cf6", "gear-wide-connected", false, "#1b1b1f", "#26262c", "#eee", "#a1a1aa", "#b197fc");

        public static readonly Portal[] All = { Guard, Supervisor, Client, Staff };

        public const string ChooserPath = "/portal";

        public static Portal? ByKey(string? key) => All.FirstOrDefault(p => string.Equals(p.Key, key, StringComparison.OrdinalIgnoreCase));

        /// <summary>The portal an account with this role must use. Admin, SuperAdmin and any other office role use Staff.</summary>
        public static Portal ForRole(string? role) => role switch
        {
            _ when string.Equals(role, "Guard", StringComparison.OrdinalIgnoreCase) => Guard,
            _ when string.Equals(role, "Supervisor", StringComparison.OrdinalIgnoreCase) => Supervisor,
            _ when string.Equals(role, "Client", StringComparison.OrdinalIgnoreCase) => Client,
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
            if (Under("/Supervisor") || Under("/SupervisorVisitPages")) return Supervisor.Path;
            if (Under("/Client")) return Client.Path;
            if (Under("/Admin") || Under("/SuperAdmin")) return Staff.Path;
            return ChooserPath;
        }
    }
}
