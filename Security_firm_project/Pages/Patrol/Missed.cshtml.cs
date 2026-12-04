using System.Text;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;
using Security_firm_project.Data;
using Security_firm_project.Models;
using Security_firm_project.Services;

namespace Security_firm_project.Pages.Patrol
{
    /// <summary>Missed / late / incomplete / abandoned rounds, missed-checkpoint list, the caller's patrol alerts, CSV export.</summary>
    [Authorize(Roles = "Admin,Supervisor,Office")]
[HasPermission(PermissionKeys.PatrolConfigure)]
    public class MissedModel : PageModel
    {
        private readonly Security_firm_projectContext _db;
        public MissedModel(Security_firm_projectContext db) { _db = db; }

        public PatrolFilter F { get; set; } = new();
        public List<PatrolRound> Rounds { get; set; } = new();
        public Dictionary<int, string> PropertyNames { get; set; } = new();
        public record MissedPoint(string Property, string Checkpoint, int Times, DateTime? Last, List<string> Guards);
        public List<MissedPoint> Points { get; set; } = new();
        public record Alert(int Id, string Message, string? Link, DateTime At);
        public List<Alert> Alerts { get; set; } = new();

        private async Task<List<PatrolRound>> QueryAsync()
        {
            await TryUpdateModelAsync(F, "");
            var propertyIds = await F.LoadAsync(_db, User);
            PropertyNames = F.Properties.ToDictionary(s => s.Id, s => s.Name);
            var q = F.Apply(_db.PatrolRounds.AsNoTracking(), propertyIds);
            if (string.IsNullOrEmpty(F.Status)) q = q.Where(r => PatrolService.ProblemStatuses.Contains(r.Status));
            return await q.OrderByDescending(r => r.StartedAt ?? r.ScheduledFor).Take(3000).ToListAsync();
        }

