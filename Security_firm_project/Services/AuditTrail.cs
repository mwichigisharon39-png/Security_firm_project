using Microsoft.EntityFrameworkCore;
using Security_firm_project.Data;
using Security_firm_project.Models;

namespace Security_firm_project.Services
{
    /// <summary>
    /// One AuditLog table. Category "Security" (plus a few access-control actions written earlier under other categories)
    /// is the security log. Every other category is the activity log. OrganizationId and PropertyId only scope who may see a row.
    /// </summary>
    public static class AuditTrail
    {
        public const string Security = "Security";
        public const int PageSize = 50;

        public static void Add(Security_firm_projectContext db, string category, string action, string? actor, string? detail,
            string status = "Success", int? organizationId = null, int? propertyId = null)
        {
            db.AuditLogs.Add(new AuditLog
            {
                Timestamp = DateTime.UtcNow,
                Actor = Clip(string.IsNullOrWhiteSpace(actor) ? "unknown" : actor.Trim(), 256),
                Category = Clip(string.IsNullOrWhiteSpace(category) ? "Activity" : category.Trim(), 80),
                Action = Clip(string.IsNullOrWhiteSpace(action) ? "Event" : action.Trim(), 160),
                Detail = SafeDetail(detail),
                Status = Clip(string.IsNullOrWhiteSpace(status) ? "Success" : status.Trim(), 40),
                OrganizationId = organizationId is > 0 ? organizationId : null,
                PropertyId = propertyId is > 0 ? propertyId : null
            });
        }

        /// <summary>True when the row belongs on the security log. Everything else is activity.</summary>
        public static bool IsSecurity(string? category, string? action)
        {
            if (string.Equals(category, Security, StringComparison.OrdinalIgnoreCase)) return true;
            var a = action ?? "";
            return a.Contains("Password", StringComparison.OrdinalIgnoreCase)
                || a == "Company Status"
                || a.Contains("Permission", StringComparison.OrdinalIgnoreCase)
                || a.Contains("Activated", StringComparison.OrdinalIgnoreCase)
                || a.Contains("Deactivated", StringComparison.OrdinalIgnoreCase)
                || a.Contains("Access Denied", StringComparison.OrdinalIgnoreCase)
                || a.Contains("Role Changed", StringComparison.OrdinalIgnoreCase)
                || a == "Tenant Admin Assigned";
        }

        public static async Task<LogListVm> LoadAsync(Security_firm_projectContext db, bool security, int? organizationId,
            IReadOnlyList<int>? propertyIds, string title, string actionUrl, DateTime? from, DateTime? to, string? search, int page)
        {
            var q = db.AuditLogs.AsNoTracking().AsQueryable();
            q = security ? q.Where(SecurityRows()) : q.Where(ActivityRows());

            if (organizationId is int oid)
                q = oid > 0 ? q.Where(l => l.OrganizationId == oid) : q.Where(l => false);

            if (propertyIds != null)
            {
                var ids = propertyIds.Where(id => id > 0).Distinct().ToList();
                q = ids.Count == 0
                    ? q.Where(l => false)
                    : q.Where(l => l.PropertyId != null && ids.Contains(l.PropertyId.Value));
            }

            if (from.HasValue)
            {
                var start = KenyaTime.EatDateStartUtc(from.Value);
                q = q.Where(l => l.Timestamp >= start);
            }
            if (to.HasValue)
            {
                var end = KenyaTime.EatDateStartUtc(to.Value.AddDays(1));
                q = q.Where(l => l.Timestamp < end);
            }

            var term = (search ?? "").Trim();
            if (term.Length > 200) term = term[..200];
            if (term.Length > 0)
                q = q.Where(l => l.Actor.Contains(term) || l.Action.Contains(term) || l.Detail.Contains(term));

            var total = await q.CountAsync();
            var pages = Math.Max(1, (int)Math.Ceiling(total / (double)PageSize));
            if (page < 1) page = 1;
            if (page > pages) page = pages;

            var rows = await q.OrderByDescending(l => l.Timestamp).ThenByDescending(l => l.Id)
                .Skip((page - 1) * PageSize).Take(PageSize).ToListAsync();

            return new LogListVm
            {
                Title = title,
                ActionUrl = actionUrl,
                From = from?.Date,
                To = to?.Date,
                Search = term,
                Page = page,
                PageCount = pages,
                Total = total,
                Rows = rows
            };
        }

        public static string ObAction(string? entryType, string verb)
        {
            return entryType switch
            {
                "Complaint" => verb == "logged" ? "Complaint logged" : "Complaint " + verb,
                "Occurrence" => verb == "logged" ? "Daily occurrence logged" : "Daily occurrence " + verb,
                _ => verb == "logged" ? "Incident logged" : "Incident " + verb
            };
        }

        // Translated to SQL. Kept in one place so the security page and the activity page cannot overlap.
        private static System.Linq.Expressions.Expression<Func<AuditLog, bool>> SecurityRows() => l =>
            l.Category == Security
            || l.Action.Contains("Password")
            || l.Action == "Company Status"
            || l.Action.Contains("Permission")
            || l.Action.Contains("Activated")
            || l.Action.Contains("Deactivated")
            || l.Action.Contains("Access Denied")
            || l.Action.Contains("Role Changed")
            || l.Action == "Tenant Admin Assigned";

        private static System.Linq.Expressions.Expression<Func<AuditLog, bool>> ActivityRows() => l =>
            l.Category != Security
            && !l.Action.Contains("Password")
            && l.Action != "Company Status"
            && !l.Action.Contains("Permission")
            && !l.Action.Contains("Activated")
            && !l.Action.Contains("Deactivated")
            && !l.Action.Contains("Access Denied")
            && !l.Action.Contains("Role Changed")
            && l.Action != "Tenant Admin Assigned";

        private static string SafeDetail(string? detail)
        {
            var d = (detail ?? "").Trim();
            if (d.Length == 0) return "";
            if (d.Contains("PasswordHash", StringComparison.OrdinalIgnoreCase)
                || d.Contains("password=", StringComparison.OrdinalIgnoreCase)
                || d.Contains(PasswordPolicy.SharedDefault, StringComparison.Ordinal)
                || d.Contains(".AspNetCore", StringComparison.OrdinalIgnoreCase))
                return "(detail omitted)";
            return Clip(d, 2000);
        }

        private static string Clip(string value, int max) => value.Length <= max ? value : value[..max];
    }

    public class LogListVm
    {
        public string Title { get; set; } = "";
        public string ActionUrl { get; set; } = "";
        public DateTime? From { get; set; }
        public DateTime? To { get; set; }
        public string Search { get; set; } = "";
        public int Page { get; set; } = 1;
        public int PageCount { get; set; } = 1;
        public int Total { get; set; }
        public List<AuditLog> Rows { get; set; } = new();
    }
}
