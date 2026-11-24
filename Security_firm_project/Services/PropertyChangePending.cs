using System.Security.Claims;
using Security_firm_project.Data;

namespace Security_firm_project.Services
{
    /// <summary>Pending client property change requests for the signed-in admin's organization.</summary>
    public static class PropertyChangePending
    {
        public static int OrgId(ClaimsPrincipal user) =>
            int.TryParse(user.FindFirst("OrganizationId")?.Value, out var o) ? o : -1;

        public static int Count(Security_firm_projectContext db, ClaimsPrincipal user)
        {
            if (!user.IsInRole("Admin")) return 0;
            var org = OrgId(user);
            if (org <= 0) return 0;
            try { return db.PropertyChangeRequests.Count(r => r.OrganizationId == org && r.Status == "Pending"); }
            catch { return 0; } // e.g. table not migrated yet
        }
    }
}