using System.Security.Claims;

namespace Security_firm_project.Services
{
    /// <summary>Helpers for the staff/admin shell shared by Admin and Office accounts.</summary>
    public static class StaffAccess
    {
        public static bool IsAdminShell(ClaimsPrincipal? user) =>
            user != null && (user.IsInRole("Admin") || user.IsInRole("Office"));
    }
}
