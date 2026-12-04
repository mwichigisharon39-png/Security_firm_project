using System.Net;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Security_firm_project.Data;
using Security_firm_project.Models;

namespace Security_firm_project.Services
{
    public interface IWebPushSender
    {
        Task SendAsync(IReadOnlyList<WebPushItem> items, CancellationToken cancellationToken = default);
    }

    /// <summary>One browser notification already decided. Ordinary is sent only when the user opted in.</summary>
    public sealed record WebPushItem(int UserId, int OrganizationId, string Title, string Message, string Link, bool Ordinary);

    /// <summary>Sends Web Push after a notification row is saved. Failures are logged and never thrown.</summary>
    public sealed class WebPushSender : IWebPushSender
    {
        private readonly IServiceScopeFactory _scopes;
        private readonly IConfiguration _config;
        private readonly ILogger<WebPushSender> _logger;

        public WebPushSender(IServiceScopeFactory scopes, IConfiguration config, ILogger<WebPushSender> logger)
        {
            _scopes = scopes;
            _config = config;
            _logger = logger;
        }

        public async Task SendAsync(IReadOnlyList<WebPushItem> items, CancellationToken cancellationToken = default)
        {
            if (items.Count == 0) return;
            var publicKey = _config["WebPush:PublicKey"];
            var privateKey = _config["WebPush:PrivateKey"];
            var subject = string.IsNullOrWhiteSpace(_config["WebPush:Subject"]) ? "mailto:push@nanosec.local" : _config["WebPush:Subject"]!;
            if (string.IsNullOrWhiteSpace(publicKey) || string.IsNullOrWhiteSpace(privateKey))
            {
                _logger.LogWarning("Web push is not configured. Set WebPush:PublicKey and store WebPush:PrivateKey in user-secrets or WebPush__PrivateKey.");
                return;
            }

            try
            {
                using var scope = _scopes.CreateScope();
                var db = scope.ServiceProvider.GetRequiredService<Security_firm_projectContext>();
                var vapid = new WebPush.VapidDetails(subject, publicKey, privateKey);
                using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(12) };
                using var client = new WebPush.WebPushClient(http);
                var gone = new List<PushSubscription>();

                foreach (var item in items)
                {
                    if (item.UserId <= 0 || item.OrganizationId <= 0 || string.IsNullOrWhiteSpace(item.Message)) continue;
                    if (item.Ordinary)
                    {
                        var optedIn = await db.Users.AsNoTracking().IgnoreQueryFilters()
                            .Where(u => u.Id == item.UserId)
                            .Select(u => u.OrdinaryPush)
                            .FirstOrDefaultAsync(cancellationToken);
                        if (!optedIn) continue;
                    }

                    var subs = await db.PushSubscriptions.IgnoreQueryFilters()
                        .Where(s => s.UserId == item.UserId && s.OrganizationId == item.OrganizationId)
                        .ToListAsync(cancellationToken);
                    var payload = JsonSerializer.Serialize(new { title = item.Title, message = item.Message, link = item.Link });
                    foreach (var sub in subs)
                    {
                        try
                        {
                            await client.SendNotificationAsync(
                                new WebPush.PushSubscription(sub.Endpoint, sub.P256dh, sub.Auth),
                                payload,
                                vapid,
                                cancellationToken);
                        }
                        catch (WebPush.WebPushException ex) when (ex.StatusCode is HttpStatusCode.NotFound or HttpStatusCode.Gone)
                        {
                            gone.Add(sub);
                            _logger.LogInformation("Removed push subscription {Id} for user {UserId} after {Status}", sub.Id, item.UserId, (int)ex.StatusCode);
                        }
                        catch (Exception ex)
                        {
                            _logger.LogWarning(ex, "Web push failed for user {UserId} subscription {Id}", item.UserId, sub.Id);
                        }
                    }
                }

                if (gone.Count > 0)
                {
                    db.PushSubscriptions.RemoveRange(gone.DistinctBy(s => s.Id));
                    await db.SaveChangesAsync(cancellationToken);
                }
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Web push dispatch failed");
            }
        }
    }

    /// <summary>Decides which saved rows become a browser push. Called from SaveChangesAsync after the rows are stored.</summary>
    public static class WebPushDispatch
    {
        private enum Tier { None, Urgent, Ordinary }

        public static async Task SendNewAsync(
            Security_firm_projectContext db,
            IWebPushSender sender,
            IReadOnlyList<UserNotification> userNotes,
            IReadOnlyList<AdminNotification> adminNotes,
            IReadOnlyList<Announcement> announcements,
            CancellationToken cancellationToken)
        {
            var items = new List<WebPushItem>();
            try
            {
                await CollectUserNotesAsync(db, userNotes, items, cancellationToken);
                await CollectAdminNotesAsync(db, adminNotes, items, cancellationToken);
                await CollectAnnouncementsAsync(db, announcements, items, cancellationToken);
            }
            catch (Exception)
            {
                return;
            }
            if (items.Count == 0) return;
            await sender.SendAsync(items, CancellationToken.None);
        }

        private static async Task CollectUserNotesAsync(Security_firm_projectContext db, IReadOnlyList<UserNotification> notes, List<WebPushItem> items, CancellationToken ct)
        {
            var rows = notes.Where(n => n.UserId > 0 && n.OrganizationId > 0 && !string.IsNullOrWhiteSpace(n.Message)).ToList();
            if (rows.Count == 0) return;
            var ids = rows.Select(n => n.UserId).Distinct().ToList();
            var users = await db.Users.AsNoTracking().IgnoreQueryFilters()
                .Where(u => ids.Contains(u.Id))
                .Select(u => new UserRow(u.Id, u.Role, u.OrganizationId ?? 0, u.OrdinaryPush))
                .ToListAsync(ct);
            var byId = users.ToDictionary(u => u.Id);

            var obIds = rows.Where(n => n.Type == GuardNotifications.IncidentAssigned)
                .Select(n => ObId(n.Link)).Where(id => id != null).Select(id => id!.Value).Distinct().ToList();
            var priorities = obIds.Count == 0
                ? new Dictionary<int, string>()
                : await db.DigitalOB.AsNoTracking().IgnoreQueryFilters()
                    .Where(o => obIds.Contains(o.Id))
                    .ToDictionaryAsync(o => o.Id, o => o.Priority, ct);

            foreach (var n in rows)
            {
                if (!byId.TryGetValue(n.UserId, out var user) || user.OrganizationId != n.OrganizationId) continue;
                priorities.TryGetValue(ObId(n.Link) ?? 0, out var priority);
                var tier = ForUser(user.Role, n, priority);
                if (tier == Tier.None) continue;
                if (tier == Tier.Ordinary && !user.OrdinaryPush) continue;
                items.Add(Item(user.Id, n.OrganizationId, user.Role, tier, n.Message, n.Link));
            }
        }

        private static async Task CollectAdminNotesAsync(Security_firm_projectContext db, IReadOnlyList<AdminNotification> notes, List<WebPushItem> items, CancellationToken ct)
        {
            var rows = notes.Where(n => n.OrganizationId > 0 && ForAdmin(n.Type) != Tier.None && !string.IsNullOrWhiteSpace(n.Message)).ToList();
            if (rows.Count == 0) return;
            var orgs = rows.Select(n => n.OrganizationId).Distinct().ToList();
            var users = await db.Users.AsNoTracking().IgnoreQueryFilters()
                .Where(u => u.OrganizationId != null && orgs.Contains(u.OrganizationId.Value) && (u.Role == "Admin" || u.Role == "OpsAdmin"))
                .Select(u => new UserRow(u.Id, u.Role, u.OrganizationId ?? 0, u.OrdinaryPush))
                .ToListAsync(ct);
            foreach (var n in rows)
            {
                var tier = ForAdmin(n.Type);
                foreach (var user in users.Where(u => u.OrganizationId == n.OrganizationId))
                {
                    if (tier == Tier.Ordinary && !user.OrdinaryPush) continue;
                    items.Add(Item(user.Id, n.OrganizationId, user.Role, tier, n.Message, n.Link));
                }
            }
        }

        private static async Task CollectAnnouncementsAsync(Security_firm_projectContext db, IReadOnlyList<Announcement> announcements, List<WebPushItem> items, CancellationToken ct)
        {
            foreach (var a in announcements.Where(a => a.OrganizationId > 0 && !string.IsNullOrWhiteSpace(a.Body)))
            {
                var guards = await db.Users.AsNoTracking().IgnoreQueryFilters()
                    .Where(u => u.Role == "Guard" && u.OrganizationId == a.OrganizationId && u.OrdinaryPush)
                    .ToListAsync(ct);
                foreach (var guard in guards)
                {
                    if (a.PropertyId != null)
                    {
                        var property = await PatrolService.GuardPropertyAsync(db, guard);
                        if (property?.Id != a.PropertyId) continue;
                    }
                    var message = EmergencyExitService.Trunc(a.Body, 300);
                    var title = string.IsNullOrWhiteSpace(a.Title) ? "NanoSec" : EmergencyExitService.Trunc(a.Title.Trim(), 120);
                    items.Add(new WebPushItem(guard.Id, a.OrganizationId, title, message, "/Guard/Announcements", true));
                }
            }
        }

        private static WebPushItem Item(int userId, int orgId, string role, Tier tier, string message, string? link)
        {
            var title = tier == Tier.Urgent ? "NanoSec urgent" : "NanoSec";
            var fallback = role switch
            {
                "Guard" => "/Guard/Notifications",
                "Supervisor" => "/Supervisor/Notifications",
                "OpsAdmin" => "/Ops/Home",
                _ => "/Admin/Dashboard#notifications"
            };
            return new WebPushItem(userId, orgId, title, EmergencyExitService.Trunc(message, 300), SafeLink(link, fallback), tier == Tier.Ordinary);
        }

        private static Tier ForUser(string role, UserNotification n, string? priority)
        {
            // Property admins get the photo notices (deletion, due for review, storage) as ordinary pushes.
            if (role == "PropertyAdmin") return PhotoLibrary.NotifTypes.Contains(n.Type) ? Tier.Ordinary : Tier.None;
            if (role is not ("Guard" or "Supervisor" or "Admin" or "OpsAdmin")) return Tier.None;
            if (n.Type == GuardMessaging.NotifType) return Tier.None;
            if (n.Type == CriticalIncidents.NotifType) return Tier.Urgent;
            if (role is "Admin" or "OpsAdmin") return Tier.None;

            if (role == "Guard")
            {
                return n.Type switch
                {
                    EmergencyExitService.NotifType or EmergencyExitService.ReliefNotifType or GuardNotifications.CoverAssigned => Tier.Urgent,
                    GuardNotifications.IncidentAssigned => IncidentAssignedTier(priority),
                    ShiftHandoverService.NotifType => GuardHandover(n),
                    ShiftRoster.NotifType or GuardNotifications.PropertyAssignment or GuardNotifications.IncidentVerified
                        or LateCheckIn.NotifType or PatrolService.NotifType or "PatrolAssigned" => Tier.Ordinary,
                    _ => Tier.None
                };
            }

            return n.Type switch
            {
                EmergencyExitService.NotifType => Tier.Urgent,
                IncidentVerification.NotifType => n.IsUrgent ? Tier.Urgent : Tier.Ordinary,
                ShiftHandoverService.NotifType => SupervisorHandover(n),
                LateCheckIn.NotifType or PatrolService.NotifType => Tier.Ordinary,
                _ => Tier.None
            };
        }

        private static Tier IncidentAssignedTier(string? priority)
        {
            if (CriticalIncidents.IsCritical(priority)) return Tier.Urgent;
            if (priority is "Low" or "Medium") return Tier.Ordinary;
            return Tier.None;
        }

        /// <summary>norelief and the submit reminder are stored with IsUrgent false. They are still urgent pushes.</summary>
        private static Tier GuardHandover(UserNotification n)
        {
            var kind = HandoverKind(n.Link);
            if (kind is "norelief" or "urgent" or "submit") return Tier.Urgent;
            if (kind is "covered" or "issues" or "outgoing-issues") return Tier.Ordinary;
            return n.IsUrgent ? Tier.Urgent : Tier.None;
        }

        private static Tier SupervisorHandover(UserNotification n)
        {
            var kind = HandoverKind(n.Link);
            if (kind is "norelief" or "urgent" || n.IsUrgent) return Tier.Urgent;
            if (kind is "covered" or "issues" or "outgoing-issues") return Tier.Ordinary;
            return Tier.None;
        }

        private static Tier ForAdmin(string type) => type switch
        {
            "EmergencyExit" or "EmergencyExitUrgent" => Tier.Urgent,
            "EmergencyCover" or "LateCheckIn" or "PatrolAlert" or "ClientAdded" => Tier.Ordinary,
            PhotoLibrary.NotifAuto or PhotoLibrary.NotifReview or PhotoLibrary.NotifStorage80 or PhotoLibrary.NotifStorage100 => Tier.Ordinary,
            _ => Tier.None
        };

        private static string HandoverKind(string? link)
        {
            if (string.IsNullOrEmpty(link)) return "";
            if (link.Contains("/Handovers/Submit", StringComparison.OrdinalIgnoreCase)) return "submit";
            var hash = "";
            var i = link.LastIndexOf('#');
            if (i >= 0 && i < link.Length - 1) hash = link[(i + 1)..];
            if (hash.Equals("norelief", StringComparison.OrdinalIgnoreCase) || hash.EndsWith("-norelief", StringComparison.OrdinalIgnoreCase)) return "norelief";
            if (hash.Equals("urgent", StringComparison.OrdinalIgnoreCase) || hash.EndsWith("-urgent", StringComparison.OrdinalIgnoreCase)) return "urgent";
            if (hash.Equals("outgoing-issues", StringComparison.OrdinalIgnoreCase) || hash.EndsWith("-outgoing-issues", StringComparison.OrdinalIgnoreCase)) return "outgoing-issues";
            if (hash.Equals("issues", StringComparison.OrdinalIgnoreCase) || hash.EndsWith("-issues", StringComparison.OrdinalIgnoreCase)) return "issues";
            if (hash.Equals("covered", StringComparison.OrdinalIgnoreCase) || hash.EndsWith("-covered", StringComparison.OrdinalIgnoreCase)) return "covered";
            return "";
        }

        private static int? ObId(string? link)
        {
            if (string.IsNullOrEmpty(link)) return null;
            var marker = "ob-";
            var i = link.LastIndexOf(marker, StringComparison.OrdinalIgnoreCase);
            if (i < 0) return null;
            var start = i + marker.Length;
            var end = start;
            while (end < link.Length && char.IsDigit(link[end])) end++;
            return end > start && int.TryParse(link[start..end], out var id) ? id : null;
        }

        private static string SafeLink(string? link, string fallback)
        {
            if (string.IsNullOrWhiteSpace(link)) return fallback;
            if (!link.StartsWith('/') || link.StartsWith("//", StringComparison.Ordinal) || link.StartsWith("/\\", StringComparison.Ordinal))
                return fallback;
            return link.Length <= 300 ? link : fallback;
        }

        private sealed record UserRow(int Id, string Role, int OrganizationId, bool OrdinaryPush);
    }
}
