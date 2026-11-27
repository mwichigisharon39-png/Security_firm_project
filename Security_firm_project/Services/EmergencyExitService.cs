using System.Net;
using System.Security.Claims;
using Microsoft.EntityFrameworkCore;
using Security_firm_project.Data;
using Security_firm_project.Models;

namespace Security_firm_project.Services
{
    /// <summary>Scoping, lookup and notification helpers for guard emergency exit requests.</summary>
    public static class EmergencyExitService
    {
        public const string NotifType = "EmergencyExit";
        public const string ReliefNotifType = "EmergencyCover";
        public const string ReviewLink = "/EmergencyExits/Review";
        public const string GuardLink = "/Guard/EmergencyExit";

        /// <summary>UTC (Attendance basis) to Kenya wall-clock for display.</summary>
        public static DateTime ToEat(DateTime utc) => DateTime.SpecifyKind(utc, DateTimeKind.Unspecified).AddHours(3);
        public static string Eat(DateTime? utc, string fmt = "dd MMM HH:mm") => utc.HasValue ? ToEat(utc.Value).ToString(fmt) + " EAT" : "-";

        public static int OrgId(ClaimsPrincipal u) => int.TryParse(u.FindFirst("OrganizationId")?.Value, out var o) ? o : -1;

        private static string NameKey(ClaimsPrincipal u) => (u.FindFirstValue(ClaimTypes.Name) ?? u.Identity?.Name ?? "").Trim().ToLower();

        public static User? FindSupervisor(Security_firm_projectContext db, ClaimsPrincipal u)
        {
            var nm = NameKey(u);
            if (nm.Length == 0) return null;
            return db.Users.FirstOrDefault(x => x.Role == "Supervisor" &&
                ((x.Email != null && x.Email.ToLower() == nm) || (x.Username != null && x.Username.ToLower() == nm)));
        }

        /// <summary>Properties a supervisor covers: properties in their zones plus properties they are directly assigned to.</summary>
        public static List<int> SupervisorPropertyIds(Security_firm_projectContext db, User sup)
        {
            var zoneIds = db.SupervisorZones.Where(sz => sz.UserId == sup.Id).Select(sz => sz.ZoneId).ToList();
            var linked = PropertySupervisorLinks.PropertyIds(db, sup.Id); // main + covering
            return db.Properties.Where(s => s.OrganizationId == sup.OrganizationId &&
                    ((s.ZoneId.HasValue && zoneIds.Contains(s.ZoneId.Value)) || s.SupervisorUserId == sup.Id || linked.Contains(s.Id)))
                .Select(s => s.Id).ToList();
        }

        /// <summary>Null = admin (whole organization); otherwise the supervisor's property ids (empty = sees nothing).</summary>
        public static List<int>? ScopePropertyIds(Security_firm_projectContext db, ClaimsPrincipal u)
        {
            if (u.IsInRole("Admin") || u.IsInRole("OpsAdmin")) return null;
            var sup = u.IsInRole("Supervisor") ? FindSupervisor(db, u) : null;
            // NAN-27: narrowed to the property chosen in the supervisor's "Viewing" switcher (page list and nav badges).
            return sup == null ? new List<int>() : SupervisorView.FilterIds(SupervisorPropertyIds(db, sup), u);
        }

        public static IQueryable<EmergencyExitRequest> InScope(IQueryable<EmergencyExitRequest> q, int orgId, List<int>? propertyIds) =>
            propertyIds == null ? q.Where(r => r.OrganizationId == orgId)
                            : q.Where(r => r.OrganizationId == orgId && r.PropertyId != null && propertyIds.Contains(r.PropertyId.Value));

        public static List<User> SupervisorsForProperty(Security_firm_projectContext db, Property property)
        {
            var zoneSupIds = property.ZoneId.HasValue
                ? db.SupervisorZones.Where(sz => sz.ZoneId == property.ZoneId.Value).Select(sz => sz.UserId).ToList() : new List<int>();
            var linkedSupIds = PropertySupervisorLinks.SupervisorIds(db, property.Id); // main + covering
            return db.Users.Where(u => u.Role == "Supervisor" && u.OrganizationId == property.OrganizationId &&
                    (zoneSupIds.Contains(u.Id) || u.Id == property.SupervisorUserId || linkedSupIds.Contains(u.Id))).ToList();
        }

        /// <summary>Lower-cased identifiers a guard's Attendance.GuardId may carry.</summary>
        public static List<string> GuardKeys(User g)
        {
            var keys = new List<string> { GuardIdentity.CanonicalId(g).ToLower() };
            if (!string.IsNullOrWhiteSpace(g.Username)) keys.Add(g.Username.Trim().ToLower());
            if (!string.IsNullOrWhiteSpace(g.Email)) { keys.Add(g.Email.Trim().ToLower()); keys.Add(g.Email.Trim().ToLower().Split('@')[0]); }
            return keys.Distinct().ToList();
        }

