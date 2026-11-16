using System.Net;
using System.Security.Claims;
using Microsoft.EntityFrameworkCore;
using Security_firm_project.Data;
using Security_firm_project.Models;

namespace Security_firm_project.Services
{
    /// <summary>
    /// Messages & Warnings: admin sends to a guard; supervisors covering the guard's assigned site (zone or direct site
    /// assignment) automatically get a copy. Messages are immutable; follow-ups go in the thread.
    /// </summary>
    public static class GuardMessaging
    {
        public const string General = "General notice", Verbal = "Verbal warning", Written = "Written warning", Final = "Final warning", Commendation = "Commendation";
        public static readonly string[] Types = { General, Verbal, Written, Final, Commendation };
        public static readonly string[] WarningTypes = { Verbal, Written, Final };
        public const string NotifType = "GuardMessage";
        public const string NoSupervisor = "No supervisor copied";

        public static bool IsWarning(string? t) => WarningTypes.Contains(t);
        public const string ToGuard = "Guard", ToSupervisor = "Supervisor";
        /// <summary>Access roles: "Admin", "Guard" (guard recipient), "SupervisorRecipient" (supervisor recipient), "Supervisor" (CC copy).</summary>
        public static bool IsRecipient(string role) => role is "Guard" or "SupervisorRecipient";
        public static string AuthorRoleOf(string role) => role == "SupervisorRecipient" ? "Supervisor" : role;
        public static string ThreadLink(int id) => $"/Messages/Thread?id={id}";

        public static string Badge(string t) => t switch
        {
            Final => "bg-danger", Written => "bg-warning text-dark", Verbal => "bg-info text-dark", Commendation => "bg-success", _ => "bg-secondary"
        };

        public static void Audit(Security_firm_projectContext db, string actor, string action, string detail, string status = "Success") =>
            db.AuditLogs.Add(new AuditLog { Actor = EmergencyExitService.Trunc(actor, 256), Category = "Guard Messages", Action = action, Detail = detail, Status = status, Timestamp = DateTime.UtcNow });

        /// <summary>The signed-in app user (any role) in their org.</summary>
        public static async Task<User?> CurrentUserAsync(Security_firm_projectContext db, ClaimsPrincipal u)
        {
            if (u.IsInRole("Guard")) return await GuardIdentity.FindGuardAsync(db, u.FindFirstValue(ClaimTypes.Name) ?? u.Identity?.Name);
            var org = EmergencyExitService.OrgId(u);
            var n = (u.FindFirstValue(ClaimTypes.Name) ?? u.Identity?.Name ?? "").Trim().ToLower();
            if (n.Length == 0) return null;
            return await db.Users.FirstOrDefaultAsync(x => x.OrganizationId == org &&
                ((x.Email != null && x.Email.ToLower() == n) || (x.Username != null && x.Username.ToLower() == n)));
        }

        public static string DisplayName(User u) => !string.IsNullOrWhiteSpace(u.Username) ? u.Username! : (u.Email ?? $"user #{u.Id}");

        /// <summary>Site the guard is assigned to (by name, same org).</summary>
        public static Task<Site?> GuardSiteAsync(Security_firm_projectContext db, User guard) =>
            string.IsNullOrWhiteSpace(guard.AssignedSite) ? Task.FromResult<Site?>(null)
                : db.Site.FirstOrDefaultAsync(s => s.OrganizationId == guard.OrganizationId && s.Name.ToLower() == guard.AssignedSite.Trim().ToLower());

        /// <summary>Who can open a message: admins of the org, the guard, CC'd supervisors.</summary>
        public static async Task<(bool Ok, string Role, User? Me)> AccessAsync(Security_firm_projectContext db, ClaimsPrincipal u, GuardMessage m)
        {
            var org = EmergencyExitService.OrgId(u);
            if (m.OrganizationId != org) return (false, "", null);
            var me = await CurrentUserAsync(db, u);
            if (u.IsInRole("Admin")) return (true, "Admin", me);
            if (me == null) return (false, "", null);
            if (u.IsInRole("Guard") && m.RecipientRole == ToGuard && me.Id == m.GuardUserId) return (true, "Guard", me);
            if (u.IsInRole("Supervisor") && m.RecipientRole == ToSupervisor && me.Id == m.GuardUserId) return (true, "SupervisorRecipient", me);
            if (u.IsInRole("Supervisor") && await db.GuardMessageCopies.AnyAsync(c => c.GuardMessageId == m.Id && c.SupervisorUserId == me.Id)) return (true, "Supervisor", me);
            return (false, "", me);
        }

