using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;
using Security_firm_project.Data;
using Security_firm_project.Models;
using Security_firm_project.Services;

namespace Security_firm_project.Pages.Patrol
{
    /// <summary>Printable QR sheet for a property's checkpoints (QR images generated server-side with QRCoder).</summary>
    [Authorize(Roles = "Admin,Supervisor,Office")]
[HasPermission(PermissionKeys.PatrolConfigure)]
    public class QrSheetModel : PageModel
    {
        private readonly Security_firm_projectContext _db;
        public QrSheetModel(Security_firm_projectContext db) { _db = db; }

        public Property? Property { get; set; }
        public List<(PatrolCheckpoint Cp, string Qr)> Items { get; set; } = new();
        public Dictionary<int, SecurityPost> CheckpointPosts { get; set; } = new();

        public async Task<IActionResult> OnGetAsync(int propertyId, int? cp)
        {
            var property = await _db.Properties.FirstOrDefaultAsync(s => s.Id == propertyId);
            if (!_db.IsInCurrentTenant(property) || !await SupervisorScope.CanSeePropertyAsync(_db, User, propertyId)) return Forbid();
            Property = property;
            var q = _db.PatrolCheckpoints.AsNoTracking().Where(c => c.PropertyId == propertyId && (cp == null ? c.IsActive : c.Id == cp));
            foreach (var c in await q.OrderBy(c => c.SortOrder).ThenBy(c => c.Name).ToListAsync())
                Items.Add((c, PatrolService.QrDataUri(PatrolService.ScanUrl(Request, c.Token), 8)));
            CheckpointPosts = await PatrolPostLinks.PostsByCheckpointAsync(_db, Items.Select(i => i.Cp.Id));
            return Page();
        }
    }
}
