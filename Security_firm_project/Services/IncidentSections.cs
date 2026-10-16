using Security_firm_project.Models;

namespace Security_firm_project.Services
{
    /// <summary>
    /// Splits Digital OB / incident lists into "Unresolved" (first, open; most urgent then oldest first) and
    /// "Resolved" (collapsed; newest resolved first). Status values: Open, Assigned, Resolved (DigitalOB.Status);
    /// guard hand-offs use GuardStatus Assigned / InProgress / Resolved.
    /// </summary>
    public static class IncidentSections
    {
        public record Section(string Key, string Title, List<DigitalOB> Items, bool Open, string Icon, string Badge, string Empty);

        public static bool IsResolved(DigitalOB o) => o.Status == "Resolved";

        /// <summary>For a guard's own hand-off view: resolved by the guard or closed overall.</summary>
        public static bool IsResolvedForGuard(DigitalOB o) => o.GuardStatus == "Resolved" || o.Status == "Resolved";

        private static int Rank(string? p) => p?.ToLower() switch { "critical" => 0, "high" => 1, "medium" => 2, _ => 3 };

        public static DateTime? ResolvedTime(DigitalOB o) => o.ResolvedAt ?? o.GuardResolvedAt;

        /// <param name="awaiting">Supervisor/admin views: put resolved-but-unverified incidents in a middle "Awaiting verification" section (overdue first).</param>
        public static List<Section> Split(IEnumerable<DigitalOB>? items, Func<DigitalOB, bool>? isResolved = null, bool awaiting = false)
        {
            var list = (items ?? Enumerable.Empty<DigitalOB>()).ToList();
            var res = isResolved ?? IsResolved;
            var unresolved = list.Where(o => !res(o)).OrderBy(o => Rank(o.Priority)).ThenBy(o => o.Timestamp).ToList();
            var resolvedAll = list.Where(res).ToList();
            var pending = awaiting ? resolvedAll.Where(IncidentVerification.IsAwaiting).ToList() : new List<DigitalOB>();
            var resolved = resolvedAll.Except(pending).OrderByDescending(o => ResolvedTime(o) ?? o.Timestamp).ToList();
            var sections = new List<Section>
            {
                new("unresolved", "Unresolved", unresolved, true, "bi-exclamation-circle text-warning", "bg-warning text-dark", "No unresolved incidents in this view."),
            };
            if (awaiting)
            {
                var overdue = pending.Any(IncidentVerification.IsOverdue);
                sections.Add(new("awaiting", "Awaiting verification", pending
                        .OrderByDescending(IncidentVerification.IsOverdue).ThenBy(o => o.FollowUpDueAt ?? DateTime.MaxValue).ToList(),
                    true, "bi-hourglass-split " + (overdue ? "text-danger" : "text-info"), overdue ? "bg-danger" : "bg-info text-dark", "Nothing awaiting verification in this view."));
            }
            sections.Add(new("resolved", "Resolved", resolved, false, "bi-check2-circle text-success", "bg-success", "No resolved incidents in this view."));
            return sections;
        }

        /// <summary>"Resolved 12 Oct 14:03 · by X" (time in server-local time like the rest of the OB pages; by = handler on record).</summary>
        public static string ResolvedInfo(DigitalOB o)
        {
            var t = ResolvedTime(o);
            var by = !string.IsNullOrWhiteSpace(o.ResolvedBy) ? o.ResolvedBy : o.GuardStatus == "Resolved" && !string.IsNullOrWhiteSpace(o.AssignedGuardId) && o.ResolvedAt == null
                ? o.AssignedGuardId
                : (o.AssignedAdmin ?? o.AssignedSupervisor ?? o.AssignedGuardId);
            return "Resolved" + (t.HasValue ? " " + DateTime.SpecifyKind(t.Value, DateTimeKind.Utc).ToLocalTime().ToString("dd MMM HH:mm") : "")
                 + (string.IsNullOrWhiteSpace(by) ? "" : " · by " + by);
        }
    }
}
