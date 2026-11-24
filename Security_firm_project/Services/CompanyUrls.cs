namespace Security_firm_project.Services
{
    /// <summary>
    /// Three levels under the platform:
    ///   /nanosec                     super admin sign-in
    ///   /nanosec/{company}           the company's Operations Admin sign-in (Demo Security Ltd: /nanosec/demo-security)
    ///   /nanosec/{company}/{property} the property sign-in and portal (see PropertyPortal.Url)
    /// /nanosec/{company}/guard is the company's guard sign-in; /nanosec/guard finds a guard's company.
    /// </summary>
    public static class CompanyUrls
    {
        /// <summary>Super admin sign-in.</summary>
        public const string SuperAdminLogin = "/nanosec";

        /// <summary>The company page: the Operations Admin sign-in.</summary>
        public static string Portal(string? slug) => "/nanosec/" + Key(slug);

        public static string Login(string? slug) => Portal(slug);

        public static string GuardLogin(string? slug) => "/nanosec/" + Key(slug) + "/guard";


        /// <summary>Guard finder. No company in the address. Literal path, not a company slug.</summary>
        public const string GuardFinder = "/nanosec/guard";

        private static string Key(string? slug) => (slug ?? string.Empty).Trim().Trim('/').ToLowerInvariant();
    }
}