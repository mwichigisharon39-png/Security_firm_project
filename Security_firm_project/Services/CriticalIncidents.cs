using System.Security.Claims;
using Microsoft.EntityFrameworkCore;
using Security_firm_project.Data;
using Security_firm_project.Models;

namespace Security_firm_project.Services
{
    /// <summary>
    /// Controls for Critical-priority Digital OB incidents (Priority == "Critical"):
    /// only admins resolve or change priority to/from Critical; guards post progress updates (+ "ready for admin review");
    /// supervisors add findings and recommend resolve; new Critical => admin alert, escalated if no admin action within 2h.
    /// Also owns the incident timeline (IncidentUpdate) for all incidents.
    /// </summary>
    public static class CriticalIncidents
    {
        public const string Critical = "Critical";
        public const string NotifType = "CriticalIncident";
        public static readonly string[] Priorities = { "Low", "Medium", "High", "Critical" };
        public static readonly TimeSpan EscalateAfter = TimeSpan.FromHours(2);

        public static bool IsCritical(DigitalOB e) => string.Equals(e.Priority, Critical, StringComparison.OrdinalIgnoreCase);
        public static bool IsCritical(string? p) => string.Equals(p, Critical, StringComparison.OrdinalIgnoreCase);
        public static string DetailLink(int id) => $"/Incidents/Detail?id={id}";

        public static string RoleOf(ClaimsPrincipal u) =>
            u.IsInRole("Admin") || u.IsInRole("OpsAdmin") ? "Admin" : u.IsInRole("Supervisor") ? "Supervisor" : u.IsInRole("Guard") ? "Guard" : "User";

        public static string NameOf(ClaimsPrincipal u) => (u.FindFirstValue(ClaimTypes.Name) ?? u.Identity?.Name ?? "Unknown").Trim();

        /// <summary>Critical incidents can only be resolved by an Admin.</summary>
        public static bool CanResolve(ClaimsPrincipal u, DigitalOB e) => !IsCritical(e) || u.IsInRole("Admin") || u.IsInRole("OpsAdmin");
        public const string OnlyAdminResolves = "Critical incidents can only be resolved by an admin. Post an update or recommend resolve instead.";

        /// <summary>Guard party = assigned guard or the reporter.</summary>
        public static bool IsGuardParty(IncidentVerification.Viewer v, DigitalOB e) =>
            (!string.IsNullOrWhiteSpace(e.AssignedGuardId) && v.Keys.Contains(e.AssignedGuardId.Trim()))
            || (!string.IsNullOrWhiteSpace(e.GuardId) && v.Keys.Contains(e.GuardId.Trim()));

        public static bool IsEscalationDue(DigitalOB e, DateTime nowUtc) =>
            IsCritical(e) && e.Status != "Resolved" && e.CriticalAlertedAt != null && e.CriticalEscalatedAt == null
            && e.AcknowledgedAt == null && (e.LastAdminActionAt == null || e.LastAdminActionAt < e.CriticalAlertedAt)
            && e.CriticalAlertedAt.Value.Add(EscalateAfter) < nowUtc;

        private static async Task<int> OrgOfAsync(Security_firm_projectContext db, DigitalOB e)
        {
            if (e.Property != null) return e.Property.OrganizationId;
            var org = await db.Properties.IgnoreQueryFilters().Where(s => s.Id == e.PropertyId).Select(s => s.OrganizationId).FirstOrDefaultAsync();
            return org;
        }

