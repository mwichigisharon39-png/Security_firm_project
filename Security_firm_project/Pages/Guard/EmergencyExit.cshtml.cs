using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;
using Security_firm_project.Data;
using Security_firm_project.Models;
using Security_firm_project.Services;

namespace Security_firm_project.Pages.Guard
{
    /// <summary>Guard: apply for an emergency exit (injury / personal emergency), see own requests, cancel pending ones,
    /// and see shifts I was assigned to cover for another guard.</summary>
    [Authorize(Roles = "Guard")]
    public class EmergencyExitModel : PageModel
    {
        private readonly Security_firm_projectContext _db;
        private readonly IEmailSender _email;
        private readonly ILogger<EmergencyExitModel> _logger;

        public EmergencyExitModel(Security_firm_projectContext db, IEmailSender email, ILogger<EmergencyExitModel> logger)
        {
            _db = db; _email = email; _logger = logger;
        }

        public List<EmergencyExitRequest> MyRequests { get; set; } = new();
        public List<EmergencyExitRequest> CoverDuties { get; set; } = new();
        public List<UserNotification> Unread { get; set; } = new();
        public Attendance? OpenCheckIn { get; set; }
        public bool HasPending => MyRequests.Any(r => r.Status == "Pending");

        [TempData] public string StatusMessage { get; set; } = string.Empty;
        [TempData] public bool IsSuccess { get; set; }

        private async Task<User?> MeAsync() => await GuardIdentity.FindGuardAsync(_db, User.FindFirstValue(ClaimTypes.Name) ?? User.Identity?.Name);

        public async Task OnGetAsync()
        {
            var me = await MeAsync();
            if (me == null) return;
            var id = GuardIdentity.CanonicalId(me);
            OpenCheckIn = await EmergencyExitService.OpenCheckInAsync(_db, EmergencyExitService.GuardKeys(me));
            MyRequests = await _db.EmergencyExitRequests.Include(r => r.Property).Where(r => r.GuardId == id)
                .OrderByDescending(r => r.RequestedAt).Take(30).ToListAsync();
            var since = DateTime.UtcNow.AddDays(-7);
            CoverDuties = await _db.EmergencyExitRequests.Include(r => r.Property)
                .Where(r => r.ReliefGuardId == id && r.Status == "Approved" && r.ReliefAssignedAt >= since)
                .OrderByDescending(r => r.ReliefAssignedAt).ToListAsync();
            Unread = await _db.UserNotifications.Where(n => n.UserId == me.Id && n.ReadAt == null
                    && (n.Type == EmergencyExitService.NotifType || n.Type == EmergencyExitService.ReliefNotifType))
                .OrderByDescending(n => n.CreatedAt).ToListAsync();
            if (Unread.Count > 0)
                await _db.UserNotifications.Where(n => n.UserId == me.Id && n.ReadAt == null
                        && (n.Type == EmergencyExitService.NotifType || n.Type == EmergencyExitService.ReliefNotifType))
                    .ExecuteUpdateAsync(u => u.SetProperty(n => n.ReadAt, DateTime.UtcNow));
        }

        private IActionResult Done(bool ok, string msg) { IsSuccess = ok; StatusMessage = msg; return RedirectToPage(); }

