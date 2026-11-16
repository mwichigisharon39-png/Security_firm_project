using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.AspNetCore.Mvc.Rendering;
using Microsoft.EntityFrameworkCore;
using Security_firm_project.Data;
using Security_firm_project.Models;
using Security_firm_project.Services;
using System.Security.Claims;

namespace Security_firm_project.Pages.Supervisor
{
    [Authorize(Roles = "Supervisor,Admin")]
    public class DashboardModel : PageModel
    {
        private readonly Security_firm_projectContext _context;
        private readonly IWebHostEnvironment _env;
        private readonly IGeofenceService _geofenceService;

        public DashboardModel(
            Security_firm_projectContext context,
            IWebHostEnvironment env,
            IGeofenceService geofenceService)
        {
            _context = context;
            _env = env;
            _geofenceService = geofenceService;
        }

        // ── Visit form ──────────────────────────────────────────────
        [BindProperty] public SupervisorVisit VisitForm { get; set; } = default!;
        public SelectList SiteList { get; set; } = default!;
        public List<SupervisorVisit> RecentVisits { get; set; } = new();

        // ── Assigned site (auto-picked) ─────────────────────────────
        public int? AssignedSiteId { get; set; }
        public string? AssignedSiteName { get; set; }

        // ── Geofence spot-checks ────────────────────────────────────
        public List<Attendance> PendingCheckIns { get; set; } = new();
        public List<Site> Sites { get; set; } = new();

        // ── KPIs ────────────────────────────────────────────────────
        public int TodayCheckIns { get; set; }
        public int OutsideGeofenceCount { get; set; }
        public int TotalVisitsThisMonth { get; set; }
        public int OpenHighIncidents { get; set; }
        public int AssignedToMeOpen { get; set; }

        /// <summary>Unread late check-in notifications for this supervisor (LateCheckIn UserNotifications).</summary>
        public List<UserNotification> LateCheckIns { get; set; } = new();

        // ── Digital OB ──────────────────────────────────────────────
        public List<DigitalOB> RecentOBEntries { get; set; } = new();
        /// <summary>Unresolved OB entries older than 24h that are not already in the latest-20 list.</summary>
        public List<DigitalOB> OldUnresolvedOBEntries { get; set; } = new();

        // ── Feedback ────────────────────────────────────────────────
        [TempData] public string StatusMessage { get; set; } = string.Empty;
        [TempData] public bool IsSuccess { get; set; }

        public string SupervisorId =>
            User.FindFirstValue(ClaimTypes.Name) ?? "Unknown";

        public async Task OnGetAsync() => await LoadAsync();

        // POST: Log site visit
        public async Task<IActionResult> OnPostVisitAsync()
        {
            if (!await SupervisorScope.CanSeeSiteAsync(_context, User, VisitForm.SiteId)) return Forbid();
            VisitForm.SupervisorId = SupervisorId;
            VisitForm.VisitTime = DateTime.UtcNow;
            _context.Supervisorvisits.Add(VisitForm);
            await _context.SaveChangesAsync();
            IsSuccess = true;
            StatusMessage = "Site visit logged successfully.";
            return RedirectToPage();
        }

        // Legacy POST kept for backward compat (old handler name)
        public async Task<IActionResult> OnPostAsync()
        {
            if (!await SupervisorScope.CanSeeSiteAsync(_context, User, VisitForm.SiteId)) return Forbid();
            VisitForm.SupervisorId = SupervisorId;
            _context.Supervisorvisits.Add(VisitForm);
            await _context.SaveChangesAsync();
            return RedirectToPage();
        }

        // POST: Dismiss (mark read) this supervisor's late check-in notifications
        public async Task<IActionResult> OnPostDismissLateAsync()
        {
            var me = await GuardMessaging.CurrentUserAsync(_context, User);
            if (me != null)
            {
                var now = DateTime.UtcNow;
                foreach (var n in await _context.UserNotifications.Where(n => n.UserId == me.Id && n.Type == LateCheckIn.NotifType && n.ReadAt == null).ToListAsync())
                    n.ReadAt = now;
                await _context.SaveChangesAsync();
            }
            return RedirectToPage();
        }
        // POST: Approve outside-geofence check-in
        public async Task<IActionResult> OnPostApproveAsync(int attendanceId)
        {
            var record = await _context.Attendance.FindAsync(attendanceId);
            if (record != null && !await SupervisorScope.CanSeeSiteAsync(_context, User, record.SiteId)) return Forbid();
            if (record != null)
            {
                record.IsWithinGeofence = true;
                await _context.SaveChangesAsync();
                IsSuccess = true;
                StatusMessage = $"Check-in #{attendanceId} approved.";
            }
            return RedirectToPage();
        }

