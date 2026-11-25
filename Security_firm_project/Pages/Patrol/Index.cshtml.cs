using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;
using Security_firm_project.Data;
using Security_firm_project.Models;
using Security_firm_project.Services;

namespace Security_firm_project.Pages.Patrol
{
    /// <summary>Live patrols: one card per property in scope with active rounds (progress, green/amber/red), last round, next slot.
    /// Admins and supervisors can start a round for a guard, reassign an open round, or close it.</summary>
    [Authorize(Roles = "Admin,Supervisor,Office")]
[HasPermission(PermissionKeys.PatrolConfigure)]
    public class IndexModel : PageModel
    {
        private readonly Security_firm_projectContext _db;
        private readonly ILogger<IndexModel> _logger;
        public IndexModel(Security_firm_projectContext db, ILogger<IndexModel> logger) { _db = db; _logger = logger; }

        public PatrolFilter F { get; set; } = new();

        public record ActiveRound(PatrolRound Round, int Done, string Color, int ElapsedMin, int AllowedMin);
        public class PropertyCard
        {
            public Property Property { get; set; } = null!;
            public List<ActiveRound> Active { get; set; } = new();
            public PatrolRound? Last { get; set; }
            public DateTime? NextSlot { get; set; }
            public string? NextRoute { get; set; }
            public int RoutesCount { get; set; }
            public int TodayTotal { get; set; }
            public int TodayOk { get; set; }
            public int TodayProblems { get; set; }
            public string Color { get; set; } = "secondary";
        }

        public List<PropertyCard> Cards { get; set; } = new();
        public List<PatrolRoute> Routes { get; set; } = new();
        public List<User> Guards { get; set; } = new();
        [TempData] public string? Msg { get; set; }
        [TempData] public bool MsgOk { get; set; }

        public async Task OnGetAsync()
        {
            await TryUpdateModelAsync(F, "");
            var propertyIds = await F.LoadAsync(_db, User);
            var properties = F.Properties.Where(s => propertyIds.Contains(s.Id)).ToList();
            var orgId = await ShiftResolver.ResolveOrgIdAsync(_db, User);
            var clock = await PatrolService.ClockAsync(_db, orgId);
            var now = DateTime.UtcNow;
            var todayStart = PatrolService.FromEat(PatrolService.ToEat(now).Date);

            Routes = await _db.PatrolRoutes.AsNoTracking().Where(r => propertyIds.Contains(r.PropertyId) && r.IsActive).OrderBy(r => r.Name).ToListAsync();
            Guards = await PatrolService.GuardsForPropertiesAsync(_db, orgId, F.Properties);
            var open = await _db.PatrolRounds.AsNoTracking().Where(r => propertyIds.Contains(r.PropertyId) && r.Status == PatrolService.InProgress).ToListAsync();
            var openIds = open.Select(r => r.Id).ToList();
            var doneMap = (await _db.PatrolScans.AsNoTracking().Where(s => openIds.Contains(s.PatrolRoundId) && s.PatrolCheckpointId != null)
                    .Select(s => new { s.PatrolRoundId, s.PatrolCheckpointId }).Distinct().ToListAsync())
                .GroupBy(x => x.PatrolRoundId).ToDictionary(g => g.Key, g => g.Count());
            var today = await _db.PatrolRounds.AsNoTracking()
                .Where(r => propertyIds.Contains(r.PropertyId) && r.Status != PatrolService.InProgress && (r.StartedAt ?? r.ScheduledFor) >= todayStart)
                .ToListAsync();
            var lastByProperty = (await _db.PatrolRounds.AsNoTracking()
                    .Where(r => propertyIds.Contains(r.PropertyId) && r.Status != PatrolService.InProgress)
                    .OrderByDescending(r => r.FinishedAt).Take(500).ToListAsync())
                .GroupBy(r => r.PropertyId).ToDictionary(g => g.Key, g => g.First());

            foreach (var s in properties)
            {
                var card = new PropertyCard { Property = s };
                foreach (var r in open.Where(r => r.PropertyId == s.Id))
                {
                    var done = doneMap.GetValueOrDefault(r.Id);
                    var allowed = Math.Max(1, PatrolService.AllowedFor(r));
                    var elapsed = r.StartedAt.HasValue ? (int)(now - r.StartedAt.Value).TotalMinutes : 0;
                    var color = r.DueAt.HasValue && now > r.DueAt.Value ? "danger" : elapsed >= allowed * 0.75 ? "warning" : "success";
                    card.Active.Add(new ActiveRound(r, done, color, elapsed, allowed));
                }
                card.Last = lastByProperty.GetValueOrDefault(s.Id);
                var propertyRoutes = Routes.Where(r => r.PropertyId == s.Id).ToList();
                card.RoutesCount = propertyRoutes.Count;
                foreach (var r in propertyRoutes)
                {
                    var n = PatrolService.NextSlot(r, clock, now);
                    if (n.HasValue && (card.NextSlot == null || n < card.NextSlot)) { card.NextSlot = n; card.NextRoute = r.Name; }
                }
                var t = today.Where(r => r.PropertyId == s.Id).ToList();
                card.TodayTotal = t.Count;
                card.TodayOk = t.Count(r => r.Status == PatrolService.Completed);
                card.TodayProblems = t.Count(r => PatrolService.ProblemStatuses.Contains(r.Status));
                card.Color = card.Active.Any(a => a.Color == "danger") ? "danger"
                    : card.Active.Any(a => a.Color == "warning") ? "warning"
                    : card.Active.Any() ? "success"
                    : card.Last == null ? "secondary"
                    : card.Last.Status == PatrolService.Completed ? "success"
                    : card.Last.Status is PatrolService.Missed or PatrolService.Abandoned ? "danger" : "warning";
                Cards.Add(card);
            }
            Cards = Cards.OrderByDescending(c => c.Active.Count).ThenBy(c => c.Property.Name).ToList();
        }

