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
    /// <summary>Supervisor "Guard allocation": Summary / Allocate / Requests / Missing &amp; cover for the properties in the supervisor's scope.</summary>
    [Authorize(Roles = "Supervisor,Admin")]
    [HasPermission(PermissionKeys.RosterAssign)]
    public class AllocationModel : PageModel
    {
        private readonly Security_firm_projectContext _db;
        private readonly IConfiguration _config;
        public AllocationModel(Security_firm_projectContext db, IConfiguration config) { _db = db; _config = config; }

        public GuardAllocationService.Vm Vm { get; set; } = null!;
        public bool NoProperty { get; set; }
        [TempData] public string? Ok { get; set; }
        [TempData] public string? Err { get; set; }

        private string Me => User.FindFirstValue(ClaimTypes.Name) ?? User.Identity?.Name ?? "Unknown";

        private async Task<List<Property>> ScopeAsync()
        {
            var orgId = await ShiftResolver.ResolveOrgIdAsync(_db, User);
            return await (await SupervisorScope.ApplyAsync(_db, User, _db.Properties.Where(s => s.OrganizationId == orgId && s.IsActive))).OrderBy(s => s.Name).ToListAsync();
        }

        public async Task OnGetAsync(int? propertyId, string? tab, string? date, string? status, bool cross, string? missFrom, string? missTo)
        {
            var props = await ScopeAsync();
            var chosen = props.FirstOrDefault(x => x.Id == propertyId);
            // NAN-26: default to the property chosen in the "Viewing" switcher (props is already narrowed to it when one is chosen).
            var viewing = SupervisorView.SelectionFor(Me);
            var p = chosen ?? props.FirstOrDefault(x => x.Id == viewing) ?? props.FirstOrDefault();
            if (p == null) { NoProperty = true; return; }
            var t = GuardAllocationService.NormTab(tab);
            Vm = new GuardAllocationService.Vm
            {
                Host = "supervisor", Property = p, Properties = props, Tab = t,
                AllMode = chosen == null && props.Count > 1, ScopePropertyIds = props.Select(x => x.Id).ToList(), Cross = cross, AllowCross = true,
                Date = GuardAllocationService.ParseDate(date) ?? KenyaTime.Today(),
                PageUrl = "/Supervisor/Allocation", PostUrlFormat = "/Supervisor/Allocation?handler={0}",
                CanRequest = true, CanManageRequests = false, CanEditRequirements = false,
                StatusFilter = t == "requests" ? (string.IsNullOrWhiteSpace(status) ? "Open" : status) : null,
                MissFrom = GuardAllocationService.ParseDate(missFrom), MissTo = GuardAllocationService.ParseDate(missTo),
                Actor = Me, Ok = Ok, Err = Err
            };
            await GuardAllocationService.FillAsync(_db, _config, Vm);
        }

        private IActionResult Back(string? returnUrl, bool ok, string msg)
        {
            if (ok) Ok = msg; else Err = msg;
            return Redirect(GuardAllocationService.SafeReturn(returnUrl, "/Supervisor/Allocation"));
        }

        private async Task<Property?> InScopeAsync(int propertyId)
        {
            if (!await SupervisorScope.CanSeePropertyAsync(_db, User, propertyId)) return null;
            return await _db.Properties.FirstOrDefaultAsync(x => x.Id == propertyId);
        }

        /// <summary>NAN-11 request: number of guards, Permanent / Temporary (keep until endDate) and reason. Shifts and posts are assigned after the guards arrive.</summary>
        public async Task<IActionResult> OnPostRequestAsync(int propertyId, int extra, string? period, DateTime? endDate, string? reason, string? returnUrl)
        {
            var p = await InScopeAsync(propertyId);
            if (p == null) return Forbid();
            var (ok, msg, _) = await GuardAllocationService.CreateRequestAsync(_db, Me, p, "Supervisor", extra, string.Equals(period, "Permanent", StringComparison.OrdinalIgnoreCase), endDate, reason);
            return Back(returnUrl, ok, msg);
        }

        public async Task<IActionResult> OnPostCancelAsync(int id, string? returnUrl)
        {
            var r = await _db.GuardShiftRequests.FirstOrDefaultAsync(x => x.Id == id);
            if (r == null || !await SupervisorScope.CanSeePropertyAsync(_db, User, r.PropertyId)) return Forbid();
            var (ok, msg) = await GuardAllocationService.CancelAsync(_db, Me, r);
            return Back(returnUrl, ok, msg);
        }

        public async Task<IActionResult> OnPostAssignAsync(int propertyId, string? date, string? shift, int[]? guardIds, bool asCover, string? returnUrl, string? warningNote = null)
        {
            if (await InScopeAsync(propertyId) == null) return Forbid();
            if (!DateTime.TryParseExact(date, "yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out var day))
                return Back(returnUrl, false, "Choose a date.");
            var (ok, msg, _) = await ShiftRoster.AssignAsync(_db, User, _config, propertyId, day, shift ?? "", (guardIds ?? Array.Empty<int>()).Distinct().ToList(), asCover, null, warningNote);
            return Back(returnUrl, ok, msg);
        }

        public async Task<IActionResult> OnPostRemoveAsync(int id, string? returnUrl)
        {
            var row = await _db.ShiftAssignments.AsNoTracking().FirstOrDefaultAsync(a => a.Id == id);
            if (row == null || !await SupervisorScope.CanSeePropertyAsync(_db, User, row.PropertyId)) return Forbid();
            var (ok, msg) = await ShiftRoster.RemoveAsync(_db, User, id);
            return Back(returnUrl, ok, msg);
        }
    }
}
