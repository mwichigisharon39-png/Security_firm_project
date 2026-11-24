using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;
using Security_firm_project.Data;
using Security_firm_project.Services;

namespace Security_firm_project.Pages.Patrol
{
    /// <summary>
    /// Target of the printed QR (…/Patrol/Scan?t=CODE) when it is scanned with the phone's own camera app.
    /// Guards: the page grabs a silent GPS fix and posts the code into their open round, then returns to /Patrol/Run.
    /// Admins/supervisors: opens the checkpoint's property in Routes &amp; checkpoints.
    /// </summary>
    [Authorize(Roles = "Guard,Admin,Supervisor")]
    public class ScanModel : PageModel
    {
        private readonly Security_firm_projectContext _db;
        public ScanModel(Security_firm_projectContext db) { _db = db; }

        public string Code { get; set; } = "";
        public int? RoundId { get; set; }
        public string? CheckpointName { get; set; }

        public async Task<IActionResult> OnGetAsync(string? t)
        {
            Code = PatrolService.ParseToken(t);
            var cp = Code.Length == 0 ? null : await _db.PatrolCheckpoints.AsNoTracking().FirstOrDefaultAsync(c => c.Token == Code);
            if (!User.IsInRole("Guard"))
                return cp == null ? Redirect("/Patrol/Routes") : Redirect($"/Patrol/Routes?propertyId={cp.PropertyId}#checkpoints");
            CheckpointName = cp?.Name;
            var me = await GuardIdentity.FindGuardAsync(_db, User.FindFirstValue(ClaimTypes.Name));
            var round = me == null ? null : await PatrolScanService.OpenRoundForGuardAsync(_db, me);
            if (round == null)
            {
                TempData["Msg"] = cp == null ? "That code is not a patrol checkpoint." : $"Start a patrol first, then scan \"{cp.Name}\" again.";
                return Redirect("/Patrol/Run");
            }
            RoundId = round.Id;
            return Page();
        }
    }
}
