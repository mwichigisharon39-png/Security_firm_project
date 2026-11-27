using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Security_firm_project.Data;
using Security_firm_project.Models;

namespace Security_firm_project.Services
{
    /// <summary>
    /// NAN-37: the company setting "Use property admins" (<see cref="Organization.UsePropertyAdmins"/>).
    /// Turning it off removes every PropertyAdmins link of the company. Before removing, the exact rows (user id, property id,
    /// names) are written to one audit row (<see cref="RemovedAction"/>) so they can be restored exactly when the setting is turned
    /// back on (<see cref="RestoreAsync"/>), or by hand. The operations admin always opens a property's admin area with their own
    /// login (PropertyPortalController.SessionAsync), so nothing depends on these links being present.
    /// </summary>
    public static class PropertyAdminSetting
    {
        public const string Category = "Property";
        public const string RemovedAction = "Property Admin Links Removed";
        public const string RestoredAction = "Property Admin Links Restored";
        public const string UndoMarker = "UNDO-JSON:";

        public sealed class Link
        {
            public int UserId { get; set; }
            public int PropertyId { get; set; }
            public string User { get; set; } = "";
            public string UserRole { get; set; } = "";
            public string Property { get; set; } = "";
        }

        public sealed class UndoRecord
        {
            public int AuditId { get; set; }
            public DateTime RemovedAtUtc { get; set; }
            public string RemovedBy { get; set; } = "";
            public List<Link> Links { get; set; } = new();
        }

        /// <summary>True unless the company switched property admins off. Unknown company = true (current behaviour).</summary>
        public static async Task<bool> EnabledAsync(Security_firm_projectContext db, int orgId)
        {
            if (orgId <= 0) return true;
            var v = await db.Organizations.IgnoreQueryFilters().AsNoTracking()
                .Where(o => o.Id == orgId).Select(o => (bool?)o.UsePropertyAdmins).FirstOrDefaultAsync();
            return v ?? true;
        }

        /// <summary>Every property admin link of the company, with names, ordered by property then user.</summary>
        public static async Task<List<Link>> LinksAsync(Security_firm_projectContext db, int orgId) =>
            await (from a in db.PropertyAdmins.IgnoreQueryFilters().AsNoTracking()
                   join p in db.Properties.IgnoreQueryFilters() on a.PropertyId equals p.Id
                   join u in db.Users.IgnoreQueryFilters() on a.UserId equals u.Id
                   where p.OrganizationId == orgId
                   orderby p.Name, u.Username
                   select new Link
                   {
                       UserId = a.UserId, PropertyId = a.PropertyId,
                       User = u.Username ?? u.Email ?? ("User " + u.Id), UserRole = u.Role, Property = p.Name
                   }).ToListAsync();

        /// <summary>The latest removal record of this company that has not been restored yet, or null.</summary>
        public static async Task<UndoRecord?> PendingUndoAsync(Security_firm_projectContext db, int orgId)
        {
            var rows = await db.AuditLogs.IgnoreQueryFilters().AsNoTracking()
                .Where(a => a.OrganizationId == orgId && a.Category == Category && (a.Action == RemovedAction || a.Action == RestoredAction))
                .OrderByDescending(a => a.Id).Take(20).ToListAsync();
            var restored = new HashSet<int>();
            foreach (var r in rows.Where(r => r.Action == RestoredAction))
                if (TryRef(r.Detail, out var id)) restored.Add(id);
            var last = rows.FirstOrDefault(r => r.Action == RemovedAction);
            if (last == null || restored.Contains(last.Id)) return null;
            var links = Parse(last.Detail);
            return links == null ? null : new UndoRecord { AuditId = last.Id, RemovedAtUtc = last.Timestamp, RemovedBy = last.Actor, Links = links };
        }

