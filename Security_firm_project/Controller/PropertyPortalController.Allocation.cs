using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Security_firm_project.Models;
using Security_firm_project.Services;

namespace Security_firm_project.Controllers
{
    /// <summary>Property portal "Guard allocation" (Summary / Allocate / Requests / Missing &amp; cover) for the property admin.</summary>
    public partial class PropertyPortalController
    {
        private const string GaPath = "/shifts/guard-allocation";

        [HttpGet("/nanosec/{company}/{slug}/shifts/guard-allocation")]
        public async Task<IActionResult> PaGuardAllocation(string slug, string? tab, string? date, string? status, string? missFrom, string? missTo)
        {
            var (c, fail) = await PaAsync(slug, "shifts-guards", "Guard allocation");
            if (c == null) return fail!;
            var t = GuardAllocationService.NormTab(tab);
            var vm = new GuardAllocationService.Vm
            {
                Host = "portal", Property = c.P, Properties = c.Properties, Tab = t,
                Date = GuardAllocationService.ParseDate(date) ?? KenyaTime.Today(),
                PageUrl = c.Base + GaPath, PostUrlFormat = c.Base + GaPath + "/{0}",
                CanRequest = true, CanManageRequests = false, CanEditRequirements = false,
                StatusFilter = t == "requests" ? (string.IsNullOrWhiteSpace(status) ? "Open" : status) : null,
                MissFrom = GuardAllocationService.ParseDate(missFrom), MissTo = GuardAllocationService.ParseDate(missTo),
                Actor = DisplayName(c.U), Ok = TempData["PaOk"] as string, Err = TempData["PaErr"] as string
            };
            await GuardAllocationService.FillAsync(_db, PaConfig, vm);
            return View("Admin/GuardAllocation", vm);
        }

        private IActionResult GaBack(PaCtx c, string? returnUrl, bool ok, string msg)
        {
            TempData[ok ? "PaOk" : "PaErr"] = msg;
            return Redirect(GuardAllocationService.SafeReturn(returnUrl, c.Base + GaPath));
        }

        [HttpPost("/nanosec/{company}/{slug}/shifts/guard-allocation/request")]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> PaGaRequest(string slug, int extra, string? period, DateTime? endDate, string? reason, string? returnUrl)
        {
            var (c, fail) = await PaAsync(slug, "shifts-guards", "Guard allocation");
            if (c == null) return fail!;
            var (ok, msg, _) = await GuardAllocationService.CreateRequestAsync(_db, DisplayName(c.U), c.P, "PropertyAdmin", extra, string.Equals(period, "Permanent", StringComparison.OrdinalIgnoreCase), endDate, reason);
            return GaBack(c, returnUrl, ok, msg);
        }

        [HttpPost("/nanosec/{company}/{slug}/shifts/guard-allocation/cancel")]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> PaGaCancel(string slug, int id, string? returnUrl)
        {
            var (c, fail) = await PaAsync(slug, "shifts-guards", "Guard allocation");
            if (c == null) return fail!;
            var r = await _db.GuardShiftRequests.FirstOrDefaultAsync(x => x.Id == id && x.PropertyId == c.P.Id);
            if (r == null) return GaBack(c, returnUrl, false, "Request not found at this property.");
            var (ok, msg) = await GuardAllocationService.CancelAsync(_db, DisplayName(c.U), r);
            return GaBack(c, returnUrl, ok, msg);
        }

        [HttpPost("/nanosec/{company}/{slug}/shifts/guard-allocation/assign")]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> PaGaAssign(string slug, string? date, string? shift, int[]? guardIds, bool asCover, string? returnUrl)
        {
            var (c, fail) = await PaAsync(slug, "shifts-guards", "Guard allocation");
            if (c == null) return fail!;
            if (!DateTime.TryParseExact(date, "yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out var day))
                return GaBack(c, returnUrl, false, "Choose a date.");
            var today = KenyaTime.Today();
            if (day < today.AddDays(-1) || day > today.AddDays(90)) return GaBack(c, returnUrl, false, "Allocate from yesterday up to 90 days ahead.");
            var ids = (guardIds ?? Array.Empty<int>()).Distinct().ToList();
            var tied = await TiedGuardsAsync(c);
            if (ids.Any(i => !tied.Any(g => g.Id == i)))
                return GaBack(c, returnUrl, false, "Only guards already working at this property can be allocated here. Request more guards from operations.");
            var (ok, msg, _) = await ShiftRoster.AssignAsync(_db, User, PaConfig, c.P.Id, day, shift ?? "", ids, asCover, null);
            return GaBack(c, returnUrl, ok, msg);
        }

        [HttpPost("/nanosec/{company}/{slug}/shifts/guard-allocation/remove")]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> PaGaRemove(string slug, int id, string? returnUrl)
        {
            var (c, fail) = await PaAsync(slug, "shifts-guards", "Guard allocation");
            if (c == null) return fail!;
            if (!await _db.ShiftAssignments.AnyAsync(a => a.Id == id && a.PropertyId == c.P.Id)) return GaBack(c, returnUrl, false, "That roster entry is not at this property.");
            var (ok, msg) = await ShiftRoster.RemoveAsync(_db, User, id);
            return GaBack(c, returnUrl, ok, msg);
        }
    }
}