        /// <summary>Add a timeline entry (caller saves).</summary>
        public static async Task AddTimelineAsync(Security_firm_projectContext db, DigitalOB e, string author, string role, string type, string? note = null, string? photo = null, DateTime? at = null)
        {
            var org = await OrgOfAsync(db, e);
            db.IncidentUpdates.Add(new IncidentUpdate
            {
                OrganizationId = org, DigitalOBId = e.Id, Author = EmergencyExitService.Trunc(string.IsNullOrWhiteSpace(author) ? "System" : author, 120),
                AuthorRole = EmergencyExitService.Trunc(role, 20), Type = type, Note = note == null ? null : EmergencyExitService.Trunc(note, 1000),
                PhotoPath = photo, CreatedAt = at ?? DateTime.UtcNow
            });
            // Guard bell: critical incident updates for the guards involved (verify/reopen/report notify separately).
            if (IsCritical(e) && type is not ("Reported" or "Verified" or "Reopened"))
            {
                foreach (var g in await GuardNotifications.InvolvedGuardsAsync(db, e, author))
                    GuardNotifications.Add(db, g, NotifType,
                        $"Critical {RefLabels.Ob(e)}: {type}{(string.IsNullOrWhiteSpace(note) ? "" : " - " + note)}", GuardNotifications.IncidentLink(e.Id), true);
            }
        }

        /// <summary>Timeline add that never throws (for hooks in existing flows).</summary>
        public static async Task TryTimelineAsync(Security_firm_projectContext db, ILogger? logger, DigitalOB e, string author, string role, string type, string? note = null, string? photo = null)
        {
            try { await AddTimelineAsync(db, e, author, role, type, note, photo); await db.SaveChangesAsync(); }
            catch (Exception ex) { logger?.LogWarning(ex, "Timeline entry {Type} for OB #{Id} failed", type, e.Id); }
        }

        public static void Audit(Security_firm_projectContext db, string actor, string action, string detail, string status = "Success") =>
            db.AuditLogs.Add(new AuditLog { Actor = EmergencyExitService.Trunc(actor, 256), Category = "Incident", Action = action, Detail = detail, Status = status, Timestamp = DateTime.UtcNow });

        private static async Task NotifyAdminsAsync(Security_firm_projectContext db, IEmailSender email, ILogger logger, DigitalOB e, string message, string subject, string heading, string actor, string? extraLabel = null, string? extra = null)
        {
            var org = await OrgOfAsync(db, e);
            if (org <= 0) return;
            var property = e.Property?.Name ?? await db.Properties.IgnoreQueryFilters().Where(s => s.Id == e.PropertyId).Select(s => s.Name).FirstOrDefaultAsync();
            // Admin bell no longer carries critical-incident events (dashboard banner + email remain).
            await db.SaveChangesAsync();
            var admins = await db.Users.IgnoreQueryFilters().Where(u => u.Role == "Admin" && u.OrganizationId == org).Select(u => u.Email).ToListAsync();
            var html = EmergencyExitService.Html(heading, new (string, string?)[]
            {
                ("Incident", $"{RefLabels.Ob(e)} ({e.Priority}) {e.EntryType}"),
                ("Property", property),
                ("Reported", $"{EmergencyExitService.Eat(e.Timestamp)} by {e.GuardId}"),
                ("Description", EmergencyExitService.Trunc(e.Description ?? "", 400)),
                (extraLabel ?? "", extra),
            }, "Open the app: Digital OB > incident timeline.");
            await EmergencyExitService.EmailAsync(email, logger, admins, subject, html);
        }

        /// <summary>
        /// High or Critical: a short urgent bell row for the property's supervisors and the organisation's OpsAdmins.
        /// Involved guards already get CriticalIncident rows from later timeline updates. Do not add those here.
        /// </summary>
        private static async Task AddHighCriticalNoticesAsync(Security_firm_projectContext db, DigitalOB e)
        {
            if (!IsCritical(e) && !string.Equals(e.Priority, "High", StringComparison.OrdinalIgnoreCase)) return;
            var org = await OrgOfAsync(db, e);
            if (org <= 0 || e.Id <= 0) return;
            var sups = await IncidentVerification.SupervisorVerifiersAsync(db, e);
            var ops = await db.Users.IgnoreQueryFilters().Where(u => u.Role == "OpsAdmin" && u.OrganizationId == org).ToListAsync();
            var where = string.IsNullOrWhiteSpace(e.Property?.Name) ? "" : $" at {e.Property.Name}";
            var msg = EmergencyExitService.Trunc($"{e.Priority} priority {RefLabels.Ob(e)} was reported.", 300);
            var link = DetailLink(e.Id);
            foreach (var u in sups.Concat(ops).GroupBy(x => x.Id).Select(g => g.First()))
            {
                if (u.Role == "Guard") continue;
                if (db.UserNotifications.Local.Any(n => n.UserId == u.Id && n.Type == NotifType && n.Link == link && n.Id == 0)) continue;
                db.UserNotifications.Add(new UserNotification
                {
                    OrganizationId = org, UserId = u.Id, Type = NotifType, Message = msg, Link = link, IsUrgent = true
                });
            }
        }