        private async Task LoadAsync()
        {
            var today = DateTime.UtcNow.Date;
            var monthStart = new DateTime(DateTime.UtcNow.Year, DateTime.UtcNow.Month, 1, 0, 0, 0, DateTimeKind.Utc);

            Sites = await _context.Site.ToListAsync();

            // ── Resolve supervisor's assigned site ─────────────────────
            var supId    = SupervisorId.ToLower();
            var supEmail = supId.Contains("@") ? supId : supId + "@security.com";

            var supUser = await _context.Users.FirstOrDefaultAsync(u =>
                u.Role == "Supervisor" && (
                    (u.Username != null && u.Username.ToLower() == supId) ||
                    (u.Email    != null && u.Email.ToLower()    == supId) ||
                    (u.Email    != null && u.Email.ToLower()    == supEmail)
                )
            );

            string? assignedSiteName = supUser?.AssignedSite;

            // Fallback to in-memory store if not in DB
            if (string.IsNullOrWhiteSpace(assignedSiteName))
            {
                if (Security_firm_project.Controllers.AccountController.Users.TryGetValue(SupervisorId, out var memUser) && !string.IsNullOrWhiteSpace(memUser.AssignedSite))
                {
                    assignedSiteName = memUser.AssignedSite;
                }
                else if (Security_firm_project.Controllers.AccountController.Users.TryGetValue(supEmail, out var memUser2) && !string.IsNullOrWhiteSpace(memUser2.AssignedSite))
                {
                    assignedSiteName = memUser2.AssignedSite;
                }
                else if (Security_firm_project.Services.AccountData.Users.TryGetValue(SupervisorId, out var dataUser) && !string.IsNullOrWhiteSpace(dataUser.AssignedSite))
                {
                    assignedSiteName = dataUser.AssignedSite;
                }
                else if (Security_firm_project.Services.AccountData.Users.TryGetValue(supEmail, out var dataUser2) && !string.IsNullOrWhiteSpace(dataUser2.AssignedSite))
                {
                    assignedSiteName = dataUser2.AssignedSite;
                }
            }

            // Supervisors only see the sites they head (direct + sites in their zones). Admins keep all sites.
            List<int>? scopeIds = null;
            if (SupervisorScope.IsScoped(User))
            {
                Sites = await SupervisorScope.SitesAsync(_context, supUser);
                scopeIds = Sites.Select(s => s.Id).ToList();
            }

            if (!string.IsNullOrWhiteSpace(assignedSiteName))
            {
                var matchedSite = Sites.FirstOrDefault(s =>
                    string.Equals(s.Name, assignedSiteName, StringComparison.OrdinalIgnoreCase));

                if (matchedSite != null)
                {
                    AssignedSiteId   = matchedSite.Id;
                    AssignedSiteName = matchedSite.Name;
                }
            }
            else if (Sites.Count > 0)
            {
                AssignedSiteId = Sites[0].Id;
                AssignedSiteName = Sites[0].Name;
            }

            SiteList = new SelectList(Sites, "Id", "Name", AssignedSiteId);

            // Incidents an admin assigned to me that are still open (shown as a banner linking to /Supervisor/Incidents).
            var supKeys = Security_firm_project.Services.IncidentAssignment.SupervisorKeys(supUser);
            if (supUser != null && supKeys.Count > 0)
                AssignedToMeOpen = await _context.DigitalOB.CountAsync(o => o.Status != "Resolved" && o.EscalatedToAdminAt == null
                    && o.AssignedSupervisor != null && supKeys.Contains(o.AssignedSupervisor.Trim().ToLower())
                    && o.Site != null && o.Site.OrganizationId == supUser.OrganizationId);

            if (supUser != null)
                LateCheckIns = await _context.UserNotifications
                    .Where(n => n.UserId == supUser.Id && n.Type == LateCheckIn.NotifType && n.ReadAt == null)
                    .OrderByDescending(n => n.CreatedAt).Take(20).ToListAsync();

            // Attendance with site navigation
            var todayAttendance = await _context.Attendance
                .Include(a => a.Site)
                .Where(a => a.Timestamp >= today)
                .Where(a => scopeIds == null || (a.SiteId.HasValue && scopeIds.Contains(a.SiteId.Value)))
                .ToListAsync();

            TodayCheckIns = todayAttendance.Count;
            OutsideGeofenceCount = todayAttendance.Count(a => !a.IsWithinGeofence);

            // Guards outside geofence (including buffer) — pending supervisor review
            PendingCheckIns = todayAttendance
                .Where(a => !a.IsWithinGeofence)
                .OrderByDescending(a => a.Timestamp)
                .ToList();

            TotalVisitsThisMonth = await _context.Supervisorvisits
                .CountAsync(v => v.VisitTime >= monthStart && (scopeIds == null || (v.SiteId.HasValue && scopeIds.Contains(v.SiteId.Value))));

            OpenHighIncidents = await _context.DigitalOB
                .CountAsync(o => (o.Priority == "High" || o.Priority == "Critical") && (scopeIds == null || scopeIds.Contains(o.SiteId)));

            RecentVisits = await _context.Supervisorvisits
                .Include(v => v.Site)
                .Where(v => scopeIds == null || (v.SiteId.HasValue && scopeIds.Contains(v.SiteId.Value)))
                .OrderByDescending(v => v.VisitTime)
                .Take(20)
                .ToListAsync();

            RecentOBEntries = await _context.DigitalOB
                .Include(o => o.Site)
                .Where(o => scopeIds == null || scopeIds.Contains(o.SiteId))
                .OrderByDescending(o => o.Timestamp)
                .Take(20)
                .ToListAsync();
        
            var recentIds = RecentOBEntries.Select(o => o.Id).ToList();
            var oldCutoff = DateTime.UtcNow.AddHours(-24);
            OldUnresolvedOBEntries = await _context.DigitalOB
                .Include(o => o.Site)
                .Where(o => o.Status != "Resolved" && o.Timestamp < oldCutoff && !recentIds.Contains(o.Id))
                .Where(o => scopeIds == null || scopeIds.Contains(o.SiteId))
                .OrderBy(o => o.Timestamp)
                .Take(50)
                .ToListAsync();
        }
    }
}
