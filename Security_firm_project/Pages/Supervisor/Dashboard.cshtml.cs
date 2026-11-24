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
        public SelectList PropertyList { get; set; } = default!;
        public List<SupervisorVisit> RecentVisits { get; set; } = new();

        // ── Assigned property (auto-picked) ─────────────────────────────
        public int? AssignedPropertyId { get; set; }
        public string? AssignedPropertyName { get; set; }

        // ── Geofence spot-checks ────────────────────────────────────
        public List<Attendance> PendingCheckIns { get; set; } = new();
        public List<Property> Properties { get; set; } = new();

        // ── KPIs ────────────────────────────────────────────────────
        public int TodayCheckIns { get; set; }
        public int OutsideGeofenceCount { get; set; }
        public int TotalVisitsThisMonth { get; set; }
        public int OpenHighIncidents { get; set; }
        public int AssignedToMeOpen { get; set; }
        public int GuardsOnDuty { get; set; }
        public int OpenIncidents { get; set; }
        public int MissedPatrols { get; set; }
        public int PendingHandovers { get; set; }
        public int OpenEmergencies { get; set; }
        public int TodayAttendance { get; set; }
        public string DisplayName { get; set; } = "";
        public string? OrgName { get; set; }
        public int PropertyCount { get; set; }
        public int PostCount { get; set; }
        public int IncidentsToday { get; set; }
        public List<PatrolRound> LiveRounds { get; set; } = new();
        public EmergencyExitRequest? PendingEmergency { get; set; }
        public List<DigitalOB> ObFeed { get; set; } = new();
        public List<ShiftCoverRow> ShiftCoverage { get; set; } = new();
        public List<ShiftHandover> RecentHandovers { get; set; } = new();

        public sealed class ShiftCoverRow
        {
            public string ShiftName { get; set; } = "";
            public string Window { get; set; } = "";
            public int Rostered { get; set; }
            public int OnDuty { get; set; }
        }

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

        // POST: Log property visit
        public async Task<IActionResult> OnPostVisitAsync()
        {
            if (!await SupervisorScope.CanSeePropertyAsync(_context, User, VisitForm.PropertyId)) return Forbid();
            VisitForm.SupervisorId = SupervisorId;
            VisitForm.VisitTime = DateTime.UtcNow;
            _context.Supervisorvisits.Add(VisitForm);
            await _context.SaveChangesAsync();
            IsSuccess = true;
            StatusMessage = "Property visit logged successfully.";
            return RedirectToPage();
        }

        // Legacy POST kept for backward compat (old handler name)
        public async Task<IActionResult> OnPostAsync()
        {
            if (!await SupervisorScope.CanSeePropertyAsync(_context, User, VisitForm.PropertyId)) return Forbid();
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
            if (record != null && !await SupervisorScope.CanSeePropertyAsync(_context, User, record.PropertyId)) return Forbid();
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

            Properties = await _context.Properties.ToListAsync();

            // ── Resolve supervisor's assigned property ─────────────────────
            var supId    = SupervisorId.ToLower();
            var supEmail = supId.Contains("@") ? supId : supId + "@security.com";

            var supUser = await _context.Users.FirstOrDefaultAsync(u =>
                u.Role == "Supervisor" && (
                    (u.Username != null && u.Username.ToLower() == supId) ||
                    (u.Email    != null && u.Email.ToLower()    == supId) ||
                    (u.Email    != null && u.Email.ToLower()    == supEmail)
                )
            );

            string? assignedPropertyName = supUser?.AssignedProperty;

            // Fallback to in-memory store if not in DB
            if (string.IsNullOrWhiteSpace(assignedPropertyName))
            {
                if (Security_firm_project.Controllers.AccountController.Users.TryGetValue(SupervisorId, out var memUser) && !string.IsNullOrWhiteSpace(memUser.AssignedProperty))
                {
                    assignedPropertyName = memUser.AssignedProperty;
                }
                else if (Security_firm_project.Controllers.AccountController.Users.TryGetValue(supEmail, out var memUser2) && !string.IsNullOrWhiteSpace(memUser2.AssignedProperty))
                {
                    assignedPropertyName = memUser2.AssignedProperty;
                }
                else if (Security_firm_project.Services.AccountData.Users.TryGetValue(SupervisorId, out var dataUser) && !string.IsNullOrWhiteSpace(dataUser.AssignedProperty))
                {
                    assignedPropertyName = dataUser.AssignedProperty;
                }
                else if (Security_firm_project.Services.AccountData.Users.TryGetValue(supEmail, out var dataUser2) && !string.IsNullOrWhiteSpace(dataUser2.AssignedProperty))
                {
                    assignedPropertyName = dataUser2.AssignedProperty;
                }
            }

            // Supervisors only see the properties they head (direct + properties in their zones). Admins keep all properties.
            List<int>? scopeIds = null;
            if (SupervisorScope.IsScoped(User))
            {
                Properties = await SupervisorScope.PropertiesAsync(_context, supUser);
                scopeIds = Properties.Select(s => s.Id).ToList();
            }

            if (!string.IsNullOrWhiteSpace(assignedPropertyName))
            {
                var matchedProperty = Properties.FirstOrDefault(s =>
                    string.Equals(s.Name, assignedPropertyName, StringComparison.OrdinalIgnoreCase));

                if (matchedProperty != null)
                {
                    AssignedPropertyId   = matchedProperty.Id;
                    AssignedPropertyName = matchedProperty.Name;
                }
            }
            else if (Properties.Count > 0)
            {
                AssignedPropertyId = Properties[0].Id;
                AssignedPropertyName = Properties[0].Name;
            }

            DisplayName = supUser != null ? GuardIdentity.CanonicalId(supUser) : SupervisorId;
            OrgName = User.FindFirst("OrganizationName")?.Value;
            PropertyCount = Properties.Count;

            PropertyList = new SelectList(Properties, "Id", "Name", AssignedPropertyId);

            // Incidents an admin assigned to me that are still open (shown as a banner linking to /Supervisor/Incidents).
            var supKeys = Security_firm_project.Services.IncidentAssignment.SupervisorKeys(supUser);
            if (supUser != null && supKeys.Count > 0)
                AssignedToMeOpen = await _context.DigitalOB.CountAsync(o => o.Status != "Resolved" && o.EscalatedToAdminAt == null
                    && o.AssignedSupervisor != null && supKeys.Contains(o.AssignedSupervisor.Trim().ToLower())
                    && o.Property != null && o.Property.OrganizationId == supUser.OrganizationId);

            if (supUser != null)
                LateCheckIns = await _context.UserNotifications
                    .Where(n => n.UserId == supUser.Id && n.Type == LateCheckIn.NotifType && n.ReadAt == null)
                    .OrderByDescending(n => n.CreatedAt).Take(20).ToListAsync();

            // Attendance with property navigation
            var todayAttendance = await _context.Attendance
                .Include(a => a.Property)
                .Where(a => a.Timestamp >= today)
                .Where(a => scopeIds == null || (a.PropertyId.HasValue && scopeIds.Contains(a.PropertyId.Value)))
                .ToListAsync();

            TodayCheckIns = todayAttendance.Count;
            OutsideGeofenceCount = todayAttendance.Count(a => !a.IsWithinGeofence);

            // Guards outside geofence (including buffer) — pending supervisor review
            PendingCheckIns = todayAttendance
                .Where(a => !a.IsWithinGeofence)
                .OrderByDescending(a => a.Timestamp)
                .ToList();

            TotalVisitsThisMonth = await _context.Supervisorvisits
                .CountAsync(v => v.VisitTime >= monthStart && (scopeIds == null || (v.PropertyId.HasValue && scopeIds.Contains(v.PropertyId.Value))));

            OpenHighIncidents = await _context.DigitalOB
                .CountAsync(o => (o.Priority == "High" || o.Priority == "Critical") && (scopeIds == null || scopeIds.Contains(o.PropertyId)));

            RecentVisits = await _context.Supervisorvisits
                .Include(v => v.Property)
                .Where(v => scopeIds == null || (v.PropertyId.HasValue && scopeIds.Contains(v.PropertyId.Value)))
                .OrderByDescending(v => v.VisitTime)
                .Take(20)
                .ToListAsync();

            RecentOBEntries = await ObPropertyLocation.WithPlace(_context.DigitalOB)
                .Where(o => scopeIds == null || scopeIds.Contains(o.PropertyId))
                .OrderByDescending(o => o.Timestamp)
                .Take(20)
                .ToListAsync();
        
            var portalIds = scopeIds ?? Properties.Select(p => p.Id).ToList();
            if (portalIds.Count > 0)
            {
                var eatDay = KenyaTime.Today();
                var eatStart = PatrolService.FromEat(eatDay);
                var eatEnd = PatrolService.FromEat(eatDay.AddDays(1));
                var onDutyIds = await _context.Attendance.AsNoTracking()
                    .Where(a => a.CheckOutTimestamp == null && a.PropertyId != null && portalIds.Contains(a.PropertyId.Value))
                    .Select(a => a.GuardId).ToListAsync();
                GuardsOnDuty = onDutyIds.Distinct(StringComparer.OrdinalIgnoreCase).Count();
                OpenIncidents = await _context.DigitalOB.CountAsync(o => portalIds.Contains(o.PropertyId) && o.EntryType == "Incident" && o.Status != "Resolved");
                MissedPatrols = await _context.PatrolRounds.CountAsync(r => portalIds.Contains(r.PropertyId) && r.Status == PatrolService.Missed
                    && ((r.ScheduledFor >= eatStart && r.ScheduledFor < eatEnd) || (r.FinishedAt >= eatStart && r.FinishedAt < eatEnd)));
                var handoverSince = DateTime.UtcNow.AddDays(-7);
                PendingHandovers = await _context.ShiftHandovers.CountAsync(h => portalIds.Contains(h.PropertyId) && h.ReviewedAt == null
                    && h.Status != ShiftHandoverService.Submitted && h.ShiftEndUtc >= handoverSince);
                OpenEmergencies = await _context.EmergencyExitRequests.CountAsync(r => r.Status == "Pending" && r.PropertyId != null && portalIds.Contains(r.PropertyId.Value));
                TodayAttendance = await _context.Attendance.CountAsync(a => a.Timestamp >= eatStart && a.Timestamp < eatEnd && a.PropertyId != null && portalIds.Contains(a.PropertyId.Value));

                PostCount = await _context.SecurityPosts.CountAsync(p => p.IsActive && portalIds.Contains(p.PropertyId));
                IncidentsToday = await _context.DigitalOB.CountAsync(o => portalIds.Contains(o.PropertyId) && o.EntryType == "Incident" && o.Timestamp >= eatStart && o.Timestamp < eatEnd);
                LiveRounds = await _context.PatrolRounds.AsNoTracking().Include(r => r.Property)
                    .Where(r => portalIds.Contains(r.PropertyId) && r.Status == PatrolService.InProgress)
                    .OrderByDescending(r => r.StartedAt).Take(12).ToListAsync();
                PendingEmergency = await _context.EmergencyExitRequests.AsNoTracking().Include(r => r.Property)
                    .Where(r => r.Status == "Pending" && r.PropertyId != null && portalIds.Contains(r.PropertyId.Value))
                    .OrderByDescending(r => r.RequestedAt).FirstOrDefaultAsync();
                ObFeed = await _context.DigitalOB.AsNoTracking().Include(d => d.Property)
                    .Where(d => portalIds.Contains(d.PropertyId) && d.EntryType == "Incident")
                    .OrderByDescending(d => d.Timestamp).Take(6).ToListAsync();
                RecentHandovers = await _context.ShiftHandovers.AsNoTracking().Include(h => h.Property)
                    .Where(h => portalIds.Contains(h.PropertyId) && h.SubmittedAt != null)
                    .OrderByDescending(h => h.SubmittedAt).Take(5).ToListAsync();

                var assigns = await _context.ShiftAssignments.AsNoTracking().Include(a => a.GuardUser)
                    .Where(a => portalIds.Contains(a.PropertyId) && a.Date == eatDay).ToListAsync();
                var openGuardIds = await _context.Attendance.AsNoTracking()
                    .Where(a => a.CheckOutTimestamp == null && a.PropertyId != null && portalIds.Contains(a.PropertyId.Value) && a.Timestamp >= eatStart.AddHours(-18))
                    .Select(a => a.GuardId).ToListAsync();
                foreach (var g in assigns.GroupBy(a => a.ShiftName))
                {
                    var users = g.Where(a => a.GuardUser != null).GroupBy(a => a.GuardUserId).Select(x => x.First().GuardUser!).ToList();
                    var windows = g.Select(a => (a.StartTime, a.EndTime)).Distinct().ToList();
                    ShiftCoverage.Add(new ShiftCoverRow
                    {
                        ShiftName = g.Key,
                        Window = windows.Count == 1 ? $"{windows[0].StartTime:hh\\:mm}–{windows[0].EndTime:hh\\:mm}" : "",
                        Rostered = g.Select(a => a.GuardUserId).Distinct().Count(),
                        OnDuty = users.Count(u => openGuardIds.Any(id => OpsSupport.MatchesGuard(OpsSupport.GuardKeys(u), id)))
                    });
                }
            }

            var recentIds = RecentOBEntries.Select(o => o.Id).ToList();
            var oldCutoff = DateTime.UtcNow.AddHours(-24);
            OldUnresolvedOBEntries = await ObPropertyLocation.WithPlace(_context.DigitalOB)
                .Where(o => o.Status != "Resolved" && o.Timestamp < oldCutoff && !recentIds.Contains(o.Id))
                .Where(o => scopeIds == null || scopeIds.Contains(o.PropertyId))
                .OrderBy(o => o.Timestamp)
                .Take(50)
                .ToListAsync();
        }
    }
}
