using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;
using Security_firm_project.Data;
using Security_firm_project.Models;
using Security_firm_project.Services;

namespace Security_firm_project.Pages.Patrol
{
    /// <summary>Printable QR sheet for a site's checkpoints (QR images generated server-side with QRCoder).</summary>
    [Authorize(Roles = "Admin,Supervisor,Office")]
[HasPermission(PermissionKeys.PatrolConfigure)]
    public class QrSheetModel : PageModel
    {
        private readonly Security_firm_projectContext _db;
        public QrSheetModel(Security_firm_projectContext db) { _db = db; }

        public Site? Site { get; set; }
        public List<(PatrolCheckpoint Cp, string Qr)> Items { get; set; } = new();

        public async Task<IActionResult> OnGetAsync(int siteId, int? cp)
        {
            var site = await _db.Site.FirstOrDefaultAsync(s => s.Id == siteId);
            if (!_db.IsInCurrentTenant(site) || !await SupervisorScope.CanSeeSiteAsync(_db, User, siteId)) return Forbid();
            Site = site;
            var q = _db.PatrolCheckpoints.AsNoTracking().Where(c => c.SiteId == siteId && (cp == null ? c.IsActive : c.Id == cp));
            foreach (var c in await q.OrderBy(c => c.SortOrder).ThenBy(c => c.Name).ToListAsync())
                Items.Add((c, PatrolService.QrDataUri(PatrolService.ScanUrl(Request, c.Token), 8)));
            return Page();
        }
    }
}