        /// <summary>After a new incident is saved: "Reported" timeline entry; Critical => immediate admin bell + email and start the 2h escalation clock. Never throws.</summary>
        public static async Task OnCreatedAsync(Security_firm_projectContext db, IEmailSender email, ILogger logger, DigitalOB e, ClaimsPrincipal u)
        {
            try
            {
                var actor = NameOf(u); var role = RoleOf(u);
                await AddTimelineAsync(db, e, actor, role, "Reported", $"{e.Priority} {e.EntryType} / {e.IncidentType}: {e.Description}", null, e.Timestamp);
                if (IsCritical(e))
                {
                    var now = DateTime.UtcNow;
                    e.CriticalAlertedAt = now;
                    if (role == "Admin") e.LastAdminActionAt = now;
                    Audit(db, actor, "Critical incident reported", $"{RefLabels.Ob(e)} reported as Critical by {actor} ({role})");
                }
                if (string.Equals(e.EntryType, "Complaint", StringComparison.OrdinalIgnoreCase))
                {
                    var org = e.Property?.OrganizationId
                        ?? await db.Properties.IgnoreQueryFilters().Where(p => p.Id == e.PropertyId).Select(p => (int?)p.OrganizationId).FirstOrDefaultAsync();
                    if (org is int oid && oid > 0)
                    {
                        db.AdminNotifications.Add(new AdminNotification
                        {
                            OrganizationId = oid,
                            Type = "ClientComplaint",
                            Message = EmergencyExitService.Trunc($"New complaint {RefLabels.Ob(e)}: {e.IncidentType}", 300),
                            Link = "/Ops/Complaints",
                            CreatedBy = EmergencyExitService.Trunc(actor, 120),
                            CreatedAt = DateTime.UtcNow
                        });
                    }
                }
                await AddHighCriticalNoticesAsync(db, e);
                await db.SaveChangesAsync();
                if (IsCritical(e))
                    await NotifyAdminsAsync(db, email, logger, e, $"CRITICAL incident {RefLabels.Ob(e)} reported by {actor}: {e.Description}",
                        $"CRITICAL incident {RefLabels.Ob(e)} reported", "A Critical incident was reported - admin action needed within 2 hours", actor);
            }
            catch (Exception ex) { logger.LogWarning(ex, "Create hooks for OB #{Id} failed", e.Id); }
        }

        /// <summary>Lazy check: Critical incidents with no admin action within 2h of the alert are marked Escalated and admins notified once.</summary>
        public static async Task CheckEscalationsAsync(Security_firm_projectContext db, IEmailSender email, ILogger logger, int orgId)
        {
            if (orgId <= 0) return;
            try
            {
                var now = DateTime.UtcNow;
                var cutoff = now - EscalateAfter;
                var due = await db.DigitalOB.Include(o => o.Property)
                    .Where(o => o.Property != null && o.Property.OrganizationId == orgId && o.Priority == Critical && o.Status != "Resolved"
                             && o.CriticalAlertedAt != null && o.CriticalAlertedAt < cutoff && o.CriticalEscalatedAt == null && o.AcknowledgedAt == null)
                    .Take(50).ToListAsync();
                foreach (var e in due.Where(x => IsEscalationDue(x, now)))
                {
                    var rows = await db.DigitalOB.Where(o => o.Id == e.Id && o.CriticalEscalatedAt == null)
                        .ExecuteUpdateAsync(s => s.SetProperty(o => o.CriticalEscalatedAt, now));
                    if (rows == 0) continue;
                    e.CriticalEscalatedAt = now;
                    await AddTimelineAsync(db, e, "System", "System", "Escalated", $"No admin action within {EscalateAfter.TotalHours:0} hours of the Critical alert.");
                    Audit(db, "System", "Critical incident escalated", $"{RefLabels.Ob(e)}: no admin acknowledge/update/assign within {EscalateAfter.TotalHours:0}h", "Warning");
                    await db.SaveChangesAsync();
                    await NotifyAdminsAsync(db, email, logger, e, $"ESCALATED: Critical {RefLabels.Ob(e)} has had no admin action for {EscalateAfter.TotalHours:0} hours.",
                        $"ESCALATED: Critical incident {RefLabels.Ob(e)} unattended", "A Critical incident has had no admin action for 2 hours", "System");
                }
            }
            catch (Exception ex) { logger.LogWarning(ex, "Critical escalation check failed for org {Org}", orgId); }
        }

