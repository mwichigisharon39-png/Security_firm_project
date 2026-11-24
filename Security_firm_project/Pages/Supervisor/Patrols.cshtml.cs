using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;
using Security_firm_project.Data;
using Security_firm_project.Models;
using Security_firm_project.Services;

namespace Security_firm_project.Pages.Supervisor
{
    /// <summary>Read-only patrol rounds for properties in scope: in progress, done, and missed.</summary>
    [Authorize(Roles = "Supervisor,Admin")]
    public class PatrolsModel : PageModel
    {
        private readonly Security_firm_projectContext _db;
        public PatrolsModel(Security_firm_projectContext db) => _db = db;
        public List<PatrolRound> Rounds { get; set; } = new();

        public async Task OnGetAsync()
        {
            var scope = await SupervisorPortal.LoadAsync(_db, User);
            if (scope.PropertyIds.Count == 0) return;
            var since = DateTime.UtcNow.AddDays(-2);
            var ids = scope.PropertyIds;
            var rows = await _db.PatrolRounds.AsNoTracking().Include(r => r.Property)
                .Where(r => ids.Contains(r.PropertyId) &&
                    (r.Status == PatrolService.InProgress || r.ScheduledFor >= since || r.StartedAt >= since || r.FinishedAt >= since))
                .OrderByDescending(r => r.Id).Take(200).ToListAsync();
            Rounds = rows.OrderByDescending(r => r.Status == PatrolService.InProgress)
                .ThenByDescending(r => r.StartedAt ?? r.ScheduledFor).ToList();
        }
    }
}
