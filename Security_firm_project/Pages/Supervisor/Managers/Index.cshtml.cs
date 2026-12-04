using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;
using Security_firm_project.Data;
using Security_firm_project.Models;
using Security_firm_project.Services;

namespace Security_firm_project.Pages.Supervisor.Managers
{
    /// <summary>My managers: the supervisor's site managers, with suspend, resume and remove.</summary>
    [Authorize(Roles = "Supervisor")]
    public class IndexModel : PageModel
    {
        private readonly Security_firm_projectContext _db;
        public IndexModel(Security_firm_projectContext db) => _db = db;

        public sealed record Row(User User, List<string> Properties, List<string> Actions);
        public List<Row> Rows { get; private set; } = new();

        public async Task<IActionResult> OnGetAsync()
        {
            var sup = await ManagerPages.CurrentSupervisorAsync(_db, HttpContext);
            if (sup == null) return Forbid();
            var managers = await _db.Users.IgnoreQueryFilters().AsNoTracking().Where(u => u.ReportsToUserId == sup.Id).OrderBy(u => u.Username).ToListAsync();
            var props = await _db.Properties.IgnoreQueryFilters().AsNoTracking().Where(p => p.OrganizationId == sup.OrganizationId).ToDictionaryAsync(p => p.Id, p => p.Name);
            foreach (var m in managers)
            {
                var info = await SiteManagers.LoadAsync(_db, m.Id);
                if (info == null || info.Removed) continue;
                var pids = await SiteManagers.LinkedPropertyIdsAsync(_db, m.Id);
                Rows.Add(new Row(m, pids.Select(p => props.TryGetValue(p, out var n) ? n : $"#{p}").OrderBy(x => x).ToList(),
                    SiteManagers.Actions.Where(a => info.Keys.Contains(a.Key)).Select(a => a.Label).ToList()));
            }
            return Page();
        }

        public Task<IActionResult> OnPostSuspendAsync(int id) => SetDisabledAsync(id, true);
        public Task<IActionResult> OnPostResumeAsync(int id) => SetDisabledAsync(id, false);

        private async Task<IActionResult> SetDisabledAsync(int id, bool off)
        {
            var sup = await ManagerPages.CurrentSupervisorAsync(_db, HttpContext);
            if (sup == null) return Forbid();
            var m = await ManagerPages.OwnManagerAsync(_db, sup, id);
            if (m == null) return NotFound();
            if (!off && (await SiteManagers.LinkedPropertyIdsAsync(_db, m.Id)).Count == 0)
            {
                TempData["Error"] = $"{SiteManagers.Display(m)} has no property. Give them a property before resuming.";
                return RedirectToPage("/Supervisor/Managers/Edit", new { id });
            }
            m.IsDisabled = off;
            SiteManagers.Audit(_db, m, ManagerPages.Actor(this), off ? "Site manager suspended" : "Site manager resumed",
                $"Site manager {SiteManagers.Display(m)} {(off ? "suspended" : "resumed")} by supervisor {SiteManagers.Display(sup)}");
            await _db.SaveChangesAsync();
            TempData["Success"] = $"{SiteManagers.Display(m)} {(off ? "is suspended and cannot sign in" : "can sign in again")}.";
            return RedirectToPage();
        }

        public async Task<IActionResult> OnPostRemoveAsync(int id)
        {
            var sup = await ManagerPages.CurrentSupervisorAsync(_db, HttpContext);
            if (sup == null) return Forbid();
            var m = await ManagerPages.OwnManagerAsync(_db, sup, id);
            if (m == null) return NotFound();
            await SiteManagers.SetPropertiesAsync(_db, m, Array.Empty<int>());
            m.IsDisabled = true;
            await SiteManagers.SetRemovedAsync(_db, m.Id, true);
            SiteManagers.Audit(_db, m, ManagerPages.Actor(this), "Site manager removed",
                $"Site manager {SiteManagers.Display(m)} removed by supervisor {SiteManagers.Display(sup)}: property links removed, account switched off (history kept)");
            await _db.SaveChangesAsync();
            TempData["Success"] = $"{SiteManagers.Display(m)} was removed. Their account is switched off; the history stays.";
            return RedirectToPage();
        }
    }
}
