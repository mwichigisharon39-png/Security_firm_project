using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;
using Security_firm_project.Data;
using Security_firm_project.Models;
using Security_firm_project.Services;

namespace Security_firm_project.Pages.Supervisor
{
    /// <summary>Handovers in scope, with tasks and incident acknowledgements. Sign-off posts to the existing handover handler.</summary>
    [Authorize(Roles = "Supervisor,Admin")]
    public class HandoversModel : PageModel
    {
        private readonly Security_firm_projectContext _db;
        public HandoversModel(Security_firm_projectContext db) => _db = db;

        public List<ShiftHandover> Rows { get; set; } = new();
        public Dictionary<int, HandoverPendingWork> Work { get; set; } = new();
        public bool CanSignOff => ShiftHandoverService.CanSignOff(User);
        [TempData] public string? StatusMessage { get; set; }
        public int PendingCount { get; set; }
        public int OverdueCount { get; set; }
        public int AcceptedTodayCount { get; set; }
        public int IssuesCount { get; set; }
        public int OverdueMinutes { get; set; } = 10;
        /// <summary>Open handovers whose incoming guard already checked out without accepting ("Relief left").</summary>
        public HashSet<int> ReliefLeftIds { get; set; } = new();
        public int ReliefLeftCount => ReliefLeftIds.Count;

        /// <summary>Handover still waiting on a guard (hand over, accept or no relief) and not approved by staff.</summary>
        public static bool IsOpen(ShiftHandover h) =>
            h.TakenOverAt == null && h.OverriddenAt == null
            && (h.Status == ShiftHandoverService.Pending || h.Status == ShiftHandoverService.Submitted || h.Status == ShiftHandoverService.NoRelief);

        public async Task OnGetAsync([FromServices] IConfiguration config)
        {
            OverdueMinutes = ShiftHandoverService.Load(config).PendingReminderMinutes;
            var q = await ShiftHandoverService.VisibleAsync(_db, User);
            var since = KenyaTime.Today().AddDays(-14);
            Rows = await q.Where(h => h.ShiftDate >= since)
                .OrderBy(h => h.ReviewedAt.HasValue).ThenByDescending(h => h.ShiftEndUtc).Take(40).ToListAsync();
            // Relief left: the incoming guard checked out (e.g. before accepting) while the handover is still open.
            var incIds = Rows.Where(h => IsOpen(h) && h.IncomingAttendanceId != null).Select(h => h.IncomingAttendanceId!.Value).Distinct().ToList();
            var leftAtt = incIds.Count == 0 ? new HashSet<int>() : (await _db.Attendance.AsNoTracking()
                .Where(a => incIds.Contains(a.Id) && a.CheckOutTimestamp != null).Select(a => a.Id).ToListAsync()).ToHashSet();
            ReliefLeftIds = Rows.Where(h => IsOpen(h) && h.IncomingAttendanceId != null && leftAtt.Contains(h.IncomingAttendanceId.Value)).Select(h => h.Id).ToHashSet();
            Rows = Rows.OrderByDescending(h => ReliefLeftIds.Contains(h.Id)).ToList();   // stable: relief-left first, rest keep their order
            Work = await SupervisorPortal.HandoverWorkAsync(_db, Rows.Select(h => h.Id));

            var now = DateTime.UtcNow;
            var todayStart = PatrolService.FromEat(PatrolService.ToEat(now).Date);
            PendingCount = Rows.Count(IsOpen);
            OverdueCount = Rows.Count(h => IsOpen(h) && (h.Status == ShiftHandoverService.NoRelief || ReliefLeftIds.Contains(h.Id)
                || (h.SubmittedAt ?? h.IncomingCheckedInAt ?? h.CreatedAt) <= now.AddMinutes(-OverdueMinutes)));
            AcceptedTodayCount = Rows.Count(h => h.TakenOverAt != null && h.TakenOverAt >= todayStart);
            IssuesCount = Rows.Count(h => h.CreatedAt >= todayStart && ShiftHandoverService.HasIssues(h));
        }
    }
}
