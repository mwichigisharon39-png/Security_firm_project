using Microsoft.EntityFrameworkCore;
using Security_firm_project.Data;
using Security_firm_project.Models;

namespace Security_firm_project.Services
{
    /// <summary>
    /// Rules for supervisor -> guard incident assignment.
    /// Simple = Low/Medium priority, not escalated, not resolved. High/Critical stay with the admin.
    /// </summary>
    public static class IncidentAssignment
    {
        public static readonly string[] SimplePriorities = { "Low", "Medium" };

        public static bool IsSimple(DigitalOB e) =>
            SimplePriorities.Contains(e.Priority ?? "", StringComparer.OrdinalIgnoreCase) && e.EscalatedToAdminAt == null;

        public static bool IsAssignable(DigitalOB e) => IsSimple(e) && e.Status != "Resolved";

        public sealed record GuardOption(User User, string GuardId, bool OnShift);

        /// <summary>The supervisor's DB user and the sites they supervise (assigned site, else all org sites).</summary>
        public static async Task<(User? Supervisor, List<Site> Sites)> SupervisorScopeAsync(Security_firm_projectContext db, string? name)
        {
            var key = (name ?? "").Trim().ToLower();
            if (key.Length == 0) return (null, new());
            var local = key.Contains('@') ? key.Split('@')[0] : key;
            var sup = await db.Users.FirstOrDefaultAsync(u => u.Role == "Supervisor" &&
                ((u.Email != null && u.Email.ToLower() == key) || (u.Username != null && u.Username.ToLower() == key)
                 || (u.Email != null && u.Email.ToLower() == local + "@security.com")));
            if (sup?.OrganizationId == null) return (sup, new());
            var orgSites = await db.Site.Where(s => s.OrganizationId == sup.OrganizationId).OrderBy(s => s.Name).ToListAsync();
            if (!string.IsNullOrWhiteSpace(sup.AssignedSite))
            {
                var mine = orgSites.Where(s => string.Equals(s.Name, sup.AssignedSite.Trim(), StringComparison.OrdinalIgnoreCase)).ToList();
                if (mine.Count > 0) return (sup, mine);
            }
            return (sup, orgSites);
        }

        /// <summary>Guards of the site's org whose assigned site is this site; on-shift guards first.</summary>
        public static async Task<List<GuardOption>> EligibleGuardsAsync(Security_firm_projectContext db, Site site)
        {
            var guards = await db.Users.Where(u => u.Role == "Guard" && u.OrganizationId == site.OrganizationId
                                                && u.AssignedSite != null && u.AssignedSite.ToLower() == site.Name.ToLower())
                                       .ToListAsync();
            var since = DateTime.UtcNow.AddHours(-24);
            var open = await db.Attendance.Where(a => a.SiteId == site.Id && a.CheckOutTimestamp == null && a.Timestamp >= since)
                                          .Select(a => a.GuardId).ToListAsync();
            var openSet = new HashSet<string>(open, StringComparer.OrdinalIgnoreCase);
            return guards.Select(g =>
                {
                    var id = GuardIdentity.CanonicalId(g);
                    var on = openSet.Contains(id) || (g.Email != null && openSet.Contains(g.Email)) || (g.Username != null && openSet.Contains(g.Username));
                    return new GuardOption(g, id, on);
                })
                .OrderByDescending(o => o.OnShift).ThenBy(o => o.GuardId).ToList();
        }

        public static void Audit(Security_firm_projectContext db, string actor, string action, string detail, string status = "Success") =>
            db.AuditLogs.Add(new AuditLog { Actor = actor, Category = "Incident", Action = action, Detail = detail, Status = status, Timestamp = DateTime.UtcNow });
    }
}