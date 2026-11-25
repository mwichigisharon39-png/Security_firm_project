using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using Security_firm_project.Data;
using Security_firm_project.Models;

namespace Security_firm_project.Services
{
    /// <summary>
    /// NAN-25: fills OrganizationId / PropertyId on new AuditLog rows that were written without them,
    /// so org-scoped logs (Ops dashboard, /Ops/ActivityLog) can show them. Runs inside SaveChanges.
    /// Order: PropertyId -> its org; else the signed-in user's org claim; else the actor's user row (one org only).
    /// PropertyId is inferred only when exactly one of the org's property names appears in the detail.
    /// Never throws: a failed lookup leaves the row as written.
    /// </summary>
    public static class AuditScope
    {
        public static async Task FillAsync(Security_firm_projectContext db, CancellationToken ct = default)
        {
            List<AuditLog> rows;
            try
            {
                rows = db.ChangeTracker.Entries<AuditLog>()
                    .Where(e => e.State == EntityState.Added && (e.Entity.OrganizationId == null || e.Entity.PropertyId == null))
                    .Select(e => e.Entity).ToList();
            }
            catch { return; }
            if (rows.Count == 0) return;

            try
            {
                int? tenant = db.TenantOrganizationId is int t && t > 0 ? t : null;
                var propOrg = new Dictionary<int, int>();
                var actorOrg = new Dictionary<string, int?>(StringComparer.OrdinalIgnoreCase);
                var orgProps = new Dictionary<int, List<(int Id, string Name)>>();

                foreach (var row in rows)
                {
                    if (row.OrganizationId == null && row.PropertyId is int pid && pid > 0)
                    {
                        if (!propOrg.TryGetValue(pid, out var po))
                        {
                            po = await db.Properties.IgnoreQueryFilters().AsNoTracking()
                                .Where(p => p.Id == pid).Select(p => p.OrganizationId).FirstOrDefaultAsync(ct);
                            propOrg[pid] = po;
                        }
                        if (po > 0) row.OrganizationId = po;
                    }

                    if (row.OrganizationId == null && tenant != null) row.OrganizationId = tenant;

                    if (row.OrganizationId == null && !string.IsNullOrWhiteSpace(row.Actor))
                    {
                        var key = row.Actor.Trim();
                        if (!actorOrg.TryGetValue(key, out var ao))
                        {
                            var orgs = await db.Users.IgnoreQueryFilters().AsNoTracking()
                                .Where(u => u.OrganizationId != null && (u.Username == key || u.Email == key))
                                .Select(u => u.OrganizationId).Distinct().Take(2).ToListAsync(ct);
                            ao = orgs.Count == 1 ? orgs[0] : null;
                            actorOrg[key] = ao;
                        }
                        if (ao is int a && a > 0) row.OrganizationId = a;
                    }

                    if (row.PropertyId == null && row.OrganizationId is int oid && !string.IsNullOrWhiteSpace(row.Detail))
                    {
                        if (!orgProps.TryGetValue(oid, out var props))
                        {
                            props = (await db.Properties.IgnoreQueryFilters().AsNoTracking()
                                    .Where(p => p.OrganizationId == oid).Select(p => new { p.Id, p.Name }).ToListAsync(ct))
                                .Where(p => !string.IsNullOrWhiteSpace(p.Name) && p.Name.Trim().Length >= 3)
                                .Select(p => (p.Id, p.Name.Trim())).ToList();
                            orgProps[oid] = props;
                        }
                        var hits = props.Where(p => Regex.IsMatch(row.Detail, @"(?<![\w.])" + Regex.Escape(p.Name) + @"(?![\w])", RegexOptions.IgnoreCase))
                            .Select(p => p.Id).Distinct().Take(2).ToList();
                        if (hits.Count == 1) row.PropertyId = hits[0];
                    }
                }
            }
            catch { /* scoping is best effort; never block the save */ }
        }
    }
}
