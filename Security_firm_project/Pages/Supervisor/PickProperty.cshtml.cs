using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Security_firm_project.Data;
using Security_firm_project.Services;

namespace Security_firm_project.Pages.Supervisor
{
    /// <summary>
    /// NAN-26: "Pick a property to start with" for supervisors with more than one property, and the POST target of the top-bar
    /// "Viewing" switcher. The chosen id is validated against SupervisorScope.PropertiesAsync and stored in a cookie (no schema change).
    /// </summary>
    [Authorize(Roles = "Supervisor")]
    public class PickPropertyModel : PageModel
    {
        private readonly Security_firm_projectContext _db;
        public PickPropertyModel(Security_firm_projectContext db) => _db = db;
        public PickVm Vm { get; private set; } = new();
        [BindProperty(SupportsGet = true)] public string? ReturnUrl { get; set; }
        [TempData] public string? PickError { get; set; }

        public async Task<IActionResult> OnGetAsync()
        {
            if (!SupervisorScope.IsScoped(User)) return Redirect("/Supervisor/Dashboard");
            var info = await SupervisorView.ForRequestAsync(_db, HttpContext);
            if (info.Allowed.Count <= 1)
            {
                // Exactly one (or no) property: nothing to pick.
                SupervisorView.Write(Response, info.Allowed.Count == 1 ? info.Allowed[0].Id : null);
                return LocalRedirect(SafeReturn());
            }
            var org = info.Allowed[0].OrganizationId;
            Vm = await PickBuilder.BuildAsync(_db, info.Allowed, org, Url.Page("/Supervisor/PickProperty")!,
                $"You cover {info.Allowed.Count} properties. Choose one to focus on, or All properties. You can switch any time from the top bar.",
                info.Selected, SupervisorView.HasChoice(HttpContext), ReturnUrl, PickError);
            return Page();
        }

        public async Task<IActionResult> OnPostAsync(string? property)
        {
            var info = await SupervisorView.ForRequestAsync(_db, HttpContext);
            if (string.Equals(property, SupervisorView.AllValue, StringComparison.OrdinalIgnoreCase))
                SupervisorView.Write(Response, null);
            else if (int.TryParse(property, out var id) && info.Allowed.Any(p => p.Id == id))
                SupervisorView.Write(Response, id);
            else
            {
                PickError = "That property is not one you cover.";
                return RedirectToPage(new { ReturnUrl });
            }
            return LocalRedirect(SafeReturn());
        }

        private string SafeReturn() =>
            !string.IsNullOrWhiteSpace(ReturnUrl) && Url.IsLocalUrl(ReturnUrl) && !ReturnUrl.StartsWith("/Supervisor/PickProperty", StringComparison.OrdinalIgnoreCase)
                ? ReturnUrl : "/Supervisor/Dashboard";
    }
}
