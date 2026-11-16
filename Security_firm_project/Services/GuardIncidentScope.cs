using System.Security.Claims;
using Microsoft.EntityFrameworkCore;
using Security_firm_project.Data;
using Security_firm_project.Models;

namespace Security_firm_project.Services
{
    /// <summary>
    /// Guard-only visibility of OB entries: a guard (not also Admin/Supervisor) may only see entries
    /// they reported (DigitalOB.GuardId) or that are assigned to them (DigitalOB.AssignedGuardId).
    /// </summary>
    public static class GuardIncidentScope
    {
        public static bool IsGuardOnly(ClaimsPrincipal user) =>
            user.IsInRole("Guard") && !user.IsInRole("Admin") && !user.IsInRole("Supervisor") && !user.IsInRole("SuperAdmin");

        /// <summary>All lower-case ids this guard may appear under: login name, email, username, canonical id, legacy alias.</summary>
        public static async Task<List<string>> KeysAsync(Security_firm_projectContext db, ClaimsPrincipal user)
        {
            var raw = (user.FindFirstValue(ClaimTypes.Name) ?? user.Identity?.Name ?? "").Trim();
            var keys = new List<string>();
            if (raw.Length == 0) return keys;
            keys.Add(raw.ToLower());
            var g = await GuardIdentity.FindGuardAsync(db, raw);
            if (g != null)
            {
                keys.Add(GuardIdentity.CanonicalId(g).ToLower());
                if (!string.IsNullOrWhiteSpace(g.Email)) keys.Add(g.Email.Trim().ToLower());
                if (!string.IsNullOrWhiteSpace(g.Username)) { keys.Add(g.Username.Trim().ToLower()); keys.Add(g.Username.Trim().ToLower() + "@security.com"); }
            }
            return keys.Distinct().ToList();
        }

        public static IQueryable<DigitalOB> Visible(IQueryable<DigitalOB> q, List<string> keys) =>
            // Resolved entries are only visible to the guard who reported them; entries assigned to the guard
            // by someone else stay visible only while they are still open.
            q.Where(d => keys.Contains(d.GuardId.ToLower()) || (d.AssignedGuardId != null && keys.Contains(d.AssignedGuardId.ToLower()) && d.Status != "Resolved"));

        /// <summary>Applies the guard filter only when the user is guard-only; otherwise returns q unchanged.</summary>
        public static bool IsClientOnly(ClaimsPrincipal user) =>
            user.IsInRole("Client") && !user.IsInRole("Admin") && !user.IsInRole("Supervisor") && !user.IsInRole("Guard") && !user.IsInRole("SuperAdmin");

        /// <summary>Clients get no OB entries; guard-only users get their own; everyone else is unchanged.</summary>
        public static async Task<IQueryable<DigitalOB>> ApplyAsync(Security_firm_projectContext db, ClaimsPrincipal user, IQueryable<DigitalOB> q) =>
            IsClientOnly(user) ? q.Where(d => false) :
            IsGuardOnly(user) ? Visible(q, await KeysAsync(db, user)) : q;
    }
}
