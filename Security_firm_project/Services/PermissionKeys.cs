namespace Security_firm_project.Services
{
    /// <summary>
    /// In-code catalogue of permission keys. Rows in RolePermissions always use these keys.
    /// </summary>
    public static class PermissionKeys
    {
        public const string UsersCreate = "users.create";
        public const string PropertiesManage = "properties.manage";
        public const string RosterAssign = "roster.assign";
        public const string PatrolConfigure = "patrol.configure";
        public const string ReportsView = "reports.view";
        public const string ObView = "ob.view";
        public const string ObCreate = "ob.create";
        public const string ClientsManage = "clients.manage";
        public const string SettingsManage = "settings.manage";

        public static readonly string[] All =
        {
            UsersCreate, PropertiesManage, RosterAssign, PatrolConfigure,
            ReportsView, ObView, ObCreate, ClientsManage, SettingsManage
        };

        public static readonly (string Key, string Label, string Group)[] Catalog =
        {
            (UsersCreate, "Create users", "People"),
            (PropertiesManage, "Manage properties, regions and zones", "Operations"),
            (RosterAssign, "Assign the shift roster", "Operations"),
            (PatrolConfigure, "Configure patrols", "Operations"),
            (ReportsView, "View reports and attendance", "Reports"),
            (ObView, "View digital OB and incidents", "Digital OB"),
            (ObCreate, "Record incidents", "Digital OB"),
            (ClientsManage, "Manage clients", "People"),
            (SettingsManage, "Manage settings and shifts", "Admin"),
        };

        /// <summary>Editable columns on the Roles &amp; permissions grid (Admin is locked on).</summary>
        public static readonly string[] GridRoles = { "Supervisor", "Guard", "Client", "Office" };

        public static readonly string[] SeedRoles = { "Admin", "Supervisor", "Guard", "Client", "Office" };

        /// <summary>
        /// Keys that a per-user override (UserPermissions) can change for each role, i.e. keys checked by
        /// [HasPermission] on pages that role can already reach through its [Authorize(Roles=...)] gate.
        /// Admin / SuperAdmin / OpsAdmin always have full access, so they get no overrides.
        /// </summary>
        public static IReadOnlyList<string> OverridableKeysFor(string? roleName) => (roleName ?? "") switch
        {
            "Supervisor" => new[] { UsersCreate, PropertiesManage, RosterAssign, PatrolConfigure, ObView, ObCreate },
            "Guard" => new[] { ObView, ObCreate },
            "Office" => All,
            _ => Array.Empty<string>()
        };

        /// <summary>Friendlier labels for the supervisor / guard wizard and the per-user access screen.</summary>
        public static string UserLabel(string? roleName, string key) => (roleName, key) switch
        {
            ("Supervisor", UsersCreate) => "Create guards on headed properties",
            ("Supervisor", PropertiesManage) => "Manage headed properties",
            ("Supervisor", RosterAssign) => "Assign shifts (roster)",
            ("Supervisor", PatrolConfigure) => "Manage patrol routes and rounds",
            ("Supervisor", ObView) => "View digital OB and incidents",
            ("Supervisor", ObCreate) => "Record incidents",
            ("Guard", ObView) => "View the digital OB",
            ("Guard", ObCreate) => "Record incidents in the OB",
            _ => Catalog.FirstOrDefault(c => c.Key == key).Label ?? key
        };

        public static string GroupOf(string key) => Catalog.FirstOrDefault(c => c.Key == key).Group ?? "Other";

        /// <summary>
        /// Defaults that preserve current behaviour: Admin has everything;
        /// Office is read-mostly (reports, OB view, roster assign); other roles start unchecked
        /// (their existing [Authorize(Roles=...)] gates still apply — the grid is only enforced for Office).
        /// </summary>
        public static bool DefaultAllowed(string roleName, string key)
        {
            if (string.Equals(roleName, "Admin", StringComparison.OrdinalIgnoreCase))
                return true;
            if (string.Equals(roleName, "Office", StringComparison.OrdinalIgnoreCase))
                return key == ReportsView || key == ObView || key == RosterAssign;
            return false;
        }
    }
}
