using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;
using Security_firm_project.Data;
using Security_firm_project.Models;
using Security_firm_project.Services;

namespace Security_firm_project.Pages.Patrol
{
    /// <summary>One round in detail (admins / supervisors in scope): each checkpoint, how and when it was checked, notes, photos, OB link.</summary>
    [Authorize(Roles = "Admin,Supervisor,Office")]
[HasPermission(PermissionKeys.PatrolConfigure)]
    public class RoundModel : PageModel
    {
        private readonly Security_firm_projectContext _db;
        public RoundModel(Security_firm_projectContext db) { _db = db; }

        public PatrolRound Round { get; set; } = null!;
        public Property? Property { get; set; }
        public List<PatrolCheckpoint> Points { get; set; } = new();
        public List<PatrolScan> Scans { get; set; } = new();

        public async Task<IActionResult> OnGetAsync(int id)
        {
            var r = await _db.PatrolRounds.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id);
            if (r == null) return NotFound();
            Property = await _db.Properties.AsNoTracking().FirstOrDefaultAsync(s => s.Id == r.PropertyId);
            if (!_db.IsInCurrentTenant(Property) || !await SupervisorScope.CanSeePropertyAsync(_db, User, r.PropertyId)) return Forbid();
            Round = r;
            Points = await PatrolService.RoutePointsAsync(_db, r.PatrolRouteId, r.PropertyId);
            Scans = await _db.PatrolScans.AsNoTracking().Where(s => s.PatrolRoundId == id).OrderBy(s => s.ScannedAt).ToListAsync();

            // Opening an alert's link marks this round's patrol alerts read for the viewer.
            var prefix = $"/Patrol/Round?id={id}#";
            if (User.IsInRole("Admin"))
            {
                var org = EmergencyExitService.OrgId(User);
                await _db.AdminNotifications.Where(n => n.OrganizationId == org && n.Type == PatrolService.NotifType && n.ReadAt == null && n.Link != null && n.Link.StartsWith(prefix))
                    .ExecuteUpdateAsync(u => u.SetProperty(n => n.ReadAt, DateTime.UtcNow).SetProperty(n => n.ReadBy, EmergencyExitService.Trunc(User.Identity?.Name ?? "admin", 120)));
            }
            else
            {
                var me = await SupervisorScope.FindAsync(_db, User.Identity?.Name);
                if (me != null)
                    await _db.UserNotifications.Where(n => n.UserId == me.Id && n.Type == PatrolService.NotifType && n.ReadAt == null && n.Link != null && n.Link.StartsWith(prefix))
                        .ExecuteUpdateAsync(u => u.SetProperty(n => n.ReadAt, DateTime.UtcNow));
            }
            return Page();
        }
    }
}
