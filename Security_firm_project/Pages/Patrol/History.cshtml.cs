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
    /// <summary>Patrol history with Region -> Zone -> Property / guard / date filters, completion rates by property, guard and shift, and CSV export.</summary>
    [Authorize(Roles = "Admin,Supervisor,Office")]
[HasPermission(PermissionKeys.PatrolConfigure)]
    public class HistoryModel : PageModel
    {
        private readonly Security_firm_projectContext _db;
        public HistoryModel(Security_firm_projectContext db) { _db = db; }

        public PatrolFilter F { get; set; } = new();
        public List<PatrolRound> Rounds { get; set; } = new();
        public int TotalCount { get; set; }
        public Dictionary<int, string> PropertyNames { get; set; } = new();
        public List<Stat> ByProperty { get; set; } = new();
        public List<Stat> ByGuard { get; set; } = new();
        public List<Stat> ByShift { get; set; } = new();
        public Stat Overall { get; set; } = new("All");

        public class Stat
        {
            public Stat(string key) { Key = key; }
            public string Key { get; }
            public int Rounds, Completed, Late, Incomplete, Missed, Abandoned, PointsDone, PointsTotal;
            /// <summary>Rounds that visited every checkpoint (on time or late) / all rounds.</summary>
            public double CompletionRate => Rounds == 0 ? 0 : 100.0 * (Completed + Late) / Rounds;
            public double OnTimeRate => Rounds == 0 ? 0 : 100.0 * Completed / Rounds;
            public double PointsRate => PointsTotal == 0 ? 0 : 100.0 * PointsDone / PointsTotal;
            public void Add(PatrolRound r)
            {
                Rounds++; PointsDone += r.DonePoints; PointsTotal += r.TotalPoints;
                switch (r.Status)
                {
                    case PatrolService.Completed: Completed++; break;
                    case PatrolService.Late: Late++; break;
                    case PatrolService.Incomplete: Incomplete++; break;
                    case PatrolService.Missed: Missed++; break;
                    case PatrolService.Abandoned: Abandoned++; break;
                }
            }
        }

        public static List<Stat> Group(IEnumerable<PatrolRound> rounds, Func<PatrolRound, string> key) =>
            rounds.GroupBy(key).Select(g => { var s = new Stat(g.Key); foreach (var r in g) s.Add(r); return s; })
                  .OrderBy(s => s.CompletionRate).ThenBy(s => s.Key).ToList();

        private async Task<List<PatrolRound>> QueryAsync()
        {
            await TryUpdateModelAsync(F, "");
            var propertyIds = await F.LoadAsync(_db, User);
            PropertyNames = F.Properties.ToDictionary(s => s.Id, s => s.Name);
            return await F.Apply(_db.PatrolRounds.AsNoTracking(), propertyIds)
                .OrderByDescending(r => r.StartedAt ?? r.ScheduledFor).Take(5000).ToListAsync();
        }

        public async Task OnGetAsync()
        {
            var all = await QueryAsync();
            var closed = all.Where(r => r.Status != PatrolService.InProgress).ToList();
            TotalCount = all.Count;
            Rounds = all.Take(300).ToList();
            ByProperty = Group(closed, r => PropertyNames.GetValueOrDefault(r.PropertyId) ?? "Unknown property");
            ByGuard = Group(closed, r => string.IsNullOrEmpty(r.GuardId) ? "(nobody on duty)" : r.GuardId);
            ByShift = Group(closed, r => r.Shift ?? "-");
            foreach (var r in closed) Overall.Add(r);
        }

        public static string Csv(string? v)
        {
            v ??= "";
            return v.IndexOfAny(new[] { ',', '"', '\n', '\r' }) >= 0 ? "\"" + v.Replace("\"", "\"\"") + "\"" : v;
        }

        public async Task<IActionResult> OnGetCsvAsync(string? kind)
        {
            var all = await QueryAsync();
            var sb = new StringBuilder();
            if (kind == "summary")
            {
                var closed = all.Where(r => r.Status != PatrolService.InProgress).ToList();
                sb.AppendLine("Group,Name,Rounds,Completed on time,Late,Incomplete,Missed,Abandoned,Completion %,On-time %,Checkpoints done,Checkpoints total,Checkpoint %");
                void Rows(string g, List<Stat> list) { foreach (var s in list) sb.AppendLine(string.Join(",", Csv(g), Csv(s.Key), s.Rounds, s.Completed, s.Late, s.Incomplete, s.Missed, s.Abandoned, s.CompletionRate.ToString("0.0"), s.OnTimeRate.ToString("0.0"), s.PointsDone, s.PointsTotal, s.PointsRate.ToString("0.0"))); }
                Rows("Property", Group(closed, r => PropertyNames.GetValueOrDefault(r.PropertyId) ?? "Unknown property"));
                Rows("Guard", Group(closed, r => string.IsNullOrEmpty(r.GuardId) ? "(nobody on duty)" : r.GuardId));
                Rows("Shift", Group(closed, r => r.Shift ?? "-"));
            }
            else
            {
                sb.AppendLine("Round,Property,Route,Guard,Shift,Scheduled (EAT),Started (EAT),Finished (EAT),Duration min,Allowed min,Status,Checkpoints done,Checkpoints total,Missed checkpoints,OB entry");
                foreach (var r in all)
                    sb.AppendLine(string.Join(",", r.Id, Csv(PropertyNames.GetValueOrDefault(r.PropertyId)), Csv(r.RouteName), Csv(r.GuardId), Csv(r.Shift),
                        PatrolService.Eat(r.ScheduledFor, "yyyy-MM-dd HH:mm"), PatrolService.Eat(r.StartedAt, "yyyy-MM-dd HH:mm"), PatrolService.Eat(r.FinishedAt, "yyyy-MM-dd HH:mm"),
                        r.StartedAt.HasValue ? ((int)Math.Round(r.Duration!.Value.TotalMinutes)).ToString() : "", PatrolService.AllowedFor(r),
                        Csv(PatrolService.StatusText(r.Status)), r.DonePoints, r.TotalPoints, Csv(r.MissedList), r.DigitalOBId?.ToString() ?? ""));
            }
            var bytes = Encoding.UTF8.GetPreamble().Concat(Encoding.UTF8.GetBytes(sb.ToString())).ToArray();
            return File(bytes, "text/csv", $"patrol-{(kind == "summary" ? "summary" : "rounds")}-{KenyaTime.Now():yyyyMMdd-HHmm}.csv");
        }

        /// <summary>NAN7: same rows and filters as the CSV, as a PDF.</summary>
        public async Task<IActionResult> OnGetPdfAsync(string? kind)
        {
            var csv = await OnGetCsvAsync(kind);
            var today = PatrolService.ToEat(DateTime.UtcNow).Date;
            return ReportPdf.FromCsvResult(csv, await ReportPdf.OrgNameAsync(_db, User), kind == "summary" ? "Patrol completion summary" : "Patrol rounds",
                ReportPdf.Range(F.From ?? today.AddDays(-6), F.To ?? today));
        }
    }
}