        private async Task<List<MissedPoint>> PointsAsync(List<PatrolRound> rounds)
        {
            // Missed checkpoints: names left in MissedList (incomplete/abandoned) + every route point of a round never started.
            var rows = new List<(string Property, string Cp, DateTime? At, string Guard)>();
            var missedRouteIds = rounds.Where(r => r.Status == PatrolService.Missed && r.PatrolRouteId.HasValue).Select(r => r.PatrolRouteId!.Value).Distinct().ToList();
            var routePoints = (await _db.PatrolRouteCheckpoints.AsNoTracking().Include(l => l.PatrolCheckpoint).Where(l => missedRouteIds.Contains(l.PatrolRouteId)).ToListAsync())
                .GroupBy(l => l.PatrolRouteId).ToDictionary(g => g.Key, g => g.Select(l => l.PatrolCheckpoint?.Name ?? "?").ToList());
            foreach (var r in rounds)
            {
                var property = PropertyNames.GetValueOrDefault(r.PropertyId) ?? "Unknown property";
                var at = r.StartedAt ?? r.ScheduledFor;
                IEnumerable<string> names = r.Status == PatrolService.Missed
                    ? (r.PatrolRouteId.HasValue ? routePoints.GetValueOrDefault(r.PatrolRouteId.Value) ?? new() : new())
                    : (r.MissedList ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
                foreach (var n in names) rows.Add((property, n, at, r.GuardId));
            }
            return rows.GroupBy(x => (x.Property, x.Cp))
                .Select(g => new MissedPoint(g.Key.Property, g.Key.Cp, g.Count(), g.Max(x => x.At), g.Select(x => x.Guard).Where(x => !string.IsNullOrEmpty(x)).Distinct().Take(5).ToList()))
                .OrderByDescending(p => p.Times).ThenBy(p => p.Property).ToList();
        }

        public async Task OnGetAsync()
        {
            var all = await QueryAsync();
            Rounds = all.Take(300).ToList();
            Points = await PointsAsync(all);
            if (User.IsInRole("Admin"))
            {
                var org = EmergencyExitService.OrgId(User);
                Alerts = await _db.AdminNotifications.AsNoTracking().Where(n => n.OrganizationId == org && n.Type == PatrolService.NotifType && n.ReadAt == null)
                    .OrderByDescending(n => n.CreatedAt).Take(50).Select(n => new Alert(n.Id, n.Message, n.Link, n.CreatedAt)).ToListAsync();
            }
            else
            {
                var me = await SupervisorScope.FindAsync(_db, User.Identity?.Name);
                if (me != null)
                    Alerts = await _db.UserNotifications.AsNoTracking().Where(n => n.UserId == me.Id && n.Type == PatrolService.NotifType && n.ReadAt == null)
                        .OrderByDescending(n => n.CreatedAt).Take(50).Select(n => new Alert(n.Id, n.Message, n.Link, n.CreatedAt)).ToListAsync();
                // NAN-27: only alerts for the property chosen in the "Viewing" switcher.
                Alerts = SupervisorView.FilterByView(Alerts, a => a.Message, await SupervisorView.ForRequestAsync(_db, HttpContext));
            }
        }

        public async Task<IActionResult> OnPostReadAllAsync()
        {
            var now = DateTime.UtcNow;
            if (User.IsInRole("Admin"))
            {
                var org = EmergencyExitService.OrgId(User);
                var who = EmergencyExitService.Trunc(User.Identity?.Name ?? "admin", 120);
                await _db.AdminNotifications.Where(n => n.OrganizationId == org && n.Type == PatrolService.NotifType && n.ReadAt == null)
                    .ExecuteUpdateAsync(u => u.SetProperty(n => n.ReadAt, now).SetProperty(n => n.ReadBy, who));
            }
            else
            {
                var me = await SupervisorScope.FindAsync(_db, User.Identity?.Name);
                if (me != null)
                    await _db.UserNotifications.Where(n => n.UserId == me.Id && n.Type == PatrolService.NotifType && n.ReadAt == null)
                        .ExecuteUpdateAsync(u => u.SetProperty(n => n.ReadAt, now));
            }
            return RedirectToPage();
        }

        public async Task<IActionResult> OnGetCsvAsync(string? kind)
        {
            var all = await QueryAsync();
            var sb = new StringBuilder();
            if (kind == "points")
            {
                sb.AppendLine("Property,Checkpoint,Times missed,Last missed (EAT),Guards");
                foreach (var p in await PointsAsync(all))
                    sb.AppendLine(string.Join(",", HistoryModel.Csv(p.Property), HistoryModel.Csv(p.Checkpoint), p.Times, PatrolService.Eat(p.Last, "yyyy-MM-dd HH:mm"), HistoryModel.Csv(string.Join("; ", p.Guards))));
            }
            else
            {
                sb.AppendLine("Round,Property,Route,Guard,Shift,Scheduled (EAT),Started (EAT),Finished (EAT),Status,Checkpoints done,Checkpoints total,Missed checkpoints");
                foreach (var r in all)
                    sb.AppendLine(string.Join(",", r.Id, HistoryModel.Csv(PropertyNames.GetValueOrDefault(r.PropertyId)), HistoryModel.Csv(r.RouteName), HistoryModel.Csv(r.GuardId), HistoryModel.Csv(r.Shift),
                        PatrolService.Eat(r.ScheduledFor, "yyyy-MM-dd HH:mm"), PatrolService.Eat(r.StartedAt, "yyyy-MM-dd HH:mm"), PatrolService.Eat(r.FinishedAt, "yyyy-MM-dd HH:mm"),
                        HistoryModel.Csv(PatrolService.StatusText(r.Status)), r.DonePoints, r.TotalPoints, HistoryModel.Csv(r.MissedList)));
            }
            var bytes = Encoding.UTF8.GetPreamble().Concat(Encoding.UTF8.GetBytes(sb.ToString())).ToArray();
            return File(bytes, "text/csv", $"patrol-{(kind == "points" ? "missed-checkpoints" : "missed-rounds")}-{KenyaTime.Now():yyyyMMdd-HHmm}.csv");
        }

        /// <summary>NAN7: same rows and filters as the CSV, as a PDF.</summary>
        public async Task<IActionResult> OnGetPdfAsync(string? kind)
        {
            var csv = await OnGetCsvAsync(kind);
            var today = PatrolService.ToEat(DateTime.UtcNow).Date;
            return ReportPdf.FromCsvResult(csv, await ReportPdf.OrgNameAsync(_db, User), kind == "points" ? "Missed patrol checkpoints" : "Missed patrol rounds",
                ReportPdf.Range(F.From ?? today.AddDays(-6), F.To ?? today));
        }
    }
}