        /// <summary>Record an admin action on a tracked entity (stops the escalation clock).</summary>
        public static void AdminActed(ClaimsPrincipal u, DigitalOB e) { if (u.IsInRole("Admin")) e.LastAdminActionAt = DateTime.UtcNow; }

        public static async Task<string?> AcknowledgeAsync(Security_firm_projectContext db, ClaimsPrincipal u, DigitalOB e)
        {
            if (!u.IsInRole("Admin")) return "Only admins can acknowledge.";
            if (e.AcknowledgedAt != null) return $"{RefLabels.Ob(e)} was already acknowledged by {e.AcknowledgedBy}.";
            var me = NameOf(u); var now = DateTime.UtcNow;
            e.AcknowledgedBy = EmergencyExitService.Trunc(me, 120); e.AcknowledgedAt = now; e.LastAdminActionAt = now;
            await AddTimelineAsync(db, e, me, "Admin", "Acknowledged");
            Audit(db, me, "Acknowledge incident", $"{RefLabels.Ob(e)} ({e.Priority}) acknowledged");
            await db.SaveChangesAsync();
            return null;
        }

        /// <summary>Priority change: only admins may change to or from Critical; every change is audited and timelined.</summary>
        public static async Task<string?> ChangePriorityAsync(Security_firm_projectContext db, IEmailSender email, ILogger logger, ClaimsPrincipal u, DigitalOB e, string? newPriority)
        {
            var me = NameOf(u);
            var np = Priorities.FirstOrDefault(p => string.Equals(p, (newPriority ?? "").Trim(), StringComparison.OrdinalIgnoreCase));
            if (np == null) return "Pick a valid priority.";
            if (string.Equals(np, e.Priority, StringComparison.OrdinalIgnoreCase)) return $"{RefLabels.Ob(e)} is already {np}.";
            if ((IsCritical(np) || IsCritical(e)) && !u.IsInRole("Admin"))
            {
                Audit(db, me, "Change incident priority", $"Denied: {RefLabels.Ob(e)} {e.Priority} -> {np} (only admins change to/from Critical)", "Failed");
                await db.SaveChangesAsync();
                return "Only admins can change priority to or from Critical.";
            }
            if (!u.IsInRole("Admin")) return "Only admins can change incident priority here.";
            if (e.Status == "Resolved") return "Reopen the incident before changing its priority.";
            var old = e.Priority; var now = DateTime.UtcNow;
            e.Priority = np; e.LastAdminActionAt = now;
            var toCritical = IsCritical(np);
            if (toCritical) { e.CriticalAlertedAt = now; e.CriticalEscalatedAt = null; }
            await AddTimelineAsync(db, e, me, "Admin", "PriorityChange", $"{old} -> {np}");
            Audit(db, me, "Change incident priority", $"{RefLabels.Ob(e)}: {old} -> {np}");
            await db.SaveChangesAsync();
            if (toCritical)
                await NotifyAdminsAsync(db, email, logger, e, $"{RefLabels.Ob(e)} raised to CRITICAL by {me}.", $"CRITICAL incident {RefLabels.Ob(e)} (priority raised)", "An incident was raised to Critical", me);
            return null;
        }

