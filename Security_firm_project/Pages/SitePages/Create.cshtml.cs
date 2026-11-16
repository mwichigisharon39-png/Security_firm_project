using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;
using Security_firm_project.Models;
using Security_firm_project.Data;
using Security_firm_project.Services;

namespace Security_firm_project.Pages.SitePages;

[Authorize(Roles = "Admin,Supervisor,Office")]
[HasPermission(PermissionKeys.SitesManage)]
public class CreateModel : PageModel
{
    private readonly Security_firm_projectContext _context;

    public CreateModel(Security_firm_projectContext context)
    {
        _context = context;
    }

    public IActionResult OnGet()
    {
        return Page();
    }

    [BindProperty]
    public Site Site { get; set; } = default!;

    // To protect from overposting attacks, see https://aka.ms/RazorPagesCRUD.
    public async Task<IActionResult> OnPostAsync()
    {
        if (!ModelState.IsValid)
        {
            return Page();
        }

        var orgId = _context.TenantOrganizationId;
        if (orgId.HasValue && orgId.Value <= 0)
        {
            return Forbid();
        }

        // Never trust a posted OrganizationId — a site belongs to the caller's tenant.
        Site.OrganizationId = orgId;
        _context.Site.Add(Site);
        await _context.SaveChangesAsync();

        return RedirectToPage("./Index");
    }
}