        /// <summary>In-app only (bell/badges). This feature never sends email.</summary>
        private static async Task NotifyInAppAsync(Security_firm_projectContext db, int orgId, IEnumerable<User> users, string message, string link, bool urgent)
        {
            foreach (var u in users.GroupBy(x => x.Id).Select(g => g.First()))
                db.UserNotifications.Add(new UserNotification { OrganizationId = orgId, UserId = u.Id, Type = NotifType, Message = EmergencyExitService.Trunc(message, 300), Link = link, IsUrgent = urgent });
            await db.SaveChangesAsync();
        }

        /// <summary>Send one message (+ CC copies, notifications, audit). Caller has validated the sender is an admin of the guard's org.</summary>
        public static async Task<GuardMessage> SendAsync(Security_firm_projectContext db, ILogger logger, User? sender, string senderName,
            User guard, string type, string subject, string body, int? obId, DateTime? attendanceDate, string? bulkKey)
        {
            var org = guard.OrganizationId ?? 0;
            var site = await GuardSiteAsync(db, guard);
            var sups = site == null ? new List<User>() : EmergencyExitService.SupervisorsForSite(db, site);
            var m = new GuardMessage
            {
                OrganizationId = org, GuardUserId = guard.Id, GuardName = EmergencyExitService.Trunc(GuardIdentity.CanonicalId(guard), 120),
                SenderUserId = sender?.Id, SenderName = EmergencyExitService.Trunc(senderName, 120), Type = type,
                Subject = EmergencyExitService.Trunc(subject, 200), Body = EmergencyExitService.Trunc(body, 4000),
                DigitalOBId = obId, AttendanceDate = attendanceDate?.Date, BulkKey = bulkKey, SentAt = DateTime.UtcNow,
                CcNote = sups.Count == 0 ? (site == null ? $"{NoSupervisor} (guard has no assigned site)" : $"{NoSupervisor} ({site.Name} has no covering supervisor)") : null
            };
            foreach (var s in sups)
                m.Copies.Add(new GuardMessageCopy { OrganizationId = org, SupervisorUserId = s.Id, SupervisorName = EmergencyExitService.Trunc(DisplayName(s), 120) });
            db.GuardMessages.Add(m);
            Audit(db, senderName, "Send guard message", $"{type} '{m.Subject}' to {m.GuardName}{(bulkKey != null ? $" (bulk {bulkKey})" : "")}; CC: {(sups.Count == 0 ? m.CcNote : string.Join(", ", sups.Select(DisplayName)))}");
            await db.SaveChangesAsync();
            return await NotifyNewAsync(db, logger, m, guard, sups);
        }

        /// <summary>Admin -> supervisor message: no CC; same types, immutable, thread, acknowledgement.</summary>
        public static async Task<GuardMessage> SendToSupervisorAsync(Security_firm_projectContext db, ILogger logger, User? sender, string senderName,
            User sup, string type, string subject, string body, int? obId, string? bulkKey)
        {
            var org = sup.OrganizationId ?? 0;
            var m = new GuardMessage
            {
                OrganizationId = org, GuardUserId = sup.Id, RecipientRole = ToSupervisor, GuardName = EmergencyExitService.Trunc(DisplayName(sup), 120),
                SenderUserId = sender?.Id, SenderName = EmergencyExitService.Trunc(senderName, 120), Type = type,
                Subject = EmergencyExitService.Trunc(subject, 200), Body = EmergencyExitService.Trunc(body, 4000),
                DigitalOBId = obId, BulkKey = bulkKey, SentAt = DateTime.UtcNow
            };
            db.GuardMessages.Add(m);
            Audit(db, senderName, "Send supervisor message", $"{type} '{m.Subject}' to supervisor {m.GuardName}{(bulkKey != null ? $" (bulk {bulkKey})" : "")}");
            await db.SaveChangesAsync();
            return await NotifyNewAsync(db, logger, m, sup, new List<User>());
        }

