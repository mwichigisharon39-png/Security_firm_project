using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Security_firm_project.Data;
using Security_firm_project.Models;
using Security_firm_project.Services;
using System.Security.Claims;

namespace Security_firm_project.Pages.Supervisor
{
    /// <summary>Check-ins, check-outs, lateness and rostered absences for properties in scope.</summary>
    [Authorize(Roles = "Supervisor,Admin")]
    public class AttendanceModel : PageModel
    {
        private readonly Security_firm_projectContext _db;
        public AttendanceModel(Security_firm_projectContext db) => _db = db;

        public List<Attendance> OnDuty { get; set; } = new();
        public List<Attendance> Recent { get; set; } = new();
        public List<ShiftAssignment> Absences { get; set; } = new();
        public HashSet<int> LateIds { get; set; } = new();
        /// <summary>On-duty check-ins whose outgoing handover has been submitted.</summary>
        public HashSet<int> SubmittedHandoverIds { get; set; } = new();
        /// <summary>Open check-ins that are the incoming guard of a handover not yet accepted or approved (sign-out needs a reason).</summary>
        public HashSet<int> UnacceptedIncomingIds { get; set; } = new();
        /// <summary>Assisted check-in / check-out marks for the rows shown, by attendance id.</summary>
        public Dictionary<int, AssistedCheckIn.Mark> Assist { get; set; } = new();
        /// <summary>Supervisors and site managers given "Assist guard check-in" see the Assist buttons. Property admins do not.</summary>
        public bool CanAssist { get; set; }
        [TempData] public string? StatusMessage { get; set; }
        [TempData] public bool IsSuccess { get; set; }

        public async Task<IActionResult> OnPostSignOutAsync(int id, string? reason)
        {
            var scope = await SupervisorPortal.LoadAsync(_db, User);
            var att = await _db.Attendance.Include(a => a.Property)
                .FirstOrDefaultAsync(a => a.Id == id && a.PropertyId != null && scope.PropertyIds.Contains(a.PropertyId.Value));
            if (att == null)
            {
                StatusMessage = "That check-in is not at a property you cover.";
                IsSuccess = false;
                return RedirectToPage();
            }
            var actor = User.FindFirstValue(ClaimTypes.Email) ?? User.Identity?.Name ?? "supervisor";
            var (ok, msg) = await AttendanceSignOut.CloseForgottenAsync(_db, NullLogger.Instance, att, actor, reason);
            StatusMessage = msg;
            IsSuccess = ok;
            return RedirectToPage();
        }

        public async Task OnGetAsync()
        {
            var scope = await SupervisorPortal.LoadAsync(_db, User);
            var sm = await SiteManagers.ForPrincipalAsync(_db, HttpContext);
            CanAssist = User.IsInRole("Supervisor") && !User.IsInRole("Admin") && (sm == null || sm.Keys.Contains(SiteManagers.AssistCheckIn));
            if (scope.PropertyIds.Count == 0) return;
            var ids = scope.PropertyIds;
            var today = KenyaTime.Today();
            var start = PatrolService.FromEat(today);
            var end = PatrolService.FromEat(today.AddDays(1));
            var recentStart = PatrolService.FromEat(today.AddDays(-6));

            OnDuty = await _db.Attendance.AsNoTracking().Include(a => a.Property)
                .Where(a => a.CheckOutTimestamp == null && a.Timestamp >= Security_firm_project.Services.OnDuty.HardCutUtc() && (a.ExtendedUntilUtc ?? a.PlannedEndUtc ?? a.Timestamp.AddHours(Security_firm_project.Services.OnDuty.FallbackShiftHours)) >= Security_firm_project.Services.OnDuty.GraceCutUtc() && a.PropertyId != null && ids.Contains(a.PropertyId.Value))
                .OrderByDescending(a => a.Timestamp).ToListAsync();
            SubmittedHandoverIds = await AttendanceSignOut.SubmittedOutgoingIdsAsync(_db, OnDuty.Select(a => a.Id));
            UnacceptedIncomingIds = await AttendanceSignOut.UnacceptedIncomingIdsAsync(_db, OnDuty.Select(a => a.Id));
            Recent = await _db.Attendance.AsNoTracking().Include(a => a.Property)
                .Where(a => a.PropertyId != null && ids.Contains(a.PropertyId.Value) && a.Timestamp >= recentStart && a.Timestamp < end)
                .OrderByDescending(a => a.Timestamp).Take(300).ToListAsync();
            LateIds = await SupervisorPortal.LateAttendanceIdsAsync(_db, Recent.Select(a => a.Id).Concat(OnDuty.Select(a => a.Id)), recentStart);

            var todayRows = Recent.Where(a => a.Timestamp >= start).ToList();
            var assigned = await _db.ShiftAssignments.AsNoTracking().Include(a => a.GuardUser).Include(a => a.Property)
                .Where(a => ids.Contains(a.PropertyId) && a.Date >= today && a.Date < today.AddDays(1)).ToListAsync();
            Absences = assigned.Where(s => s.GuardUser != null && !todayRows.Any(a => a.PropertyId == s.PropertyId && SupervisorPortal.MatchesGuard(s.GuardUser, a.GuardId))).ToList();
            Assist = await AssistedCheckIn.MarksAsync(_db, OnDuty.Concat(Recent));
        }
    }
}