        private async Task<User?> GuardInOrgAsync(int guardUserId)
        {
            var orgId = await ShiftResolver.ResolveOrgIdAsync(_db, User);
            return await _db.Users.FirstOrDefaultAsync(u => u.Id == guardUserId && u.Role == "Guard" && u.OrganizationId == orgId);
        }

        private string Actor => User.Identity?.Name ?? "staff";

        public async Task<IActionResult> OnPostStartAsync(int routeId, int guardUserId)
        {
            var route = await _db.PatrolRoutes.FirstOrDefaultAsync(r => r.Id == routeId && r.IsActive);
            var property = route == null ? null : await _db.Properties.FirstOrDefaultAsync(s => s.Id == route.PropertyId);
            if (route == null || !_db.IsInCurrentTenant(property) || !await SupervisorScope.CanSeePropertyAsync(_db, User, property!.Id)) return Forbid();
            var guard = await GuardInOrgAsync(guardUserId);
            if (guard == null) { Msg = "Pick a guard from your company."; return RedirectToPage(); }
            var gid = GuardIdentity.CanonicalId(guard);
            if (await _db.PatrolRounds.AnyAsync(r => r.Status == PatrolService.InProgress && (r.GuardUserId == guard.Id || r.GuardId == gid)))
            { Msg = $"{gid} already has a patrol in progress. Reassign or close it first."; return RedirectToPage(); }

            var round = await PatrolService.NewRoundAsync(_db, route, property, guard, Actor);
            _db.PatrolRounds.Add(round);
            await _db.SaveChangesAsync();
            GuardNotifications.Add(_db, guard, "PatrolAssigned", $"{Actor} started patrol \"{route.Name}\" at {property.Name} for you. Open Patrol to scan the checkpoints.", "/Patrol/Run");
            EmergencyExitService.Audit(_db, Actor, "Patrol Started For Guard", $"Patrol round \"{route.Name}\" at {property.Name} for {gid}.");
            await _db.SaveChangesAsync();
            Msg = $"Patrol \"{route.Name}\" started for {gid}."; MsgOk = true;
            return RedirectToPage();
        }

        public async Task<IActionResult> OnPostReassignAsync(int roundId, int guardUserId)
        {
            var round = await _db.PatrolRounds.FirstOrDefaultAsync(r => r.Id == roundId && r.Status == PatrolService.InProgress);
            if (round == null || !await SupervisorScope.CanSeePropertyAsync(_db, User, round.PropertyId)) return Forbid();
            var guard = await GuardInOrgAsync(guardUserId);
            if (guard == null) { Msg = "Pick a guard from your company."; return RedirectToPage(); }
            var gid = GuardIdentity.CanonicalId(guard);
            if (await _db.PatrolRounds.AnyAsync(r => r.Id != round.Id && r.Status == PatrolService.InProgress && (r.GuardUserId == guard.Id || r.GuardId == gid)))
            { Msg = $"{gid} already has another patrol in progress."; return RedirectToPage(); }
            var old = round.GuardId;
            round.GuardId = gid; round.GuardUserId = guard.Id;
            round.Notes = EmergencyExitService.Trunc(((round.Notes ?? "") + $" Reassigned from {old} to {gid} by {Actor}.").Trim(), 500);
            var propertyName = await _db.Properties.Where(s => s.Id == round.PropertyId).Select(s => s.Name).FirstOrDefaultAsync();
            GuardNotifications.Add(_db, guard, "PatrolAssigned", $"{Actor} handed you the patrol \"{round.RouteName}\" at {propertyName}. Open Patrol to continue.", "/Patrol/Run");
            EmergencyExitService.Audit(_db, Actor, "Patrol Reassigned", $"Patrol round \"{round.RouteName}\" from {old} to {gid}.");
            await _db.SaveChangesAsync();
            Msg = $"Patrol reassigned to {gid}."; MsgOk = true;
            return RedirectToPage();
        }

        public async Task<IActionResult> OnPostCloseAsync(int roundId)
        {
            var round = await _db.PatrolRounds.FirstOrDefaultAsync(r => r.Id == roundId && r.Status == PatrolService.InProgress);
            if (round == null || !await SupervisorScope.CanSeePropertyAsync(_db, User, round.PropertyId)) return Forbid();
            round.Notes = EmergencyExitService.Trunc(((round.Notes ?? "") + $" Closed by {Actor}.").Trim(), 500);
            await PatrolService.FinishAsync(_db, _logger, round, Actor);
            Msg = $"Round closed: {PatrolService.StatusText(round.Status)} ({round.DonePoints}/{round.TotalPoints})."; MsgOk = true;
            return RedirectToPage();
        }
    }
}
