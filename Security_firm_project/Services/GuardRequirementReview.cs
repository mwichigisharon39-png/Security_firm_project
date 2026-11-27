using Microsoft.EntityFrameworkCore;
using Security_firm_project.Data;
using Security_firm_project.Models;

namespace Security_firm_project.Services
{
    /// <summary>
    /// NAN-43: review of client guard-requirement requests (guards on site per day / night shift), shared by the Admin page and the Ops
    /// Requests tab so both behave the same. Approve applies the numbers to the property; Reject records the decision. Org-scoped.
    /// </summary>
    public static class GuardRequirementReview
    {
        public sealed class Row
        {
            public GuardRequirementRequest R { get; set; } = null!;
            public Property? Target { get; set; }
            public string Client { get; set; } = "";
        }

        public static IQueryable<GuardRequirementRequest> Scoped(Security_firm_projectContext db, int? orgId) =>
            db.GuardRequirementRequests.Include(r => r.Property).Where(r => orgId == null || r.OrganizationId == orgId);

        public static Task<int> PendingCountAsync(Security_firm_projectContext db, int orgId) =>
            db.GuardRequirementRequests.AsNoTracking().CountAsync(r => r.OrganizationId == orgId && r.Status == "Pending");

        /// <summary>Property the request applies to: its own property, else the client's property (owned via ClientUserId or by assigned-site name).</summary>
        public static async Task<Property?> TargetPropertyAsync(Security_firm_projectContext db, GuardRequirementRequest r)
        {
            if (r.PropertyId.HasValue)
            {
                var byId = await db.Properties.IgnoreQueryFilters()
                    .FirstOrDefaultAsync(s => s.Id == r.PropertyId.Value);
                if (byId != null && (r.OrganizationId == 0 || byId.OrganizationId == r.OrganizationId)) return byId;
            }
            var client = await db.Users.IgnoreQueryFilters().FirstOrDefaultAsync(u => u.Id == r.ClientUserPk);
            if (client == null) return null;
            var assigned = string.IsNullOrWhiteSpace(client.AssignedProperty) ? null : client.AssignedProperty.Trim().ToLower();
            var org = r.OrganizationId > 0 ? r.OrganizationId : client.OrganizationId ?? 0;
            return await db.Properties.IgnoreQueryFilters().Where(s => (org == 0 || s.OrganizationId == org) && (s.ClientUserId == client.Id || (client.AssignedPropertyId != null && s.Id == client.AssignedPropertyId) || (assigned != null && s.Name.ToLower() == assigned)))
                .OrderBy(s => s.Name).FirstOrDefaultAsync();
        }

        public static string FormatClient(User? u, string fallback)
        {
            if (u == null) return string.IsNullOrWhiteSpace(fallback) ? "Unknown client" : fallback;
            var name = (u.Username ?? "").Trim();
            var email = (u.Email ?? "").Trim();
            if (name.Length > 0 && email.Length > 0 && !name.Equals(email, StringComparison.OrdinalIgnoreCase)) return $"{name} · {email}";
            if (email.Length > 0) return email;
            if (name.Length > 0) return name;
            return string.IsNullOrWhiteSpace(fallback) ? "Unknown client" : fallback;
        }

        /// <summary>Pending requests (oldest first) followed by the latest reviewed ones, with target property and client label.</summary>
        public static async Task<(List<Row> Pending, List<Row> Recent)> ListAsync(Security_firm_projectContext db, int? orgId, int recent = 10)
        {
            var pending = await Scoped(db, orgId).AsNoTracking().Where(r => r.Status == "Pending").OrderBy(r => r.CreatedAt).ToListAsync();
            var done = await Scoped(db, orgId).AsNoTracking().Where(r => r.Status != "Pending").OrderByDescending(r => r.ReviewedAt).Take(recent).ToListAsync();
            var pks = pending.Concat(done).Select(r => r.ClientUserPk).Where(id => id > 0).Distinct().ToList();
            var users = pks.Count == 0 ? new Dictionary<int, User>() : await db.Users.AsNoTracking().Where(u => pks.Contains(u.Id)).ToDictionaryAsync(u => u.Id);
            Row Make(GuardRequirementRequest r, bool withTarget)
            {
                users.TryGetValue(r.ClientUserPk, out var u);
                return new Row { R = r, Client = FormatClient(u, r.ClientUserId) };
            }
            var p = pending.Select(r => Make(r, true)).ToList();
            foreach (var row in p) row.Target = await TargetPropertyAsync(db, row.R);
            var d = done.Select(r => Make(r, false)).ToList();
            foreach (var row in d) row.Target = row.R.Property;
            return (p, d);
        }

