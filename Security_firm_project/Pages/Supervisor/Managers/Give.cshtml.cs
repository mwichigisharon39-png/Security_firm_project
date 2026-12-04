using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;
using Security_firm_project.Data;
using Security_firm_project.Models;
using Security_firm_project.Services;

namespace Security_firm_project.Pages.Supervisor.Managers
{
    /// <summary>
    /// NAN-47: "Give it to a site manager". Opened from the alert a supervisor gets when Ops gives them a new property in their zone.
    /// The supervisor picks one of their site managers (the manager gets a covering link, NAN-45 rules) or keeps it themselves.
    /// The supervisor keeps the property either way.
    /// </summary>
    [Authorize(Roles = "Supervisor")]
    public class GiveModel : PageModel
    {
        private readonly Security_firm_projectContext _db;
        public GiveModel(Security_firm_projectContext db) => _db = db;

        public Property Prop { get; private set; } = null!;
        public List<User> Managers { get; private set; } = new();

        private async Task<(User? Sup, Property? Prop)> LoadAsync(int propertyId)
        {
            var sup = await ManagerPages.CurrentSupervisorAsync(_db, HttpContext);
            if (sup == null) return (null, null);
            var p = await _db.Properties.IgnoreQueryFilters().FirstOrDefaultAsync(x => x.Id == propertyId && x.OrganizationId == sup.OrganizationId);
            if (p == null || !await SupervisorScope.CoversPropertyAsync(_db, sup, p)) return (sup, null);
            return (sup, p);
        }

        private async Task<List<User>> OwnManagersAsync(User sup)
        {
            var list = new List<User>();
            foreach (var m in await _db.Users.IgnoreQueryFilters().Where(u => u.ReportsToUserId == sup.Id && u.OrganizationId == sup.OrganizationId).OrderBy(u => u.Username).ToListAsync())
            {
                var info = await SiteManagers.LoadAsync(_db, m.Id);
                if (info != null && !info.Removed) list.Add(m);
            }
            return list;
        }

        public async Task<IActionResult> OnGetAsync(int propertyId)
        {
            var (sup, p) = await LoadAsync(propertyId);
            if (sup == null) return Forbid();
            if (p == null) return NotFound();
            Prop = p;
            Managers = await OwnManagersAsync(sup);
            return Page();
        }

        public async Task<IActionResult> OnPostAsync(int propertyId, int? managerId)
        {
            var (sup, p) = await LoadAsync(propertyId);
            if (sup == null) return Forbid();
            if (p == null) return NotFound();
            if (managerId is int mid && mid > 0)
            {
                var m = await ManagerPages.OwnManagerAsync(_db, sup, mid);
                if (m == null) return NotFound();
                var ids = await SiteManagers.LinkedPropertyIdsAsync(_db, m.Id);
                if (!ids.Contains(p.Id)) ids.Add(p.Id);
                await SiteManagers.SetPropertiesAsync(_db, m, ids);
                SiteManagers.Audit(_db, m, ManagerPages.Actor(this), "Site manager given property",
                    $"Supervisor {SiteManagers.Display(sup)} gave {p.Name} to site manager {SiteManagers.Display(m)}", p.Id);
                TempData["Success"] = $"{p.Name} given to {SiteManagers.Display(m)}. You still cover it.";
            }
            else
            {
                TempData["Success"] = $"You kept {p.Name} yourself.";
            }
            // The alert is answered.
            var link = ZoneCoverage.GiveLink(p.Id);
            foreach (var n in await _db.UserNotifications.IgnoreQueryFilters().Where(n => n.UserId == sup.Id && n.Type == ZoneCoverage.GivenType && n.Link == link && n.ReadAt == null).ToListAsync())
                n.ReadAt = DateTime.UtcNow;
            await _db.SaveChangesAsync();
            return RedirectToPage("/Supervisor/Managers/Index");
        }
    }
}