        public async Task<IActionResult> OnPostSubmitAsync(string? type, string? description, bool needsMedicalHelp, double? latitude, double? longitude)
        {
            var me = await MeAsync();
            if (me?.OrganizationId is not int orgId || orgId <= 0) return Done(false, "Your guard account is not linked to a company. Call your supervisor directly.");
            var gid = GuardIdentity.CanonicalId(me);
            type = EmergencyExitRequest.Types.FirstOrDefault(t => t == type);
            description = (description ?? "").Trim();
            if (type == null) return Done(false, "Choose what kind of emergency it is.");
            if (description.Length < 5) return Done(false, "Briefly describe the emergency (at least 5 characters).");
            if (description.Length > 1000) return Done(false, "Description must be at most 1000 characters.");
            if (latitude is < -90 or > 90 || longitude is < -180 or > 180) { latitude = null; longitude = null; }
            if (await _db.EmergencyExitRequests.AnyAsync(r => r.GuardId == gid && r.Status == "Pending"))
                return Done(false, "You already have a pending emergency exit request. Wait for a decision or cancel it first.");

            var open = await EmergencyExitService.OpenCheckInAsync(_db, EmergencyExitService.GuardKeys(me));
            Property? property = open?.Property;
            if (property == null && me.AssignedPropertyId != null)
                property = await _db.Properties.FirstOrDefaultAsync(s => s.OrganizationId == orgId && s.Id == me.AssignedPropertyId);

            var req = new EmergencyExitRequest
            {
                OrganizationId = orgId, GuardId = gid, GuardUserId = me.Id, PropertyId = property?.Id, AttendanceId = open?.Id,
                Type = type, Description = description, NeedsMedicalHelp = needsMedicalHelp,
                Latitude = latitude, Longitude = longitude, RequestedAt = DateTime.UtcNow, Status = "Pending"
            };
            _db.EmergencyExitRequests.Add(req);
            try { await _db.SaveChangesAsync(); }
            catch (DbUpdateException)
            {
                return Done(false, "You already have a pending emergency exit request. Wait for a decision or cancel it first.");
            }

            var urgent = req.IsUrgent;
            var propertyName = property?.Name ?? "unknown property";
            var msg = $"{(urgent ? "URGENT: " : "")}Emergency exit request from {gid} at {propertyName}: {type}{(needsMedicalHelp ? " (needs medical help)" : "")}";
            EmergencyExitService.Audit(_db, gid, "Emergency Exit Requested", $"Request #{req.Id} | Property: {propertyName} | Type: {type} | Medical help: {(needsMedicalHelp ? "yes" : "no")}");
            _db.AdminNotifications.Add(new AdminNotification
            {
                OrganizationId = orgId, Type = urgent ? "EmergencyExitUrgent" : "EmergencyExit",
                Message = EmergencyExitService.Trunc(msg, 300), Link = $"{EmergencyExitService.ReviewLink}#req-{req.Id}", CreatedBy = gid
            });
            await _db.SaveChangesAsync();

            var sups = property != null ? EmergencyExitService.SupervisorsForProperty(_db, property) : new List<User>();
            var html = EmergencyExitService.Html(urgent ? "URGENT emergency exit request" : "Emergency exit request", new (string, string?)[]
            {
                ("Guard", gid), ("Property", propertyName), ("Type", type), ("Needs medical help", needsMedicalHelp ? "YES" : "No"),
                ("Description", description), ("Requested", EmergencyExitService.Eat(req.RequestedAt, "ddd dd MMM yyyy HH:mm")),
                ("Location", latitude.HasValue ? $"{latitude:0.000000}, {longitude:0.000000}" : null)
            }, "Review it in the NanoSec portal under Emergency Exits.");
            var subject = $"{(urgent ? "[URGENT] " : "")}Emergency exit request: {gid} at {propertyName}";
            try
            {
                await EmergencyExitService.NotifyUsersAsync(_db, _email, _logger, orgId, sups, EmergencyExitService.NotifType, msg,
                    $"{EmergencyExitService.ReviewLink}#req-{req.Id}", urgent, subject, html);
                var adminEmails = await _db.Users.Where(u => u.Role == "Admin" && u.OrganizationId == orgId && u.Email != null).Select(u => u.Email).ToListAsync();
                await EmergencyExitService.EmailAsync(_email, _logger, adminEmails, subject, html);
            }
            catch (Exception ex) { _logger.LogWarning(ex, "Emergency exit notifications for request {Id} failed", req.Id); }

            return Done(true, urgent
                ? "Your URGENT emergency exit request was sent to your supervisor and admin. If you need medical help now, call for help immediately - do not wait for approval."
                : "Your emergency exit request was sent. You will be notified here when it is approved or rejected.");
        }

        public async Task<IActionResult> OnPostCancelAsync(int id)
        {
            var me = await MeAsync();
            if (me == null) return Done(false, "Guard account not found.");
            var gid = GuardIdentity.CanonicalId(me);
            var rows = await _db.EmergencyExitRequests.Where(r => r.Id == id && r.GuardId == gid && r.Status == "Pending")
                .ExecuteUpdateAsync(u => u.SetProperty(r => r.Status, "Cancelled").SetProperty(r => r.ResolvedAt, DateTime.UtcNow));
            if (rows == 0) return Done(false, "That request is not pending (it may already have been decided).");
            EmergencyExitService.Audit(_db, gid, "Emergency Exit Cancelled", $"Request #{id} cancelled by guard");
            await _db.SaveChangesAsync();
            return Done(true, "Your emergency exit request was cancelled.");
        }
    }
}
