using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;
using Security_firm_project.Data;
using Security_firm_project.Models;
using Security_firm_project.Services;

namespace Security_firm_project.Pages.Supervisor
{
    /// <summary>Roster assignments for the next 14 days, and whether each shift meets the property's required guard count.</summary>
    [Authorize(Roles = "Supervisor,Admin")]
    public class ShiftsModel : PageModel
    {
        private readonly Security_firm_projectContext _db;
        public ShiftsModel(Security_firm_projectContext db) => _db = db;

        public List<Group> Groups { get; set; } = new();

        public sealed class Group
        {
            public string PropertyName { get; set; } = "";
            public DateTime Date { get; set; }
            public string ShiftName { get; set; } = "";
            public int Required { get; set; }
            public List<ShiftAssignment> Assigned { get; set; } = new();
            public bool Met => Assigned.Count >= Required;
        }

        public async Task OnGetAsync()
        {
            var scope = await SupervisorPortal.LoadAsync(_db, User);
            if (scope.PropertyIds.Count == 0) return;
            var today = KenyaTime.Today();
            var end = today.AddDays(14);
            var rows = await _db.ShiftAssignments.AsNoTracking().Include(a => a.GuardUser).Include(a => a.Property)
                .Where(a => scope.PropertyIds.Contains(a.PropertyId) && a.Date >= today && a.Date < end)
                .OrderBy(a => a.Date).ThenBy(a => a.StartTime).ToListAsync();
            Groups = rows.GroupBy(r => new { r.PropertyId, Day = r.Date.Date, r.ShiftName })
                .Select(g =>
                {
                    var property = g.First().Property;
                    var night = SupervisorPortal.IsNightShift(g.Key.ShiftName);
                    return new Group
                    {
                        PropertyName = property?.Name ?? "—",
                        Date = g.Key.Day,
                        ShiftName = g.Key.ShiftName,
                        Required = night ? property?.NightGuardsRequired ?? 0 : property?.DayGuardsRequired ?? 0,
                        Assigned = g.OrderBy(a => a.StartTime).ToList()
                    };
                })
                .OrderBy(g => g.Date).ThenBy(g => g.PropertyName).ThenBy(g => g.ShiftName)
                .ToList();
        }
    }
}
