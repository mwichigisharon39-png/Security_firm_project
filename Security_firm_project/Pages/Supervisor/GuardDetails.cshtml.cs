using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;
using Security_firm_project.Data;
using Security_firm_project.Models;
using Security_firm_project.Services;

namespace Security_firm_project.Pages.Supervisor
{
    /// <summary>
    /// Read-only guard details + next of kin for supervisors. Limited to guards in the supervisor's
    /// organization who are assigned to, or currently checked in at, one of the supervisor's properties.
    /// </summary>
    [Authorize(Roles = "Supervisor")]
    public class GuardDetailsModel : PageModel
    {
        private readonly Security_firm_projectContext _db;
        public GuardDetailsModel(Security_firm_projectContext db) { _db = db; }

        public User? Guard { get; set; }
        public GuardNextOfKin? NextOfKin { get; set; }
        /// <summary>The ?guard= key the page was opened with (posted back by the next-of-kin reveal).</summary>
        public string? GuardKey { get; set; }
        /// <summary>Guard photos: result of Add / Replace photo (set by /GuardPhotos/{id}/profile).</summary>
        [TempData] public string? StatusMessage { get; set; }
        [TempData] public bool IsSuccess { get; set; }
        /// <summary>NAN-43: off days &amp; leave (editable when the guard is assigned to one of the supervisor's properties).</summary>
        public GuardTimeOffService.Vm? OffDays { get; set; }

        private string Me => User.FindFirstValue(ClaimTypes.Name) ?? User.Identity?.Name ?? "";

        public async Task<IActionResult> OnGetAsync(string? guard)
        {
            var g = await FindScopedGuardAsync(guard);
            if (g == null) return NotFound();
            Guard = g;
            GuardKey = guard;
            NextOfKin = await _db.GuardNextOfKin.FirstOrDefaultAsync(k => k.UserId == g.Id);
            var q = "&guard=" + Uri.EscapeDataString(guard ?? "");
            OffDays = await GuardTimeOffService.LoadAsync(_db, g, "/Supervisor/GuardDetails?handler=OffDays" + q, "/Supervisor/GuardDetails?handler=LeaveAdd" + q,
                "/Supervisor/GuardDetails?handler=LeaveCancel" + q, null);
            OffDays.CanEdit = await CoversGuardAsync(g);
            return Page();
        }

        // NAN-43: weekly off days and leave. Only for a guard assigned to one of the supervisor's properties.
        public async Task<IActionResult> OnPostOffDaysAsync(string? guard, string[]? days) =>
            await OffDaysActionAsync(guard, g => GuardTimeOffService.SaveOffDaysAsync(_db, g, days, Me));

        public async Task<IActionResult> OnPostLeaveAddAsync(string? guard, string? type, string? start, string? end, string? note) =>
            await OffDaysActionAsync(guard, g => GuardTimeOffService.AddLeaveAsync(_db, g, type, start, end, note, Me));

        public async Task<IActionResult> OnPostLeaveCancelAsync(string? guard, int timeOffId) =>
            await OffDaysActionAsync(guard, g => GuardTimeOffService.CancelLeaveAsync(_db, g, timeOffId, Me));

        private async Task<IActionResult> OffDaysActionAsync(string? guard, Func<User, Task<(bool Ok, string Message)>> act)
        {
            var g = await FindScopedGuardAsync(guard);
            if (g == null) return NotFound();
            if (!await CoversGuardAsync(g)) { StatusMessage = "Only the supervisor of the guard's own property can change off days and leave."; IsSuccess = false; }
            else (IsSuccess, StatusMessage) = await act(g);
            return Redirect("/Supervisor/GuardDetails?guard=" + Uri.EscapeDataString(guard ?? "") + "#off-days");
        }

        private async Task<bool> CoversGuardAsync(User g)
        {
            var (_, properties) = await IncidentAssignment.SupervisorScopeAsync(_db, Me);
            return g.AssignedPropertyId is int ap && properties.Any(p => p.Id == ap);
        }

        /// <summary>
        /// POST ?handler=RevealNok: full next-of-kin phone / email / address for the "Reveal" button.
        /// Same scope check as the page; the ID number stays masked for supervisors. Audited (no values logged).
        /// </summary>
        public async Task<IActionResult> OnPostRevealNokAsync(string? guard)
        {
            Response.Headers["Cache-Control"] = "no-store";
            var g = await FindScopedGuardAsync(guard);
            var k = g == null ? null : await _db.GuardNextOfKin.AsNoTracking().FirstOrDefaultAsync(x => x.UserId == g.Id);
            if (g == null || k == null) return NotFound(new { ok = false });
            _db.AuditLogs.Add(new AuditLog { Actor = Me, Category = "Supervision", Action = "Next of Kin Viewed",
                Detail = $"Next-of-kin contact details shown for guard {g.Username ?? g.Email}", Status = "Success", Timestamp = DateTime.UtcNow });
            await _db.SaveChangesAsync();
            return new JsonResult(NextOfKinMasking.RevealPayload(k));
        }

        /// <summary>Guard in the supervisor's org who is assigned to, or checked in at, one of the supervisor's properties; else null.</summary>
        private async Task<User?> FindScopedGuardAsync(string? guard)
        {
            var key = (guard ?? "").Trim().ToLower();
            var (sup, properties) = await IncidentAssignment.SupervisorScopeAsync(_db, Me);
            if (sup?.OrganizationId == null || key.Length == 0 || properties.Count == 0) return null;

            var local = key.Contains('@') ? key.Split('@')[0] : key;
            var g = await _db.Users.FirstOrDefaultAsync(u => u.Role == "Guard" && u.OrganizationId == sup.OrganizationId &&
                ((u.Username != null && (u.Username.ToLower() == key || u.Username.ToLower() == local)) ||
                 (u.Email != null && u.Email.ToLower() == key)));
            if (g == null) return null;

            var propertyIds = properties.Select(s => s.Id).ToList();
            var ids = new[] { g.Username?.ToLower(), g.Email?.ToLower(), GuardIdentity.CanonicalId(g)?.ToLower() }
                .Where(x => !string.IsNullOrEmpty(x)).Select(x => x!).ToList();
            var assignedHere = g.AssignedPropertyId != null && propertyIds.Contains(g.AssignedPropertyId.Value);
            var onPropertyHere = !assignedHere && await _db.Attendance.AnyAsync(a => a.PropertyId != null && propertyIds.Contains(a.PropertyId.Value)
                                 && a.CheckOutTimestamp == null && a.Timestamp >= OnDuty.HardCutUtc() && (a.ExtendedUntilUtc ?? a.PlannedEndUtc ?? a.Timestamp.AddHours(OnDuty.FallbackShiftHours)) >= OnDuty.GraceCutUtc() && ids.Contains(a.GuardId.ToLower()));
            return assignedHere || onPropertyHere ? g : null;
        }
    }
}