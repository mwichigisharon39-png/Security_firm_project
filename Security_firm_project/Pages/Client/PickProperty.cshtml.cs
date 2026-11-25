using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Security_firm_project.Data;
using Security_firm_project.Services;

namespace Security_firm_project.Pages.Client
{
    /// <summary>
    /// NAN-26: "Pick a property to start with" for clients (main login) who own more than one property, and the POST target of
    /// the client top-bar "Viewing" switcher. Validated against the client's own properties; stored in a cookie (no schema change).
    /// A property-portal session is bound to one property and never comes here.
    /// </summary>
    [Authorize(Roles = "Client")]
    public class PickPropertyModel : PageModel
    {
        private readonly Security_firm_projectContext _db;
        public PickPropertyModel(Security_firm_projectContext db) => _db = db;
        public PickVm Vm { get; private set; } = new();
        [BindProperty(SupportsGet = true)] public string? ReturnUrl { get; set; }
        [TempData] public string? PickError { get; set; }

        public async Task<IActionResult> OnGetAsync()
        {
            if (PropertyPortal.PortalSessionSlug(User) != null) return Redirect("/Client/Dashboard");
            var info = await ClientView.ForRequestAsync(_db, HttpContext);
            if (info.Allowed.Count <= 1)
            {
                ClientView.Write(Response, info.Allowed.Count == 1 ? info.Allowed[0].Id : null);
                return LocalRedirect(SafeReturn());
            }
            Vm = await PickBuilder.BuildAsync(_db, info.Allowed, info.Allowed[0].OrganizationId, Url.Page("/Client/PickProperty")!,
                $"You have {info.Allowed.Count} properties with us. Choose one to start with, or All properties. You can switch any time from the top bar.",
                info.Selected, ClientView.HasChoice(HttpContext), ReturnUrl, PickError);
            return Page();
        }

        public async Task<IActionResult> OnPostAsync(string? property)
        {
            var info = await ClientView.ForRequestAsync(_db, HttpContext);
            if (string.Equals(property, SupervisorView.AllValue, StringComparison.OrdinalIgnoreCase))
                ClientView.Write(Response, null);
            else if (int.TryParse(property, out var id) && info.Allowed.Any(p => p.Id == id))
                ClientView.Write(Response, id);
            else
            {
                PickError = "That property is not one of yours.";
                return RedirectToPage(new { ReturnUrl });
            }
            return LocalRedirect(SafeReturn());
        }

        private string SafeReturn() =>
            !string.IsNullOrWhiteSpace(ReturnUrl) && Url.IsLocalUrl(ReturnUrl) && !ReturnUrl.StartsWith("/Client/PickProperty", StringComparison.OrdinalIgnoreCase)
                ? ReturnUrl : "/Client/Dashboard";
    }
}
