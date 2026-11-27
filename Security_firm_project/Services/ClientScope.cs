using Microsoft.EntityFrameworkCore;
using Security_firm_project.Data;
using Security_firm_project.Models;

namespace Security_firm_project.Services
{
    /// <summary>Resolves a client's DB user, their own properties and assigned property (same rules as the client dashboard).</summary>
    public static class ClientScope
    {
        public sealed record Result(User? Client, List<Property> Properties, Property? Assigned, List<Property> OrgProperties);

        /// <param name="applyView">NAN-26: narrow <see cref="Result.Properties"/> to the property chosen in the client's "Viewing" switcher
        /// (main-login clients with several properties only; validated against their own properties). False = every own property.</param>
        public static async Task<Result> ResolveAsync(Security_firm_projectContext db, string? name, bool applyView = true)
        {
            var cId = (name ?? "").Trim().ToLower();
            var cEmail = cId.Contains('@') ? cId : cId + "@security.com";
            var client = cId.Length == 0 ? null : await db.Users.FirstOrDefaultAsync(u => u.Role == "Client" && (
                (u.Username != null && u.Username.ToLower() == cId) ||
                (u.Email != null && u.Email.ToLower() == cId) ||
                (u.Email != null && u.Email.ToLower() == cEmail)));
            if (client == null) return new(null, new(), null, new());

            var all = await db.Properties.ToListAsync();
            var org = all.Where(s => client.OrganizationId == null || s.OrganizationId == client.OrganizationId).OrderBy(s => s.Name).ToList();
            var assigned = client.AssignedPropertyId != null ? org.FirstOrDefault(s => s.Id == client.AssignedPropertyId)
                : string.IsNullOrWhiteSpace(client.AssignedProperty) ? null
                : org.FirstOrDefault(s => string.Equals(s.Name, client.AssignedProperty.Trim(), StringComparison.OrdinalIgnoreCase));
            var mine = org.Where(s => s.ClientUserId == client.Id || (assigned != null && s.Id == assigned.Id)).ToList();
            if (applyView) mine = ClientView.Apply(mine, name);
            // NAN-38: no AssignedPropertyId and no matching name: "Current property" is the property linked to this client (Properties.ClientUserId). Read only, nothing is written.
            assigned ??= mine.FirstOrDefault(s => s.ClientUserId == client.Id) ?? org.FirstOrDefault(s => s.ClientUserId == client.Id);
            return new(client, mine, assigned, org);
        }
    }
}