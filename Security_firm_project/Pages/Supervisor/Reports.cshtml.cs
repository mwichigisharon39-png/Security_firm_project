using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;
using Security_firm_project.Data;
using Security_firm_project.Models;
using Security_firm_project.Services;

namespace Security_firm_project.Pages.Supervisor
{
    /// <summary>On-screen reports for the supervisor's properties. Default range is the last 7 days.</summary>
    [Authorize(Roles = "Supervisor,Admin")]
    public class ReportsModel : PageModel
    {
        private readonly Security_firm_projectContext _db;
        public ReportsModel(Security_firm_projectContext db) => _db = db;

        [BindProperty(SupportsGet = true)] public DateTime? From { get; set; }
        [BindProperty(SupportsGet = true)] public DateTime? To { get; set; }

        public int CheckIns { get; set; }
        public int CheckedOut { get; set; }
        public int StillIn { get; set; }
        public int Late { get; set; }
        public int Absences { get; set; }
        public List<PriorityCount> Incidents { get; set; } = new();
        public int PatrolsDone { get; set; }
        public int PatrolsMissed { get; set; }
        public int PatrolsIncomplete { get; set; }
        public List<ShiftHandover> HandoverIssues { get; set; } = new();

        public sealed record PriorityCount(string Priority, int Count);

        public async Task OnGetAsync()
        {
            var today = KenyaTime.Today();
            From = (From ?? today.AddDays(-6)).Date;
            To = (To ?? today).Date;
            if (To < From) (From, To) = (To, From);
            if ((To.Value - From.Value).TotalDays > 366) From = To.Value.AddDays(-366);
            var fromDate = From.Value;
            var toDate = To.Value;
            var fromUtc = PatrolService.FromEat(fromDate);
            var toUtc = PatrolService.FromEat(toDate.AddDays(1));

            var scope = await SupervisorPortal.LoadAsync(_db, User);
            if (scope.PropertyIds.Count == 0) return;
            var ids = scope.PropertyIds;

            var attendance = await _db.Attendance.AsNoTracking()
                .Where(a => a.PropertyId != null && ids.Contains(a.PropertyId.Value) && a.Timestamp >= fromUtc && a.Timestamp < toUtc)
                .ToListAsync();
            CheckIns = attendance.Count;
            CheckedOut = attendance.Count(a => a.CheckOutTimestamp != null);
            StillIn = attendance.Count(a => a.CheckOutTimestamp == null);
            Late = (await SupervisorPortal.LateAttendanceIdsAsync(_db, attendance.Select(a => a.Id), fromUtc)).Count;

            var assigned = await _db.ShiftAssignments.AsNoTracking().Include(a => a.GuardUser)
                .Where(a => ids.Contains(a.PropertyId) && a.Date >= fromDate && a.Date <= toDate).ToListAsync();
            Absences = assigned.Count(s => s.GuardUser != null && !attendance.Any(a =>
                a.PropertyId == s.PropertyId && PatrolService.ToEat(a.Timestamp).Date == s.Date.Date && SupervisorPortal.MatchesGuard(s.GuardUser, a.GuardId)));

            var priorityOrder = new[] { "Critical", "High", "Medium", "Low" };
            var priorities = await _db.DigitalOB.AsNoTracking()
                .Where(o => ids.Contains(o.PropertyId) && o.EntryType == "Incident" && o.Timestamp >= fromUtc && o.Timestamp < toUtc)
                .Select(o => o.Priority).ToListAsync();
            Incidents = priorities.GroupBy(p => string.IsNullOrWhiteSpace(p) ? "Low" : p!)
                .OrderBy(g => { var i = Array.IndexOf(priorityOrder, g.Key); return i < 0 ? 9 : i; })
                .Select(g => new PriorityCount(g.Key, g.Count())).ToList();

            var rounds = await _db.PatrolRounds.AsNoTracking()
                .Where(r => ids.Contains(r.PropertyId) &&
                    ((r.ScheduledFor >= fromUtc && r.ScheduledFor < toUtc) || (r.StartedAt >= fromUtc && r.StartedAt < toUtc)))
                .Select(r => r.Status).ToListAsync();
            PatrolsDone = rounds.Count(s => s == PatrolService.Completed);
            PatrolsMissed = rounds.Count(s => s == PatrolService.Missed);
            PatrolsIncomplete = rounds.Count(s => s == PatrolService.Incomplete);

            HandoverIssues = await _db.ShiftHandovers.AsNoTracking().Include(h => h.Property)
                .Where(h => ids.Contains(h.PropertyId) && h.ShiftDate >= fromDate && h.ShiftDate <= toDate &&
                    (h.Status == ShiftHandoverService.AcceptedWithIssues || h.PropertyStatus == "Issues"))
                .OrderByDescending(h => h.ShiftEndUtc).Take(50).ToListAsync();
        }
    }
}