        private static async Task<GuardMessage> NotifyNewAsync(Security_firm_projectContext db, ILogger logger, GuardMessage m, User recipient, List<User> sups)
        {
            var org = m.OrganizationId; var type = m.Type;
            var guard = recipient;
            try
            {
                var warn = IsWarning(type);
                await NotifyInAppAsync(db, org, new[] { guard }, $"{type}: {m.Subject}{(warn ? " - please read and acknowledge" : "")}", ThreadLink(m.Id), warn || type == Final);
                if (sups.Count > 0)
                    await NotifyInAppAsync(db, org, sups, $"Copy: {type} to {m.GuardName}: {m.Subject}", ThreadLink(m.Id), false);
            }
            catch (Exception ex) { logger.LogWarning(ex, "Guard message {Id} notifications failed", m.Id); }
            return m;
        }

        private static async Task NotifyAdminAsync(Security_firm_projectContext db, ILogger logger, GuardMessage m, string message, string subject, string? extra)
        {
            // Admin bell no longer carries message events (replies/acks/appeals).
            await Task.CompletedTask;
        }

        /// <summary>Thread notifications to the other parties (guard, CC'd supervisors, admin) except the author.</summary>
        private static async Task NotifyThreadAsync(Security_firm_projectContext db, ILogger logger, GuardMessage m, User? author, string role, string text)
        {
            var users = new List<User>();
            if (!IsRecipient(role)) { var g = await db.Users.FirstOrDefaultAsync(u => u.Id == m.GuardUserId); if (g != null) users.Add(g); }
            var supIds = await db.GuardMessageCopies.Where(c => c.GuardMessageId == m.Id).Select(c => c.SupervisorUserId).ToListAsync();
            users.AddRange(await db.Users.Where(u => supIds.Contains(u.Id)).ToListAsync());
            users = users.Where(u => author == null || u.Id != author.Id).ToList();
            if (users.Count > 0)
                await NotifyInAppAsync(db, m.OrganizationId, users, $"New reply on '{m.Subject}' ({m.GuardName}) from {(author != null ? DisplayName(author) : role)}", ThreadLink(m.Id), false);
        }

        /// <summary>Guard acknowledges ("I have read this").</summary>
        public static async Task<string?> AcknowledgeAsync(Security_firm_projectContext db, ILogger logger, User guard, GuardMessage m)
        {
            if (m.GuardUserId != guard.Id) return "Not your message.";
            if (m.AcknowledgedAt != null) return "Already acknowledged.";
            var now = DateTime.UtcNow;
            var rows = await db.GuardMessages.Where(x => x.Id == m.Id && x.AcknowledgedAt == null)
                .ExecuteUpdateAsync(s => s.SetProperty(x => x.AcknowledgedAt, now).SetProperty(x => x.ReadAt, x => x.ReadAt ?? now));
            if (rows == 0) return "Already acknowledged.";
            m.AcknowledgedAt = now;
            db.GuardMessageReplies.Add(new GuardMessageReply { OrganizationId = m.OrganizationId, GuardMessageId = m.Id, AuthorUserId = guard.Id, Author = m.GuardName, AuthorRole = m.RecipientRole, Kind = "Acknowledged", Body = "I have read this.", CreatedAt = now });
            Audit(db, m.GuardName, m.RecipientRole == ToSupervisor ? "Acknowledge supervisor message" : "Acknowledge guard message", $"{m.Type} #{m.Id} '{m.Subject}' acknowledged");
            await db.SaveChangesAsync();
            if (IsWarning(m.Type))
            {
                try { await NotifyAdminAsync(db, logger, m, $"{m.GuardName} acknowledged {m.Type.ToLower()} '{m.Subject}'.", $"Acknowledged: {m.Type} to {m.GuardName}", null); }
                catch (Exception ex) { logger.LogWarning(ex, "Ack notification for message {Id} failed", m.Id); }
            }
            return null;
        }