        /// <summary>Progress update (guard party, supervisor in scope or admin). Guards may flag "ready for admin review" (notifies admins).</summary>
        public static async Task<string?> PostUpdateAsync(Security_firm_projectContext db, IEmailSender email, ILogger logger, ClaimsPrincipal u,
            IncidentVerification.Viewer v, DigitalOB e, string? note, string? photo, bool readyForReview)
        {
            var me = NameOf(u); var role = RoleOf(u);
            var allowed = role switch
            {
                "Admin" => IncidentVerification.InScope(v, e),
                "Supervisor" => IncidentVerification.InScope(v, e),
                "Guard" => IsGuardParty(v, e),
                _ => false
            };
            if (!allowed) { Audit(db, me, "Post incident update", $"Denied: {RefLabels.Ob(e)} not in scope of {me}", "Failed"); await db.SaveChangesAsync(); return "You can't post updates on this incident."; }
            if (e.Status == "Resolved") return "This incident is resolved; updates are closed.";
            note = (note ?? "").Trim();
            if (note.Length < 3) return "Write a short update (at least 3 characters).";
            if (note.Length > 1000) return "Update must be at most 1000 characters.";
            var ready = readyForReview && role == "Guard" && IsCritical(e);
            await AddTimelineAsync(db, e, me, role, role == "Supervisor" ? "Finding" : "Update", note, photo);
            if (ready)
            {
                e.ReadyForReviewBy = EmergencyExitService.Trunc(me, 120); e.ReadyForReviewAt = DateTime.UtcNow;
                await AddTimelineAsync(db, e, me, role, "ReadyForReview", "Marked ready for admin review.");
            }
            if (role == "Admin") e.LastAdminActionAt = DateTime.UtcNow;
            Audit(db, me, ready ? "Incident ready for admin review" : "Post incident update", $"{RefLabels.Ob(e)} ({e.Priority}): {EmergencyExitService.Trunc(note, 300)}{(photo != null ? " (photo)" : "")}");
            await db.SaveChangesAsync();
            if (ready)
                await NotifyAdminsAsync(db, email, logger, e, $"Critical {RefLabels.Ob(e)} marked READY FOR ADMIN REVIEW by guard {me}: {note}",
                    $"Critical incident {RefLabels.Ob(e)} ready for admin review", "A guard marked a Critical incident ready for admin review", me, "Guard update", note + (photo != null ? " (photo attached - view in the app)" : ""));
            return null;
        }

        /// <summary>Supervisor in scope recommends resolving (note required) -> admins notified. Cannot close.</summary>
        public static async Task<string?> RecommendResolveAsync(Security_firm_projectContext db, IEmailSender email, ILogger logger, ClaimsPrincipal u,
            IncidentVerification.Viewer v, DigitalOB e, string? note)
        {
            var me = NameOf(u);
            if (!u.IsInRole("Supervisor") || u.IsInRole("Admin") || !IncidentVerification.InScope(v, e))
            { Audit(db, me, "Recommend resolve", $"Denied: {RefLabels.Ob(e)}", "Failed"); await db.SaveChangesAsync(); return "Only a supervisor covering this incident can recommend resolving it."; }
            if (e.Status == "Resolved") return "This incident is already resolved.";
            note = (note ?? "").Trim();
            if (note.Length < 5) return "Explain why it can be resolved (at least 5 characters).";
            if (note.Length > 1000) return "Note must be at most 1000 characters.";
            e.RecommendedResolveBy = EmergencyExitService.Trunc(me, 120); e.RecommendedResolveAt = DateTime.UtcNow; e.RecommendedResolveNote = note;
            await AddTimelineAsync(db, e, me, "Supervisor", "Recommend", note);
            Audit(db, me, "Recommend resolve", $"{RefLabels.Ob(e)} ({e.Priority}): {EmergencyExitService.Trunc(note, 300)}");
            await db.SaveChangesAsync();
            await NotifyAdminsAsync(db, email, logger, e, $"Supervisor {me} recommends resolving {RefLabels.Ob(e)} ({e.Priority}): {note}",
                $"Resolve recommended for incident {RefLabels.Ob(e)}", "A supervisor recommends resolving an incident", me, "Recommendation", note);
            return null;
        }
    }
}