        public static Task<Attendance?> OpenCheckInAsync(Security_firm_projectContext db, List<string> keys) =>
            db.Attendance.Include(a => a.Property)
                .Where(a => a.CheckOutTimestamp == null && keys.Contains(a.GuardId.ToLower()))
                .OrderByDescending(a => a.Timestamp).FirstOrDefaultAsync();

        public static string Trunc(string? s, int max) { s ??= ""; return s.Length <= max ? s : s[..(max - 3)] + "..."; } // null-safe (e.g. old OB rows with no description)

        /// <summary>In-app notifications (+ email when configured) for app users. Email failures are logged, never thrown.</summary>
        public static async Task NotifyUsersAsync(Security_firm_projectContext db, IEmailSender email, ILogger logger, int orgId,
            IEnumerable<User> users, string type, string message, string link, bool urgent, string subject, string html)
        {
            var list = users.GroupBy(u => u.Id).Select(g => g.First()).ToList();
            foreach (var u in list)
                db.UserNotifications.Add(new UserNotification { OrganizationId = orgId, UserId = u.Id, Type = type, Message = Trunc(message, 300), Link = link, IsUrgent = urgent });
            await db.SaveChangesAsync();
            await EmailAsync(email, logger, list.Select(u => u.Email), subject, html);
        }

        public static async Task EmailAsync(IEmailSender email, ILogger logger, IEnumerable<string?> addresses, string subject, string html)
        {
            if (!email.IsConfigured) return;
            foreach (var to in addresses.Where(a => !string.IsNullOrWhiteSpace(a) && a!.Contains('@')).Select(a => a!.Trim().ToLower()).Distinct())
            {
                try { await email.SendAsync(to, subject, html); }
                catch (Exception ex) { logger.LogWarning(ex, "Emergency exit email to {To} failed", to); }
            }
        }

        public static string Html(string heading, IEnumerable<(string Label, string? Value)> rows, string? footer = null)
        {
            static string E(string? s) => WebUtility.HtmlEncode(s ?? "");
            var tr = string.Concat(rows.Where(r => !string.IsNullOrWhiteSpace(r.Value)).Select(r =>
                $"<tr><td style=\"padding:4px 12px 4px 0;color:#555\"><b>{E(r.Label)}</b></td><td style=\"padding:4px 0\">{E(r.Value)}</td></tr>"));
            return $"<div style=\"font-family:Segoe UI,Arial,sans-serif;font-size:14px;color:#222\"><p><b>{E(heading)}</b></p><table style=\"border-collapse:collapse\">{tr}</table>"
                 + (footer == null ? "" : $"<p style=\"color:#777;font-size:12px\">{E(footer)}</p>") + "</div>";
        }

        public static void Audit(Security_firm_projectContext db, string actor, string action, string detail, string status = "Success") =>
            db.AuditLogs.Add(new AuditLog { Actor = Trunc(actor, 256), Category = "Emergency Exit", Action = action, Detail = detail, Status = status, Timestamp = DateTime.UtcNow });

        public static string Duration(TimeSpan? t) => t == null ? "" :
            t.Value.TotalMinutes < 60 ? $"{(int)Math.Round(t.Value.TotalMinutes)} min" : $"{(int)t.Value.TotalHours} h {t.Value.Minutes} min";

        /// <summary>
        /// Called after a guard checks in: links the check-in to approved requests where this guard is the replacement,
        /// not yet checked in, at the same property, and assigned before this check-in. Check-ins elsewhere are ignored.
        /// </summary>
        public static async Task OnGuardCheckedInAsync(Security_firm_projectContext db, IEmailSender email, ILogger logger, User guard, Attendance att)
        {
            if (att.PropertyId == null) return;
            var gid = GuardIdentity.CanonicalId(guard);
            var reqs = await db.EmergencyExitRequests.IgnoreQueryFilters().Include(r => r.Property)
                .Where(r => r.Status == "Approved" && r.ReliefCheckedInAt == null && r.PropertyId == att.PropertyId
                    && (r.ReliefGuardUserId == guard.Id || r.ReliefGuardId == gid) && r.ReliefAssignedAt <= att.Timestamp)
                .ToListAsync();
            foreach (var r in reqs) await LinkReliefCheckInAsync(db, email, logger, r, att, gid);
        }