        /// <summary>Thread reply. Guard: Reply or Appeal (appeal stored once as the response); Supervisor: Comment; Admin: FollowUp.</summary>
        public static async Task<string?> ReplyAsync(Security_firm_projectContext db, ILogger logger, User? author, string authorName, string role, GuardMessage m, string? body, bool appeal)
        {
            body = (body ?? "").Trim();
            if (body.Length < 2) return "Write a reply.";
            if (body.Length > 2000) return "Reply must be at most 2000 characters.";
            var kind = IsRecipient(role) ? (appeal && IsWarning(m.Type) ? "Appeal" : "Reply") : role == "Supervisor" ? "Comment" : "FollowUp";
            var now = DateTime.UtcNow;
            if (IsRecipient(role) && m.ResponseText == null)
            {
                // First guard response is recorded on the message itself (response/appeal text + time).
                await db.GuardMessages.Where(x => x.Id == m.Id && x.ResponseText == null)
                    .ExecuteUpdateAsync(s => s.SetProperty(x => x.ResponseText, body).SetProperty(x => x.ResponseAt, now).SetProperty(x => x.ReadAt, x => x.ReadAt ?? now));
                m.ResponseText = body; m.ResponseAt = now;
            }
            db.GuardMessageReplies.Add(new GuardMessageReply { OrganizationId = m.OrganizationId, GuardMessageId = m.Id, AuthorUserId = author?.Id, Author = EmergencyExitService.Trunc(authorName, 120), AuthorRole = AuthorRoleOf(role), Kind = kind, Body = body, CreatedAt = now });
            Audit(db, authorName, kind == "Appeal" ? "Appeal guard warning" : "Reply to guard message", $"{m.Type} #{m.Id} '{m.Subject}' ({m.GuardName}): {EmergencyExitService.Trunc(body, 300)}");
            await db.SaveChangesAsync();
            try
            {
                if (IsRecipient(role))
                    await NotifyAdminAsync(db, logger, m, $"{m.GuardName} {(kind == "Appeal" ? "APPEALED" : "replied to")} {m.Type.ToLower()} '{m.Subject}': {EmergencyExitService.Trunc(body, 150)}",
                        $"{(kind == "Appeal" ? "Appeal" : "Reply")}: {m.Type} to {m.GuardName}", body);
                await NotifyThreadAsync(db, logger, m, author, role, body);
            }
            catch (Exception ex) { logger.LogWarning(ex, "Reply notifications for message {Id} failed", m.Id); }
            return null;
        }

        public sealed record History(Dictionary<string, int> Last90, int Total, bool SuggestFinal, string? Suggestion);

        /// <summary>Counts per type in the last 90 days; >= 2 written warnings => suggestion text (no automatic action).</summary>
        public static async Task<History> HistoryAsync(Security_firm_projectContext db, int orgId, int guardUserId)
        {
            var since = DateTime.UtcNow.AddDays(-90);
            var rows = await db.GuardMessages.Where(m => m.OrganizationId == orgId && m.GuardUserId == guardUserId && m.SentAt >= since)
                .GroupBy(m => m.Type).Select(g => new { g.Key, C = g.Count() }).ToListAsync();
            var d = Types.ToDictionary(t => t, t => rows.FirstOrDefault(r => r.Key == t)?.C ?? 0);
            var total = await db.GuardMessages.CountAsync(m => m.OrganizationId == orgId && m.GuardUserId == guardUserId);
            var suggest = d[Written] >= 2;
            return new History(d, total, suggest, suggest
                ? $"{d[Written]} written warnings in the last 90 days{(d[Final] > 0 ? $" (and {d[Final]} final warning(s))" : "")} - consider whether a final warning is appropriate. Suggestion only."
                : null);
        }

