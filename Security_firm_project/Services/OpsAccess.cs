using System.Security.Claims;

namespace Security_firm_project.Services
{
    /// <summary>Helpers for the unbranded Security Operations portal.</summary>
    public static class OpsAccess
    {
        public const string OpsAdmin = "OpsAdmin";
        public const string PropertyAdmin = "PropertyAdmin";

        /// <summary>Existing admin accounts that can be linked to a property. Operations Admin stays company-wide.</summary>
        public static readonly string[] PropertyAssignableRoles = { "Admin", "Office", "PropertyAdmin" };

        public static bool CanAssignProperty(string? role) =>
            role != null && PropertyAssignableRoles.Contains(role, StringComparer.OrdinalIgnoreCase);

        public static bool IsOpsAdmin(ClaimsPrincipal? user) =>
            user != null && user.IsInRole(OpsAdmin);

        public static bool IsPropertyAdminOnly(ClaimsPrincipal? user) =>
            user != null && user.IsInRole(PropertyAdmin) && !user.IsInRole(OpsAdmin);

        /// <summary>Admin-equivalent operational access for services called by ops pages.</summary>
        public static bool IsOrgOperator(ClaimsPrincipal? user) =>
            user != null && (user.IsInRole("Admin") || user.IsInRole("SuperAdmin") || user.IsInRole(OpsAdmin));

        public static int OrgId(ClaimsPrincipal? user)
        {
            var raw = user?.FindFirst("OrganizationId")?.Value;
            return int.TryParse(raw, out var id) ? id : -1;
        }

        public static string OrgName(ClaimsPrincipal? user) =>
            user?.FindFirst("OrganizationName")?.Value ?? "Organisation";

        public static string Actor(ClaimsPrincipal? user) =>
            user?.Identity?.Name ?? "Operations";
    }
}
