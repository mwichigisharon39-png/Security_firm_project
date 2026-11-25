using System.Security.Claims;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using Security_firm_project.Data;
using Security_firm_project.Models;

namespace Security_firm_project.Services
{
    /// <summary>Shared loader for the supervisor portal: properties in SupervisorScope, plus helpers the portal pages share.</summary>
    public static class SupervisorPortal
    {
        public sealed class Scope
        {
            public User? Supervisor { get; init; }
            public List<Property> Properties { get; init; } = new();
            /// <summary>NAN-26: every allowed property, before the "Viewing" switcher narrows <see cref="Properties"/>.</summary>
            public List<Property> AllProperties { get; init; } = new();
            /// <summary>NAN-26: the validated switcher choice (null = All properties).</summary>
            public int? SelectedPropertyId { get; init; }
            public List<int> PropertyIds { get; init; } = new();
            /// <summary>False for admins (tenant-wide). True for a supervisor, who only sees headed properties.</summary>
            public bool Restricted { get; init; }
        }

        public static async Task<Scope> LoadAsync(Security_firm_projectContext db, ClaimsPrincipal user)
        {
            if (!SupervisorScope.IsScoped(user))
            {
                var all = await db.Properties.AsNoTracking().OrderBy(p => p.Name).ToListAsync();
                var me = await GuardMessaging.CurrentUserAsync(db, user);
                return new Scope { Supervisor = me, Properties = all, AllProperties = all, PropertyIds = all.Select(p => p.Id).ToList(), Restricted = false };
            }
            var sup = await SupervisorScope.FindAsync(db, user.Identity?.Name);
            var allowed = await SupervisorScope.PropertiesAsync(db, sup);
            // NAN-26: the "Viewing" switcher narrows the portal to one allowed property; anything else means All properties.
            var props = SupervisorView.Apply(allowed, user.Identity?.Name);
            return new Scope { Supervisor = sup, Properties = props, AllProperties = allowed, PropertyIds = props.Select(p => p.Id).ToList(), Restricted = true,
                SelectedPropertyId = props.Count == 1 && allowed.Count > 1 ? props[0].Id : null };
        }

        public static HashSet<string> KeysOf(User g)
        {
            var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if (!string.IsNullOrWhiteSpace(g.Username)) set.Add(g.Username.Trim());
            if (!string.IsNullOrWhiteSpace(g.Email)) set.Add(g.Email.Trim());
            var canon = GuardIdentity.CanonicalId(g);
            if (!string.IsNullOrWhiteSpace(canon)) set.Add(canon.Trim());
            return set;
        }

        public static bool MatchesGuard(User g, string? guardId) =>
            !string.IsNullOrWhiteSpace(guardId) && KeysOf(g).Contains(guardId.Trim());

        /// <summary>Attendance ids flagged by the Late Check-In audit rows (same source as the guard dashboard).</summary>
        public static async Task<HashSet<int>> LateAttendanceIdsAsync(Security_firm_projectContext db, IEnumerable<int> attendanceIds, DateTime sinceUtc)
        {
            var wanted = attendanceIds.ToHashSet();
            var late = new HashSet<int>();
            if (wanted.Count == 0) return late;
            var details = await db.AuditLogs.AsNoTracking()
                .Where(l => l.Action == "Late Check-In" && l.Timestamp >= sinceUtc)
                .Select(l => l.Detail).ToListAsync();
            foreach (var d in details)
            {
                var m = Regex.Match(d ?? "", @"Attendance #(\d+);");
                if (m.Success && int.TryParse(m.Groups[1].Value, out var id) && wanted.Contains(id))
                    late.Add(id);
            }
            return late;
        }

        public static async Task<Dictionary<int, HandoverPendingWork>> HandoverWorkAsync(Security_firm_projectContext db, IEnumerable<int> handoverIds)
        {
            var ids = handoverIds.Distinct().ToList();
            var map = ids.ToDictionary(id => id, _ => new HandoverPendingWork());
            if (ids.Count == 0) return map;
            var tasks = await db.HandoverTasks.AsNoTracking().Where(t => ids.Contains(t.ShiftHandoverId)).OrderBy(t => t.SortOrder).ThenBy(t => t.Id).ToListAsync();
            var acks = await db.HandoverIncidentAcks.AsNoTracking().Include(a => a.DigitalOB).Where(a => ids.Contains(a.ShiftHandoverId)).ToListAsync();
            foreach (var t in tasks)
                if (map.TryGetValue(t.ShiftHandoverId, out var w)) w.Tasks.Add(t);
            foreach (var a in acks)
                if (map.TryGetValue(a.ShiftHandoverId, out var w)) w.Incidents.Add(a);
            return map;
        }

        public static bool IsNightShift(string? name) =>
            (name ?? "").Contains("night", StringComparison.OrdinalIgnoreCase);

        public static string GuardLabel(User? g) =>
            g == null ? "—" : (g.Username ?? g.Email ?? RefLabels.NoName);
    }

    /// <summary>Tasks and incident acknowledgements recorded on one shift handover.</summary>
    public class HandoverPendingWork
    {
        public List<HandoverTask> Tasks { get; set; } = new();
        public List<HandoverIncidentAck> Incidents { get; set; } = new();
    }
}
