using Microsoft.EntityFrameworkCore;
using Security_firm_project.Data;
using Security_firm_project.Models;

namespace Security_firm_project.Services
{
    /// <summary>Resolves a client's DB user, their own site(s) and assigned site (same rules as the client dashboard).</summary>
    public static class ClientScope
    {
        public sealed record Result(User? Client, List<Site> Sites, Site? Assigned, List<Site> OrgSites);

        public static async Task<Result> ResolveAsync(Security_firm_projectContext db, string? name)
        {
            var cId = (name ?? "").Trim().ToLower();
            var cEmail = cId.Contains('@') ? cId : cId + "@security.com";
            var client = cId.Length == 0 ? null : await db.Users.FirstOrDefaultAsync(u => u.Role == "Client" && (
                (u.Username != null && u.Username.ToLower() == cId) ||
                (u.Email != null && u.Email.ToLower() == cId) ||
                (u.Email != null && u.Email.ToLower() == cEmail)));
            if (client == null) return new(null, new(), null, new());

            var all = await db.Site.ToListAsync();
            var org = all.Where(s => client.OrganizationId == null || s.OrganizationId == client.OrganizationId).OrderBy(s => s.Name).ToList();
            var assigned = string.IsNullOrWhiteSpace(client.AssignedSite) ? null
                : org.FirstOrDefault(s => string.Equals(s.Name, client.AssignedSite.Trim(), StringComparison.OrdinalIgnoreCase));
            var mine = org.Where(s => s.ClientUserId == client.Id || (assigned != null && s.Id == assigned.Id)).ToList();
            return new(client, mine, assigned, org);
        }
    }
}