        /// <summary>
        /// Switch property admins off: record every link of the company in one audit row, then remove exactly those links.
        /// Returns the removed links. Saves the changes.
        /// </summary>
        public static async Task<List<Link>> TurnOffAsync(Security_firm_projectContext db, Organization org, string actor)
        {
            var links = await LinksAsync(db, org.Id);
            if (links.Count > 0)
            {
                var detail = $"Use property admins turned off. {links.Count} link(s) removed: "
                    + string.Join("; ", links.Select(l => $"{l.User} (user {l.UserId}) at {l.Property} (property {l.PropertyId})"))
                    + " " + UndoMarker + JsonSerializer.Serialize(links);
                db.AuditLogs.Add(new AuditLog { Actor = actor, Category = Category, Action = RemovedAction, Detail = detail, Status = "Success", OrganizationId = org.Id });
                foreach (var l in links)
                {
                    var row = await db.PropertyAdmins.IgnoreQueryFilters().FirstOrDefaultAsync(a => a.UserId == l.UserId && a.PropertyId == l.PropertyId);
                    if (row != null) db.PropertyAdmins.Remove(row);
                }
            }
            else
            {
                db.AuditLogs.Add(new AuditLog { Actor = actor, Category = Category, Action = "Use Property Admins Turned Off", Detail = "No property admin links to remove.", Status = "Success", OrganizationId = org.Id });
            }
            org.UsePropertyAdmins = false;
            await db.SaveChangesAsync();
            return links;
        }

        /// <summary>
        /// Switch property admins on. When <paramref name="restore"/> is true, the links in the latest removal record are put back
        /// exactly (same user id and property id), skipping any whose user or property is gone or now belongs to another company.
        /// Returns (restored, skipped). Saves the changes.
        /// </summary>
        public static async Task<(List<Link> Restored, List<Link> Skipped)> TurnOnAsync(Security_firm_projectContext db, Organization org, string actor, bool restore)
        {
            var restoredLinks = new List<Link>();
            var skipped = new List<Link>();
            var undo = restore ? await PendingUndoAsync(db, org.Id) : null;
            if (undo != null)
            {
                foreach (var l in undo.Links)
                {
                    var userOk = await db.Users.IgnoreQueryFilters().AnyAsync(u => u.Id == l.UserId && u.OrganizationId == org.Id && OpsAccess.PropertyAssignableRoles.Contains(u.Role));
                    var propOk = await db.Properties.IgnoreQueryFilters().AnyAsync(p => p.Id == l.PropertyId && p.OrganizationId == org.Id);
                    if (!userOk || !propOk) { skipped.Add(l); continue; }
                    if (!await db.PropertyAdmins.IgnoreQueryFilters().AnyAsync(a => a.UserId == l.UserId && a.PropertyId == l.PropertyId))
                        db.PropertyAdmins.Add(new PropertyAdmin { UserId = l.UserId, PropertyId = l.PropertyId });
                    restoredLinks.Add(l);
                }
                db.AuditLogs.Add(new AuditLog
                {
                    Actor = actor, Category = Category, Action = RestoredAction, Status = skipped.Count == 0 ? "Success" : "Warning", OrganizationId = org.Id,
                    Detail = $"REF:{undo.AuditId} Use property admins turned on. {restoredLinks.Count} link(s) restored: "
                        + string.Join("; ", restoredLinks.Select(l => $"{l.User} (user {l.UserId}) at {l.Property} (property {l.PropertyId})"))
                        + (skipped.Count > 0 ? $". Skipped {skipped.Count}: " + string.Join("; ", skipped.Select(l => $"user {l.UserId} at property {l.PropertyId}")) : "")
                });
            }
            else
            {
                db.AuditLogs.Add(new AuditLog { Actor = actor, Category = Category, Action = "Use Property Admins Turned On", Detail = "No links restored.", Status = "Success", OrganizationId = org.Id });
            }
            org.UsePropertyAdmins = true;
            await db.SaveChangesAsync();
            return (restoredLinks, skipped);
        }

        private static bool TryRef(string? detail, out int id)
        {
            id = 0;
            if (detail == null || !detail.StartsWith("REF:", StringComparison.Ordinal)) return false;
            var end = detail.IndexOf(' ');
            return int.TryParse(end > 4 ? detail[4..end] : detail[4..], out id);
        }

        private static List<Link>? Parse(string? detail)
        {
            if (string.IsNullOrEmpty(detail)) return null;
            var i = detail.IndexOf(UndoMarker, StringComparison.Ordinal);
            if (i < 0) return null;
            try { return JsonSerializer.Deserialize<List<Link>>(detail[(i + UndoMarker.Length)..]); } catch { return null; }
        }
    }
}
