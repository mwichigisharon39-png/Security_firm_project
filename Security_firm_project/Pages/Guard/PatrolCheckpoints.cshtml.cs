using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;
using Security_firm_project.Data;
using Security_firm_project.Models;

namespace Security_firm_project.Pages.Guard
{
    [Authorize(Roles = "Guard")]
    public class PatrolCheckpointsModel : PageModel
    {
        private readonly Security_firm_projectContext _db;
        public PatrolCheckpointsModel(Security_firm_projectContext db) => _db = db;

        public GuardPatrolData Data { get; set; } = new();
        /// <summary>Checkpoint id -> time scanned, for the guard's open patrol only.</summary>
        public Dictionary<int, DateTime> Scanned { get; set; } = new();

        public async Task OnGetAsync()
        {
            Data = await GuardPatrolData.LoadAsync(_db, User);
            if (Data.OpenRound is PatrolRound r)
                Scanned = (await _db.PatrolScans.AsNoTracking()
                        .Where(s => s.PatrolRoundId == r.Id && s.PatrolCheckpointId != null).ToListAsync())
                    .GroupBy(s => s.PatrolCheckpointId!.Value).ToDictionary(g => g.Key, g => g.First().ScannedAt);
        }
    }
}