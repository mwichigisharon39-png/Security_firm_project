using System.Globalization;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using Security_firm_project.Data;
using Security_firm_project.Models;

namespace Security_firm_project.Services
{
    /// <summary>
    /// NAN-40: what the signed-in property owner may see. Every client portal query uses <see cref="ClientCtx.Ids"/>, which are only
    /// properties whose <c>ClientUserId</c> is this client (same company, active, open for sign-in). Nothing else is ever offered.
    /// </summary>
    public sealed class ClientCtx
    {
        public User Client { get; init; } = null!;
        public Property Current { get; init; } = null!;
        public List<Property> Mine { get; init; } = new();
        /// <summary>"All my properties" view: the default for clients with more than one property (view=one picks the property in the address).</summary>
        public bool All { get; init; }
        public bool Multi => Mine.Count > 1;
        public List<Property> Selected => All ? Mine : new List<Property> { Current };
        public List<int> Ids => Selected.Select(x => x.Id).ToList();
        /// <summary>Query string that keeps a single-property view while moving between menu pages (empty = default view).</summary>
        public string Qs => All ? "" : Multi ? "?view=one" : "";
        public string Base => PropertyPortal.Url(Current);
        public string Scope => All ? "All my properties" : Current.Name;
    }

    public sealed record ClientTimelineItem(DateTime AtUtc, string Title, string? Note);

    public static class ClientPortal
    {
        public static async Task<ClientCtx?> ResolveAsync(Security_firm_projectContext db, Property current, User client, string? view)
        {
            var mine = (await db.Properties.IgnoreQueryFilters().AsNoTracking()
                    .Include(x => x.Organization).Include(x => x.PropertyType)
                    .Where(x => x.ClientUserId == client.Id && x.OrganizationId == client.OrganizationId && x.IsActive)
                    .OrderBy(x => x.Name).ToListAsync())
                .Where(PropertyPortal.IsOpen).ToList();
            var cur = mine.FirstOrDefault(x => x.Id == current.Id);
            if (cur == null) return null;
            var all = mine.Count > 1 && !string.Equals(view, "one", StringComparison.OrdinalIgnoreCase);
            return new ClientCtx { Client = client, Current = cur, Mine = mine, All = all };
        }

        /// <summary>"StephenWafula.210" -> "Stephen Wafula".</summary>
        public static string GuardName(string? username)
        {
            var s = (username ?? "").Trim();
            var at = s.IndexOf('@');
            if (at > 0) s = s[..at];
            s = Regex.Replace(s, @"[._\- ]\d+$", "");
            s = Regex.Replace(s, @"(?<=[a-z])(?=[A-Z])", " ");
            s = s.Replace('_', ' ').Replace('.', ' ').Trim();
            return s.Length == 0 ? "Guard" : s;
        }

        /// <summary>
        /// OB categories that are internal working records, never shown to a client: cover logs, auto-reopen rows, internal notes, routine
        /// log lines and shift handovers. Kept as one closed list because the set of
        /// internal categories is fixed by the code, while supervisors may type their own client-facing categories (e.g. "Fire").
        /// </summary>
        public static readonly string[] InternalIncidentTypes =
        {
            GuardCoverAssignment.Category, "Incident Reopened", "Ops Note", "Note", "Routine Log",
            ShiftHandoverService.ObIncidentType
        };

        /// <summary>OB rows a property owner may see: real incidents only (EntryType Incident, not an internal category, not system rows).</summary>
        public static IQueryable<DigitalOB> ClientIncidents(IQueryable<DigitalOB> q) =>
            q.Where(d => d.EntryType == "Incident"
                && !InternalIncidentTypes.Contains(d.IncidentType)
                && (d.ResolvedBy == null || d.ResolvedBy != "System")
                && (d.GuardId == null || d.GuardId != "System"));

        public static string Eat(DateTime? utc, string fmt = "d MMM HH:mm") =>
            utc.HasValue ? KenyaTime.ToEat(utc.Value).ToString(fmt, CultureInfo.InvariantCulture) : "";

        /// <summary>Short EAT label for a property card, e.g. "Today 07:42 EAT" or "Missed · 08:00 EAT".</summary>
        public static (string Label, bool Warn) LastPatrolLabel(DateTime? finishedUtc, DateTime? scheduledUtc, string? status)
        {
            var when = finishedUtc ?? scheduledUtc;
            if (!when.HasValue) return ("None yet", false);
            var eat = KenyaTime.ToEat(when.Value);
            var today = KenyaTime.Today();
            var clock = eat.ToString("HH:mm", CultureInfo.InvariantCulture);
            var whenText = eat.Date == today ? "Today " + clock + " EAT"
                : eat.Date == today.AddDays(-1) ? "Yesterday " + clock + " EAT"
                : eat.ToString("d MMM HH:mm", CultureInfo.InvariantCulture) + " EAT";
            if (string.Equals(status, PatrolService.Missed, StringComparison.OrdinalIgnoreCase)
                || string.Equals(status, PatrolService.Abandoned, StringComparison.OrdinalIgnoreCase))
                return ("Missed · " + clock + " EAT", true);
            if (string.Equals(status, PatrolService.Incomplete, StringComparison.OrdinalIgnoreCase))
                return ("Incomplete · " + whenText, true);
            return (whenText, false);
        }

        /// <summary>Complaint history for the client: raised, every status change and every note (audit log), newest last.</summary>
        public static List<ClientTimelineItem> Timeline(ClientComplaints c, IEnumerable<AuditLog> logs, string company)
        {
            var list = new List<ClientTimelineItem> { new(c.CreatedAt, "Complaint raised", null) };
            foreach (var a in logs.OrderBy(x => x.Timestamp))
            {
                var d = a.Detail ?? "";
                var close = d.IndexOf(']');
                var rest = close >= 0 ? d[(close + 1)..].Trim() : d;
                string? note = null;
                var ni = rest.IndexOf("Note: ", StringComparison.Ordinal);
                if (ni >= 0) note = rest[(ni + 6)..].Trim();
                if (a.Action == "Client Complaint Status Changed")
                {
                    var arrow = rest.IndexOf(" at ", StringComparison.Ordinal);
                    var change = arrow > 0 ? rest[..arrow] : rest;
                    change = change.Replace("->", "to");
                    list.Add(new(a.Timestamp, "Status changed: " + change, note));
                }
                else if (a.Action == "Client Complaint Note Added")
                    list.Add(new(a.Timestamp, "Operations note", note));
            }
            return list;
        }
    }
}
