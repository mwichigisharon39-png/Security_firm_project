using Microsoft.EntityFrameworkCore;
using Security_firm_project.Data;
using Security_firm_project.Models;

namespace Security_firm_project.Services
{
    /// <summary>
    /// Rules for supervisor -> guard incident assignment.
    /// Simple = Low/Medium priority, not escalated. High/Critical stay with the admin unless the admin delegates them to a supervisor.
    /// </summary>
    public static class IncidentAssignment
    {
        public static readonly string[] SimplePriorities = { "Low", "Medium" };

        public static bool IsSimple(DigitalOB e) =>
            SimplePriorities.Contains(e.Priority ?? "", StringComparer.OrdinalIgnoreCase) && e.EscalatedToAdminAt == null;

        /// <summary>An admin explicitly delegated this incident to a supervisor (any priority), and it hasn't been escalated back.</summary>
        public static bool IsDelegated(DigitalOB e) => !string.IsNullOrWhiteSpace(e.AssignedSupervisor) && e.EscalatedToAdminAt == null;

        /// <summary>Supervisor may hand to a guard: simple incidents, or any incident the admin delegated to a supervisor.</summary>
        public static bool IsAssignable(DigitalOB e) => (IsSimple(e) || IsDelegated(e)) && e.Status != "Resolved";

        /// <summary>Keys an incident's AssignedSupervisor may hold for this supervisor (email, username, legacy alias).</summary>
        public static List<string> SupervisorKeys(User? sup)
        {
            var keys = new List<string>();
            if (sup == null) return keys;
            if (!string.IsNullOrWhiteSpace(sup.Email)) keys.Add(sup.Email.Trim().ToLower());
            if (!string.IsNullOrWhiteSpace(sup.Username)) { keys.Add(sup.Username.Trim().ToLower()); keys.Add(sup.Username.Trim().ToLower() + "@security.com"); }
            return keys.Distinct().ToList();
        }

        public static bool IsAssignedTo(DigitalOB e, User? sup) =>
            !string.IsNullOrWhiteSpace(e.AssignedSupervisor) && SupervisorKeys(sup).Contains(e.AssignedSupervisor.Trim().ToLower());

        /// <summary>Incidents a supervisor may see/act on: at their properties, or assigned to them by an admin (same org only).</summary>
        public static IQueryable<DigitalOB> ScopedIncidents(Security_firm_projectContext db, User? sup, List<Property> properties)
        {
            var ids = properties.Select(s => s.Id).ToList();
            var keys = SupervisorKeys(sup);
            var org = sup?.OrganizationId ?? -1;
            return ObPropertyLocation.WithPlace(db.DigitalOB).Where(o => o.Property != null && o.Property.OrganizationId == org &&
                (ids.Contains(o.PropertyId) || (o.AssignedSupervisor != null && keys.Contains(o.AssignedSupervisor.Trim().ToLower()))));
        }

        /// <summary>Resolve the person who logged an incident (GuardId may be an email, username or alias).</summary>
        public static async Task<Dictionary<string, User>> LoggersAsync(Security_firm_projectContext db, IEnumerable<string?> ids, int? orgId)
        {
            var keys = ids.Where(i => !string.IsNullOrWhiteSpace(i)).Select(i => i!.Trim().ToLower()).Distinct().ToList();
            var map = new Dictionary<string, User>(StringComparer.OrdinalIgnoreCase);
            if (keys.Count == 0) return map;
            var users = await db.Users.Where(u => u.OrganizationId == orgId &&
                ((u.Email != null && keys.Contains(u.Email.ToLower())) || (u.Username != null && keys.Contains(u.Username.ToLower())))).ToListAsync();
            foreach (var u in users)
            {
                if (!string.IsNullOrWhiteSpace(u.Email)) map[u.Email] = u;
                if (!string.IsNullOrWhiteSpace(u.Username)) map[u.Username] = u;
                map[GuardIdentity.CanonicalId(u)] = u;
            }
            return map;
        }

        public sealed record GuardOption(User User, string GuardId, bool OnShift);

        /// <summary>The supervisor's DB user and the properties they head (see SupervisorScope; empty when none).</summary>
        public static async Task<(User? Supervisor, List<Property> Properties)> SupervisorScopeAsync(Security_firm_projectContext db, string? name)
        {
            var key = (name ?? "").Trim().ToLower();
            if (key.Length == 0) return (null, new());
            var local = key.Contains('@') ? key.Split('@')[0] : key;
            var sup = await db.Users.FirstOrDefaultAsync(u => u.Role == "Supervisor" &&
                ((u.Email != null && u.Email.ToLower() == key) || (u.Username != null && u.Username.ToLower() == key)
                 || (u.Email != null && u.Email.ToLower() == local + "@security.com")));
            if (sup?.OrganizationId == null) return (sup, new());
            // Only the properties this supervisor heads (direct property supervisor + properties in zones they head); never all org properties.
            // NAN-26: narrowed by the supervisor's own "Viewing" switcher (never by another user's choice).
            return (sup, SupervisorView.Apply(await SupervisorScope.PropertiesAsync(db, sup), name));
        }

        /// <summary>Guards of the property's org allocated to this property (by id); on-shift guards first.</summary>
        public static async Task<List<GuardOption>> EligibleGuardsAsync(Security_firm_projectContext db, Property property)
        {
            var guards = await db.Users.Where(u => u.Role == "Guard" && u.OrganizationId == property.OrganizationId
                                                && u.AssignedPropertyId == property.Id)
                                       .ToListAsync();
            var since = DateTime.UtcNow.AddHours(-24);
            var open = await db.Attendance.Where(a => a.PropertyId == property.Id && a.CheckOutTimestamp == null && a.Timestamp >= OnDuty.HardCutUtc() && (a.ExtendedUntilUtc ?? a.PlannedEndUtc ?? a.Timestamp.AddHours(OnDuty.FallbackShiftHours)) >= OnDuty.GraceCutUtc())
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

        public static void Audit(Security_firm_projectContext db, string actor, string action, string detail, string status = "Success", int? organizationId = null, int? propertyId = null) =>
            AuditTrail.Add(db, "Incident", action, actor, detail, status, organizationId, propertyId);
    }
}