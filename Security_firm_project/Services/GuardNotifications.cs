using Microsoft.EntityFrameworkCore;
using Security_firm_project.Data;
using Security_firm_project.Models;

namespace Security_firm_project.Services
{
    /// <summary>Guard-portal bell: UserNotifications for guards (incident assignment, verification, critical updates, property changes).</summary>
    public static class GuardNotifications
    {
        public const string IncidentAssigned = "IncidentAssigned", IncidentVerified = "IncidentVerified", PropertyAssignment = "PropertyAssignment", CoverAssigned = "GuardCover", ShiftRosterAssigned = ShiftRoster.NotifType;
        public const string HistoryUrl = "/Guard/Notifications";

        public static string IncidentLink(int obId) => $"/Guard/MyIncidents#ob-{obId}";

        /// <summary>Queues a notification for a guard (caller saves). Skips a duplicate unread item with the same link + type queued in this request.</summary>
        public static void Add(Security_firm_projectContext db, User? guard, string type, string message, string? link, bool urgent = false)
        {
            if (guard == null || guard.Role != "Guard") return;
            if (db.UserNotifications.Local.Any(n => n.UserId == guard.Id && n.Link == link && n.ReadAt == null && n.Id == 0)) return;
            db.UserNotifications.Add(new UserNotification
            {
                OrganizationId = guard.OrganizationId ?? 0, UserId = guard.Id, Type = type,
                Message = EmergencyExitService.Trunc(message, 300), Link = link, IsUrgent = urgent
            });
        }

        /// <summary>Guards involved in an incident: the assigned guard and the reporting guard, minus the actor.</summary>
        public static async Task<List<User>> InvolvedGuardsAsync(Security_firm_projectContext db, DigitalOB e, string? actor)
        {
            var list = new List<User>();
            foreach (var cred in new[] { e.AssignedGuardId, e.GuardId, e.ResolvedBy }.Where(c => !string.IsNullOrWhiteSpace(c)).Distinct(StringComparer.OrdinalIgnoreCase))
            {
                var g = await GuardIdentity.FindGuardAsync(db, cred);
                if (g != null && list.All(x => x.Id != g.Id)) list.Add(g);
            }
            var a = (actor ?? "").Trim().ToLower();
            return list.Where(g => a.Length == 0 || !(string.Equals(g.Username, a, StringComparison.OrdinalIgnoreCase)
                || string.Equals(g.Email, a, StringComparison.OrdinalIgnoreCase) || GuardIdentity.CanonicalId(g).ToLower() == a)).ToList();
        }

        public static string Icon(string type) => type switch
        {
            GuardMessaging.NotifType => "bi-envelope",
            EmergencyExitService.NotifType => "bi-exclamation-octagon",
            EmergencyExitService.ReliefNotifType => "bi-person-plus",
            IncidentVerification.NotifType => "bi-arrow-counterclockwise",
            IncidentVerified => "bi-patch-check",
            IncidentAssigned => "bi-clipboard-check",
            CriticalIncidents.NotifType => "bi-exclamation-triangle",
            PropertyAssignment => "bi-geo-alt",
            CoverAssigned => "bi-person-plus",
            ShiftRoster.NotifType => "bi-calendar2-week",
            LateCheckIn.NotifType => "bi-alarm",
            PatrolService.NotifType => "bi-signpost-split",
            "PatrolAssigned" => "bi-signpost-2",
            _ => "bi-bell"
        };

        /// <summary>Bell data: unread count + latest unread items.</summary>
        public static async Task<object> BellAsync(Security_firm_projectContext db, User? me, int take = 10)
        {
            if (me == null) return new { count = 0, items = Array.Empty<object>() };
            var q = db.UserNotifications.Where(n => n.UserId == me.Id && n.ReadAt == null);
            var count = await q.CountAsync();
            var rows = await q.OrderByDescending(n => n.CreatedAt).Take(take).ToListAsync();
            return new
            {
                count,
                items = rows.Select(n => new { id = n.Id, type = n.Type, icon = Icon(n.Type), text = RefLabels.NoIds(n.Message), at = EmergencyExitService.Eat(n.CreatedAt), url = n.Link ?? HistoryUrl, urgent = n.IsUrgent, message = n.Type == GuardMessaging.NotifType })
            };
        }
    }
}
