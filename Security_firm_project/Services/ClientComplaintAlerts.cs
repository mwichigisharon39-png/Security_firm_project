using Microsoft.EntityFrameworkCore;
using Security_firm_project.Data;
using Security_firm_project.Models;

namespace Security_firm_project.Services
{
    /// <summary>
    /// NAN2 item 16: a new client complaint puts a bell notification in front of the organisation's
    /// operations admins (and Admin/Office users, if the company has any). Call before SaveChangesAsync so the
    /// complaint and its notifications are saved together. Never throws: a failed alert must not lose the complaint.
    /// </summary>
    public static class ClientComplaintAlerts
    {
        public const string NotifType = "ClientComplaint";
        public const string OpsLink = "/Ops/Complaints?source=client&status=Unresolved";
        public const string AdminLink = "/Admin/Complaints";

        public static async Task AddAsync(Security_firm_projectContext db, int propertyId, string? subject, string? clientName)
        {
            try
            {
                var p = await db.Properties.IgnoreQueryFilters().AsNoTracking()
                    .Where(x => x.Id == propertyId).Select(x => new { x.OrganizationId, x.Name }).FirstOrDefaultAsync();
                if (p == null || p.OrganizationId <= 0) return;
                var users = await db.Users.IgnoreQueryFilters().AsNoTracking()
                    .Where(u => u.OrganizationId == p.OrganizationId && !u.IsDisabled
                        && (u.Role == "OpsAdmin" || u.Role == "Admin" || u.Role == "Office"))
                    .Select(u => new { u.Id, u.Role }).ToListAsync();
                var who = string.IsNullOrWhiteSpace(clientName) ? "A client" : clientName.Trim();
                var msg = EmergencyExitService.Trunc($"New client complaint at {p.Name} from {who}: {(subject ?? "").Trim()}", 300);
                foreach (var u in users.GroupBy(u => u.Id).Select(g => g.First()))
                    db.UserNotifications.Add(new UserNotification
                    {
                        OrganizationId = p.OrganizationId, UserId = u.Id, Type = NotifType, Message = msg,
                        Link = u.Role == "OpsAdmin" ? OpsLink : AdminLink
                    });
            }
            catch { /* the complaint itself is still saved */ }
        }
    }
}
