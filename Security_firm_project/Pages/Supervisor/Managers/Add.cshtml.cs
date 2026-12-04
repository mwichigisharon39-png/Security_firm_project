using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Security_firm_project.Data;
using Security_firm_project.Models;
using Security_firm_project.Services;

namespace Security_firm_project.Pages.Supervisor.Managers
{
    /// <summary>Add a site manager: pick some of your own properties and tick what they may do.</summary>
    [Authorize(Roles = "Supervisor")]
    public class AddModel : PageModel
    {
        private readonly Security_firm_projectContext _db;
        private readonly IUserProvisioningService _provisioning;
        private readonly IEmailSender _email;
        public AddModel(Security_firm_projectContext db, IUserProvisioningService provisioning, IEmailSender email)
        {
            _db = db; _provisioning = provisioning; _email = email;
        }

        public List<Property> MyProperties { get; private set; } = new();
        public List<SiteManagers.ActionDef> Offered { get; private set; } = new();
        public List<string> Errors { get; } = new();

        [BindProperty] public string? FullName { get; set; }
        [BindProperty] public string? Email { get; set; }
        [BindProperty] public string? Phone { get; set; }
        [BindProperty] public List<int> PropertyIds { get; set; } = new();
        [BindProperty] public List<string> ActionKeys { get; set; } = new();
        [BindProperty] public string SignInMethod { get; set; } = "link";

        private async Task<User?> LoadAsync()
        {
            var sup = await ManagerPages.CurrentSupervisorAsync(_db, HttpContext);
            if (sup == null) return null;
            MyProperties = await SiteManagers.SupervisorPropertiesAsync(_db, sup);
            Offered = await SiteManagers.OfferedActionsAsync(_db, sup.Id);
            return sup;
        }

        public async Task<IActionResult> OnGetAsync()
        {
            if (await LoadAsync() == null) return Forbid();
            ActionKeys = Offered.Where(a => a.See || a.DefaultOn).Select(a => a.Key).ToList();
            if (MyProperties.Count == 1) PropertyIds = new() { MyProperties[0].Id };
            return Page();
        }

        public async Task<IActionResult> OnPostAsync()
        {
            var sup = await LoadAsync();
            if (sup == null) return Forbid();
            var mine = MyProperties.Select(p => p.Id).ToHashSet();
            var picked = (PropertyIds ?? new()).Distinct().ToList();
            if (string.IsNullOrWhiteSpace(FullName)) Errors.Add("Enter the site manager's name.");
            if (string.IsNullOrWhiteSpace(Email)) Errors.Add("Enter an email address (used to sign in).");
            if (picked.Count == 0) Errors.Add("Pick at least one property.");
            if (picked.Any(p => !mine.Contains(p))) Errors.Add("You can only give properties you cover.");
            var offeredKeys = Offered.Select(a => a.Key).ToHashSet();
            if ((ActionKeys ?? new()).Any(k => !offeredKeys.Contains(k))) Errors.Add("You can only give actions you can do yourself.");
            if (SignInMethod is not ("link" or "temp")) SignInMethod = "link";
            if (Errors.Count > 0) return Page();

            var actor = ManagerPages.Actor(this);
            // The account is a normal Supervisor-role account with no scope of its own; a random password nobody sees is set here.
            var result = await _provisioning.CreateAsync(sup.OrganizationId ?? 0, new UserProvisionRequest
            {
                Role = "Supervisor", FullName = FullName!.Trim(), Email = Email!.Trim(), Phone = Phone,
                ScopeKind = "none", TemporaryPassword = PasswordPolicy.GenerateTemporary(), MustChangePassword = true
            }, new UserProvisionOptions { AllowedRoles = new[] { "Supervisor" }, SupervisorScopeRequired = false }, actor);
            if (!result.Succeeded || result.User == null)
            {
                Errors.AddRange(result.Errors.Count > 0 ? result.Errors : new List<string> { "Could not create the account." });
                return Page();
            }
            var m = result.User;
            m.ReportsToUserId = sup.Id;
            await SiteManagers.SetActionsAsync(_db, m.Id, ActionKeys ?? new(), Offered);
            await SiteManagers.SetPropertiesAsync(_db, m, picked);
            var names = MyProperties.Where(p => picked.Contains(p.Id)).Select(p => p.Name).ToList();
            SiteManagers.Audit(_db, m, actor, "Site manager added",
                $"Supervisor {SiteManagers.Display(sup)} added site manager {SiteManagers.Display(m)} for {string.Join(", ", names)}; actions: {string.Join(", ", (ActionKeys ?? new()).Where(offeredKeys.Contains).Select(SiteManagers.LabelOf))}");
            await _db.SaveChangesAsync();
            TempData["Success"] = $"Site manager {SiteManagers.Display(m)} added.";
            if (SignInMethod == "temp") await ManagerPages.IssueTempPasswordAsync(this, _db, m, actor);
            else await ManagerPages.IssueLinkAsync(this, _db, _email, m, actor);
            return RedirectToPage("/Supervisor/Managers/Index");
        }
    }
}
