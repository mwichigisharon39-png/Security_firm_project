using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;
using Security_firm_project.Data;
using Security_firm_project.Models;
using Security_firm_project.Services;

namespace Security_firm_project.Pages.Handovers
{
    /// <summary>One handover: summary, both checklists, timings; sign-off for supervisors (scoped) and admins; read-only for clients and guards.</summary>
    [Authorize(Roles = "Admin,SuperAdmin,Supervisor,Client,Guard,OpsAdmin")]
    public class DetailModel : PageModel
    {
        private readonly Security_firm_projectContext _db;
        public DetailModel(Security_firm_projectContext db) { _db = db; }

        public ShiftHandover? H { get; set; }
        public HandoverPendingWork Work { get; set; } = new();
        public bool CanSignOff => ShiftHandoverService.CanSignOff(User) && !User.IsInRole("Client") && !User.IsInRole("Guard");
        public string? CoverUrl { get; set; }
        public ShiftHandoverService.ViaPanelVm? Via { get; set; }
        /// <summary>NAN-43: "Extend shift" for the outgoing guard on a no-relief alert.</summary>
        public ShiftExtension.FormVm? Extend { get; set; }
        [TempData] public string? StatusMessage { get; set; }

        public async Task<IActionResult> OnGetAsync(int id)
        {
            if (OpsAccess.IsOpsAdmin(User) && !User.IsInRole("Admin")) return Redirect($"/Ops/Handovers/{id}");
            H = await (await ShiftHandoverService.VisibleAsync(_db, User)).FirstOrDefaultAsync(h => h.Id == id);
            if (H == null) return NotFound();
            Work = (await SupervisorPortal.HandoverWorkAsync(_db, new[] { H.Id })).GetValueOrDefault(H.Id) ?? new HandoverPendingWork();
            if (ShiftHandoverService.IsVia(H) && CanSignOff && ShiftHandoverService.IsHeldStatus(H.Status))
                Via = new ShiftHandoverService.ViaPanelVm { H = H, CanAct = await ShiftHandoverService.CanHandleAsync(_db, User, H) == null,
                    Options = await ShiftHandoverService.SubstituteOptionsAsync(_db, User, H), ReturnUrl = $"/Handovers/Detail?id={H.Id}" };
            if (H.Status == ShiftHandoverService.NoRelief && CanSignOff)
            {
                var (d, n) = await ShiftHandoverService.NextShiftAsync(_db, H.OrganizationId, H);
                CoverUrl = $"/Roster?propertyId={H.PropertyId}&shiftName={Uri.EscapeDataString(n)}&date={d:yyyy-MM-dd}";
                if (User.IsInRole("Supervisor") || User.IsInRole("Admin") || OpsAccess.IsOpsAdmin(User))
                    Extend = await ShiftExtension.OutgoingFormAsync(_db, H, $"/Handovers/Detail?id={H.Id}");
            }
            return Page();
        }

        public async Task<IActionResult> OnPostOverrideAsync(int id, string? reason, string? returnUrl, [FromServices] ILogger<DetailModel> logger)
        {
            var h = await (await ShiftHandoverService.VisibleAsync(_db, User)).FirstOrDefaultAsync(x => x.Id == id);
            if (h == null || !CanSignOff) return NotFound();
            var (_, msg) = await ShiftHandoverService.OverrideAsync(_db, logger, User, h, reason);
            StatusMessage = msg;
            if (!string.IsNullOrEmpty(returnUrl) && Url.IsLocalUrl(returnUrl)) return LocalRedirect(returnUrl);
            return RedirectToPage(new { id });
        }

        /// <summary>NAN-21: first supervisor to acknowledge holds the supervisor-held handover (optionally picking the substitute).</summary>
        public async Task<IActionResult> OnPostAcknowledgeAsync(int id, int? substituteUserId, string? returnUrl, [FromServices] ILogger<DetailModel> logger)
        {
            var h = await (await ShiftHandoverService.VisibleAsync(_db, User)).FirstOrDefaultAsync(x => x.Id == id);
            if (h == null || !CanSignOff) return NotFound();
            var (_, msg) = await ShiftHandoverService.AcknowledgeAsync(_db, logger, User, h, substituteUserId);
            StatusMessage = msg;
            if (!string.IsNullOrEmpty(returnUrl) && Url.IsLocalUrl(returnUrl)) return LocalRedirect(returnUrl);
            return RedirectToPage(new { id });
        }

        /// <summary>NAN-21: pick (or change) the substitute once the handover is held.</summary>
        public async Task<IActionResult> OnPostAssignSubstituteAsync(int id, int? substituteUserId, string? returnUrl, [FromServices] ILogger<DetailModel> logger)
        {
            var h = await (await ShiftHandoverService.VisibleAsync(_db, User)).FirstOrDefaultAsync(x => x.Id == id);
            if (h == null || !CanSignOff) return NotFound();
            var (_, msg) = substituteUserId is int sid && sid > 0
                ? await ShiftHandoverService.AssignSubstituteAsync(_db, logger, User, h, sid)
                : (false, "Pick a substitute.");
            StatusMessage = msg;
            if (!string.IsNullOrEmpty(returnUrl) && Url.IsLocalUrl(returnUrl)) return LocalRedirect(returnUrl);
            return RedirectToPage(new { id });
        }

        public async Task<IActionResult> OnPostSignOffAsync(int id, string? note, string? returnUrl)
        {
            var h = await (await ShiftHandoverService.VisibleAsync(_db, User)).FirstOrDefaultAsync(x => x.Id == id);
            if (h == null || !CanSignOff) return NotFound();
            var (_, msg) = await ShiftHandoverService.SignOffAsync(_db, User, h, note);
            StatusMessage = msg;
            if (!string.IsNullOrEmpty(returnUrl) && Url.IsLocalUrl(returnUrl)) return LocalRedirect(returnUrl);
            return RedirectToPage(new { id });
        }
    }
}
