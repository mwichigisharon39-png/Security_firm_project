using Microsoft.EntityFrameworkCore;
using Security_firm_project.Data;
using Security_firm_project.Models;

namespace Security_firm_project.Services
{
    /// <summary>
    /// NAN2 item 16: a new client complaint creates a personal notification for each of the organisation's operations admins.
    /// The Admin bell row (AdminNotifications, type ClientComplaint) is already raised centrally by
    /// Security_firm_projectContext.CollectNotifications for every new complaint, so it is not added here. Call before SaveChangesAsync so the
    /// complaint and its notifications are saved together. Never throws: a failed alert must not lose the complaint.
    /// </summary>
    public static class ClientComplaintAlerts
    {
        public const string NotifType = "ClientComplaint";
        public const string OpsLink = "/Ops/Complaints?source=client&status=Unresolved";

        public static async Task AddAsync(Security_firm_projectContext db, int propertyId, string? subject, string? clientName)
        {
            try
            {
                var p = await db.Properties.IgnoreQueryFilters().AsNoTracking()
                    .Where(x => x.Id == propertyId).Select(x => new { x.OrganizationId, x.Name }).FirstOrDefaultAsync();
                if (p == null || p.OrganizationId <= 0) return;
                var who = string.IsNullOrWhiteSpace(clientName) ? "A client" : clientName.Trim();
                var msg = EmergencyExitService.Trunc($"New client complaint at {p.Name} from {who}: {(subject ?? "").Trim()}", 300);
                // One personal row per operations admin, linked to the Ops Complaints inbox.
                var ops = await db.Users.IgnoreQueryFilters().AsNoTracking()
                    .Where(u => u.OrganizationId == p.OrganizationId && !u.IsDisabled && u.Role == "OpsAdmin")
                    .Select(u => u.Id).ToListAsync();
                foreach (var id in ops.Distinct())
                    db.UserNotifications.Add(new UserNotification
                    {
                        OrganizationId = p.OrganizationId, UserId = id, Type = NotifType, Message = msg, Link = OpsLink
                    });
            }
            catch { /* the complaint itself is still saved */ }
        }
    }
}
