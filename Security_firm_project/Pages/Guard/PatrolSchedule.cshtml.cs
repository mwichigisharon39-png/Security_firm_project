using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;
using Security_firm_project.Data;
using Security_firm_project.Models;
using Security_firm_project.Services;

namespace Security_firm_project.Pages.Guard
{
    [Authorize(Roles = "Guard")]
    public class PatrolScheduleModel : PageModel
    {
        private readonly Security_firm_projectContext _db;
        public PatrolScheduleModel(Security_firm_projectContext db) => _db = db;

        public record Slot(PatrolRoute Route, DateTime Utc, string Label, string Badge);

        public GuardPatrolData Data { get; set; } = new();
        public List<Slot> Slots { get; set; } = new();

        public async Task OnGetAsync()
        {
            Data = await GuardPatrolData.LoadAsync(_db, User);
            if (Data.Me == null || Data.Routes.Count == 0) return;

            var now = DateTime.UtcNow;
            var from = PatrolService.FromEat(PatrolService.ToEat(now).Date);   // start of today (EAT)
            var to = now.AddHours(24);
            var clock = await PatrolService.ClockAsync(_db, Data.Me.OrganizationId ?? 0);
            var routeIds = Data.Routes.Select(r => r.Id).ToList();
            var rounds = await _db.PatrolRounds.AsNoTracking()
                .Where(r => r.PatrolRouteId != null && routeIds.Contains(r.PatrolRouteId.Value) && r.ScheduledFor != null && r.ScheduledFor >= from.AddMinutes(-1))
                .Select(r => new { RouteId = r.PatrolRouteId!.Value, Sched = r.ScheduledFor!.Value, r.Status, r.Id })
                .ToListAsync();

            foreach (var route in Data.Routes)
                foreach (var t in PatrolService.SlotsBetween(route, clock, from, to))
                {
                    var hit = rounds.Where(x => x.RouteId == route.Id && Math.Abs((x.Sched - t).TotalMinutes) < 1).OrderByDescending(x => x.Id).FirstOrDefault();
                    string label, badge;
                    if (hit != null) { label = PatrolService.StatusText(hit.Status); badge = PatrolService.StatusBadge(hit.Status); }
                    else if (t < now - TimeSpan.FromMinutes(route.AllowedMinutes)) { label = "Not done"; badge = "bg-secondary"; }
                    else if (t <= now + PatrolService.EarlyStart) { label = "Due now"; badge = "bg-warning text-dark"; }
                    else { label = "Upcoming"; badge = "bg-light text-dark border"; }
                    Slots.Add(new Slot(route, t, label, badge));
                }
            Slots = Slots.OrderBy(s => s.Utc).ToList();
        }
    }
}