        /// <summary>Records the replacement's check-in on the request, adds a Digital OB entry, audits and notifies the approver and admins.</summary>
        public static async Task LinkReliefCheckInAsync(Security_firm_projectContext db, IEmailSender email, ILogger logger, EmergencyExitRequest r, Attendance att, string actor)
        {
            var at = att.Timestamp;
            var rows = await db.EmergencyExitRequests.IgnoreQueryFilters()
                .Where(x => x.Id == r.Id && x.ReliefCheckedInAt == null && x.ReliefGuardId == r.ReliefGuardId)
                .ExecuteUpdateAsync(u => u.SetProperty(x => x.ReliefCheckedInAt, at).SetProperty(x => x.ReliefAttendanceId, att.Id));
            if (rows == 0) return;
            r.ReliefCheckedInAt = at; r.ReliefAttendanceId = att.Id;
            var property = r.Property?.Name ?? "property";
            var ttc = Duration(r.TimeToCover);
            var msg = $"Replacement {r.ReliefGuardId} checked in at {property} at {Eat(at, "HH:mm")} covering for {r.GuardId}{(ttc.Length > 0 ? $" (time to cover {ttc})" : "")}.";
            if (r.PropertyId.HasValue)
                db.DigitalOB.Add(new DigitalOB
                {
                    GuardId = r.ReliefGuardId!, PropertyId = r.PropertyId.Value, IncidentType = "Emergency Exit", EntryType = "Incident", Priority = "Low",
                    Shift = att.Shift, Timestamp = DateTime.UtcNow, Status = "Resolved", ResolvedAt = DateTime.UtcNow,
                    Description = Trunc($"Emergency cover: {msg} Assigned at {Eat(r.ReliefAssignedAt, "HH:mm")} by {r.ReliefAssignedBy}. Related to the emergency exit request from {r.GuardId}" +
                        (r.DigitalOBId.HasValue ? " and its exit OB entry." : "."), 1000),
                    ResolutionNotes = $"Replacement check-in for the emergency exit request from {r.GuardId} ({Eat(att.Timestamp)})."
                });
            Audit(db, actor, "Emergency Cover Checked In", $"Leaving guard: {r.GuardId} | Replacement: {r.ReliefGuardId} | Property: {property} | Check-in: {Eat(at)}{(ttc.Length > 0 ? $" | Time to cover: {ttc}" : "")}");
            db.AdminNotifications.Add(new AdminNotification { OrganizationId = r.OrganizationId, Type = "EmergencyCover", Message = Trunc(msg, 300), Link = $"{ReviewLink}#hist-{r.Id}", CreatedBy = Trunc(actor, 120) });
            await db.SaveChangesAsync();

            try
            {
                var key = (r.ReviewedBy ?? "").Trim().ToLower();
                var approver = key.Length == 0 ? null : await db.Users.IgnoreQueryFilters().FirstOrDefaultAsync(u => u.OrganizationId == r.OrganizationId &&
                    ((u.Email != null && u.Email.ToLower() == key) || (u.Username != null && u.Username.ToLower() == key)));
                var html = Html("Replacement guard has checked in", new (string, string?)[]
                {
                    ("Property", property), ("Replacement", r.ReliefGuardId), ("Covering for", r.GuardId), ("Assigned", $"{Eat(r.ReliefAssignedAt)} by {r.ReliefAssignedBy}"),
                    ("Checked in", Eat(at)), ("Time to cover", ttc)
                });
                if (approver != null && approver.Role != "Admin")
                    await NotifyUsersAsync(db, email, logger, r.OrganizationId, new[] { approver }, NotifType, msg, $"{ReviewLink}#hist-{r.Id}", false, $"Cover in place at {property}", html);
                var adminEmails = await db.Users.IgnoreQueryFilters().Where(u => u.Role == "Admin" && u.OrganizationId == r.OrganizationId && u.Email != null).Select(u => u.Email).ToListAsync();
                if (approver?.Role == "Admin") adminEmails.Add(approver.Email);
                await EmailAsync(email, logger, adminEmails, $"Cover in place at {property}", html);
            }
            catch (Exception ex) { logger.LogWarning(ex, "Cover check-in notifications for request {Id} failed", r.Id); }
        }

        /// <summary>Nav badge: Admin/Supervisor = pending + approved needing cover in scope; Guard = unread emergency notifications.</summary>
        public static (int Count, bool Urgent) NavBadge(Security_firm_projectContext db, ClaimsPrincipal u)
        {
            try
            {
                var org = OrgId(u);
                if (org <= 0) return (0, false);
                if (u.IsInRole("Admin") || u.IsInRole("Supervisor"))
                {
                    var q = InScope(db.EmergencyExitRequests, org, ScopePropertyIds(db, u))
                        .Where(r => r.Status == "Pending" || (r.Status == "Approved" && r.ReliefGuardId == null));
                    var count = q.Count();
                    var urgent = count > 0 && q.Any(r => r.Status == "Pending" && (r.NeedsMedicalHelp || r.Type == "Injury" || r.Type == "Medical"));
                    return (count, urgent);
                }
                if (u.IsInRole("Guard"))
                {
                    var g = GuardIdentity.FindGuardAsync(db, u.FindFirstValue(ClaimTypes.Name) ?? u.Identity?.Name).GetAwaiter().GetResult();
                    if (g == null) return (0, false);
                    var q = db.UserNotifications.Where(n => n.UserId == g.Id && n.ReadAt == null && (n.Type == NotifType || n.Type == ReliefNotifType));
                    var c = q.Count();
                    return (c, c > 0 && q.Any(n => n.IsUrgent));
                }
            }
            catch { /* e.g. table not migrated yet */ }
            return (0, false);
        }
    }
}