        /// <summary>Unread messages addressed to me (guard or supervisor) + unread reply notifications.</summary>
        public static int MyUnreadCount(Security_firm_projectContext db, User me, string recipientRole) =>
            db.GuardMessages.Count(m => m.GuardUserId == me.Id && m.RecipientRole == recipientRole && m.OrganizationId == me.OrganizationId && m.ReadAt == null)
            + UnreadReplyNotifications(db, me).Count();

        /// <summary>Supervisor "My messages" nav badge.</summary>
        public static int SupervisorMyUnread(Security_firm_projectContext db, ClaimsPrincipal u)
        {
            try
            {
                if (!u.IsInRole("Supervisor") || u.IsInRole("Admin")) return 0;
                var me = CurrentUserAsync(db, u).GetAwaiter().GetResult();
                return me == null ? 0 : MyUnreadCount(db, me, ToSupervisor);
            }
            catch { return 0; }
        }

        /// <summary>JSON payload for the recipient pop-up poll (guard or supervisor).</summary>
        public static async Task<object> UnreadPayloadAsync(Security_firm_projectContext db, User? me, string recipientRole, string listUrl)
        {
            if (me == null) return new { count = 0, mandatory = false, url = listUrl, items = Array.Empty<object>() };
            var msgs = await db.GuardMessages.Where(m => m.GuardUserId == me.Id && m.RecipientRole == recipientRole && m.OrganizationId == me.OrganizationId && m.ReadAt == null)
                .OrderByDescending(m => m.SentAt).Take(20).ToListAsync();
            var replies = await UnreadReplyNotifications(db, me).OrderByDescending(n => n.CreatedAt).Take(20).ToListAsync();
            var items = msgs.Select(m => new { key = "m" + m.Id, type = m.Type, subject = m.Subject, sent = EmergencyExitService.Eat(m.SentAt), at = m.SentAt, url = ThreadLink(m.Id), warning = IsWarning(m.Type), badge = Badge(m.Type) })
                .Concat(replies.Select(n => new { key = "n" + n.Id, type = "Reply", subject = n.Message, sent = EmergencyExitService.Eat(n.CreatedAt), at = n.CreatedAt, url = n.Link ?? listUrl, warning = false, badge = "bg-primary" }))
                .OrderByDescending(x => x.at).ToList();
            return new
            {
                count = items.Count, mandatory = items.Any(i => i.warning), url = items.Count == 1 ? items[0].url : listUrl,
                items = items.Take(5).Select(i => new { i.key, i.type, i.subject, i.sent, i.url, i.warning, i.badge })
            };
        }

        /// <summary>Nav badge: guard = unread messages; supervisor = unread copies.</summary>
        public static int UnreadCount(Security_firm_projectContext db, ClaimsPrincipal u)
        {
            try
            {
                var me = CurrentUserAsync(db, u).GetAwaiter().GetResult();
                if (me == null) return 0;
                if (u.IsInRole("Guard")) return MyUnreadCount(db, me, ToGuard);
                if (u.IsInRole("Supervisor") && !u.IsInRole("Admin")) return db.GuardMessageCopies.Count(c => c.SupervisorUserId == me.Id && c.ReadAt == null);
            }
            catch { }
            return 0;
        }

        /// <summary>Unread in-app "new reply" notifications for a user on threads of messages they have already read.</summary>
        public static IQueryable<UserNotification> UnreadReplyNotifications(Security_firm_projectContext db, User me) =>
            db.UserNotifications.Where(n => n.UserId == me.Id && n.ReadAt == null && n.Type == NotifType && n.Message.StartsWith("New reply"));

        /// <summary>Mark this user's in-app notifications for a thread as read (called when the thread is opened).</summary>
        public static Task MarkThreadNotificationsReadAsync(Security_firm_projectContext db, User me, int messageId)
        {
            var link = ThreadLink(messageId);
            return db.UserNotifications.Where(n => n.UserId == me.Id && n.ReadAt == null && n.Type == NotifType && n.Link == link)
                .ExecuteUpdateAsync(s => s.SetProperty(n => n.ReadAt, DateTime.UtcNow));
        }

        public static string E(string? s) => WebUtility.HtmlEncode(s ?? "");
    }
}