        private static void ClearNotification(Security_firm_projectContext db, GuardRequirementRequest r, string actor)
        {
            var msg = Security_firm_projectContext.GuardRequirementNotice(r);
            foreach (var n in db.AdminNotifications.Where(n => n.OrganizationId == r.OrganizationId && n.Type == "GuardRequirementRequested" && n.ReadAt == null && n.Message == msg))
            { n.ReadAt = DateTime.UtcNow; n.ReadBy = actor; }
        }

        public static async Task<(bool Ok, string Message)> ApproveAsync(Security_firm_projectContext db, int? orgId, int id, string actor, string? note)
        {
            var r = await Scoped(db, orgId).FirstOrDefaultAsync(x => x.Id == id);
            if (r == null || r.Status != "Pending") return (false, "Request not found or already reviewed.");
            note = (note ?? "").Trim();
            if (note.Length > 1000) return (false, "Note must be at most 1000 characters.");
            var property = await TargetPropertyAsync(db, r);
            if (property == null) return (false, $"{r.ClientUserId} has no property yet. Assign the client a property first, then approve.");

            var od = property.DayGuardsRequired; var on = property.NightGuardsRequired;
            property.DayGuardsRequired = GuardCoverage.Clamp(r.DayGuards);
            property.NightGuardsRequired = GuardCoverage.Clamp(r.NightGuards);
            await GuardAllocationService.SyncDefaultsAsync(db, property); // keep the shift requirement rows in step
            r.PropertyId = property.Id; r.PreviousDayGuards ??= od; r.PreviousNightGuards ??= on;
            r.Status = "Approved"; r.ReviewedBy = actor; r.ReviewedAt = DateTime.UtcNow; r.ReviewNote = note.Length == 0 ? null : note;
            ClearNotification(db, r, actor);
            db.AuditLogs.Add(new AuditLog { Actor = actor, Category = "Property", Action = "Guard Requirements Updated", OrganizationId = r.OrganizationId, PropertyId = property.Id,
                Detail = $"Request from {r.ClientUserId} approved: {property.Name} day {od} -> {property.DayGuardsRequired}, night {on} -> {property.NightGuardsRequired}", Status = "Success", Timestamp = DateTime.UtcNow });
            await db.SaveChangesAsync();
            return (true, $"Approved. {property.Name} now requires {property.DayGuardsRequired} day / {property.NightGuardsRequired} night guard(s).");
        }

        public static async Task<(bool Ok, string Message)> RejectAsync(Security_firm_projectContext db, int? orgId, int id, string actor, string? note)
        {
            var r = await Scoped(db, orgId).FirstOrDefaultAsync(x => x.Id == id);
            if (r == null || r.Status != "Pending") return (false, "Request not found or already reviewed.");
            note = (note ?? "").Trim();
            if (note.Length > 1000) return (false, "Note must be at most 1000 characters.");
            r.Status = "Rejected"; r.ReviewedBy = actor; r.ReviewedAt = DateTime.UtcNow; r.ReviewNote = note.Length == 0 ? null : note;
            ClearNotification(db, r, actor);
            db.AuditLogs.Add(new AuditLog { Actor = actor, Category = "Client", Action = "Reject guard requirements", OrganizationId = r.OrganizationId, PropertyId = r.PropertyId,
                Detail = $"Request from {r.ClientUserId} ({r.DayGuards} day / {r.NightGuards} night)" + (note.Length > 0 ? $": {note}" : ""), Status = "Warning", Timestamp = DateTime.UtcNow });
            await db.SaveChangesAsync();
            return (true, "Request rejected.");
        }
    }
}
