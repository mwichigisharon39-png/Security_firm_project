using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Security_firm_project.Data;
using Security_firm_project.Models;
using Security_firm_project.Services;

namespace Security_firm_project.Pages.Supervisor.Managers
{
    /// <summary>Edit one of your site managers: properties, actions, sign-in help, suspend / resume / remove.</summary>
    [Authorize(Roles = "Supervisor")]
    public class EditModel : PageModel
    {
        private readonly Security_firm_projectContext _db;
        private readonly IEmailSender _email;
        public EditModel(Security_firm_projectContext db, IEmailSender email) { _db = db; _email = email; }

        public User Manager { get; private set; } = null!;
        public List<Property> MyProperties { get; private set; } = new();
        public List<SiteManagers.ActionDef> Offered { get; private set; } = new();
        public List<string> Errors { get; } = new();
        /// <summary>Linked properties the supervisor no longer covers (shown, kept until the next save tidies them).</summary>
        public List<int> CurrentIds { get; private set; } = new();

        [BindProperty(SupportsGet = true)] public int Id { get; set; }
        [BindProperty] public List<int> PropertyIds { get; set; } = new();
        [BindProperty] public List<string> ActionKeys { get; set; } = new();

        private async Task<User?> LoadAsync()
        {
            var sup = await ManagerPages.CurrentSupervisorAsync(_db, HttpContext);
            if (sup == null) return null;
            var m = await ManagerPages.OwnManagerAsync(_db, sup, Id);
            if (m == null) return null;
            Manager = m;
            MyProperties = await SiteManagers.SupervisorPropertiesAsync(_db, sup);
            Offered = await SiteManagers.OfferedActionsAsync(_db, sup.Id);
            CurrentIds = await SiteManagers.LinkedPropertyIdsAsync(_db, m.Id);
            return sup;
        }

        public async Task<IActionResult> OnGetAsync()
        {
            if (await LoadAsync() == null) return NotFound();
            PropertyIds = CurrentIds;
            var info = await SiteManagers.LoadAsync(_db, Manager.Id);
            ActionKeys = info?.Keys.ToList() ?? new();
            return Page();
        }

        public async Task<IActionResult> OnPostAsync()
        {
            var sup = await LoadAsync();
            if (sup == null) return NotFound();
            var mine = MyProperties.Select(p => p.Id).ToHashSet();
            var picked = (PropertyIds ?? new()).Distinct().ToList();
            if (picked.Count == 0) Errors.Add("Pick at least one property, or remove the site manager instead.");
            if (picked.Any(p => !mine.Contains(p))) Errors.Add("You can only give properties you cover.");
            var offeredKeys = Offered.Select(a => a.Key).ToHashSet();
            if ((ActionKeys ?? new()).Any(k => !offeredKeys.Contains(k))) Errors.Add("You can only give actions you can do yourself.");
            if (Errors.Count > 0) return Page();
            var actor = ManagerPages.Actor(this);
            var before = (await SiteManagers.LoadAsync(_db, Manager.Id))?.Keys ?? new();
            var (added, removed) = await SiteManagers.SetPropertiesAsync(_db, Manager, picked);
            await SiteManagers.SetActionsAsync(_db, Manager.Id, ActionKeys ?? new(), Offered);
            var name = MyProperties.ToDictionary(p => p.Id, p => p.Name);
            string N(int id) => name.TryGetValue(id, out var n) ? n : $"#{id}";
            if (added.Count + removed.Count > 0)
                SiteManagers.Audit(_db, Manager, actor, "Site manager properties changed",
                    $"Site manager {SiteManagers.Display(Manager)}: added {(added.Count == 0 ? "none" : string.Join(", ", added.Select(N)))}; removed {(removed.Count == 0 ? "none" : string.Join(", ", removed.Select(N)))}");
            var now = (ActionKeys ?? new()).Where(offeredKeys.Contains).ToHashSet();
            if (!now.SetEquals(before))
                SiteManagers.Audit(_db, Manager, actor, "Site manager actions changed",
                    $"Site manager {SiteManagers.Display(Manager)} can now: {(now.Count == 0 ? "nothing" : string.Join(", ", now.Select(SiteManagers.LabelOf)))}");
            await _db.SaveChangesAsync();
            TempData["Success"] = $"Saved {SiteManagers.Display(Manager)}.";
            return RedirectToPage(new { id = Id });
        }

        public async Task<IActionResult> OnPostLinkAsync()
        {
            if (await LoadAsync() == null) return NotFound();
            await ManagerPages.IssueLinkAsync(this, _db, _email, Manager, ManagerPages.Actor(this));
            return RedirectToPage(new { id = Id });
        }

        public async Task<IActionResult> OnPostTempAsync()
        {
            if (await LoadAsync() == null) return NotFound();
            await ManagerPages.IssueTempPasswordAsync(this, _db, Manager, ManagerPages.Actor(this));
            return RedirectToPage(new { id = Id });
        }
    }
}
