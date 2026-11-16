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
public class DeleteModel : PageModel
{
    private readonly Security_firm_projectContext _context;

    public DeleteModel(Security_firm_projectContext context)
    {
        _context = context;
    }

    [BindProperty]
    public Site Site { get; set; } = default!;

    public async Task<IActionResult> OnGetAsync(int? id)
    {
        if (id is null)
        {
            return NotFound();
        }

        var site = await _context.Site.FirstOrDefaultAsync(m => m.Id == id);
        if (site is null || !_context.IsInCurrentTenant(site))
        {
            return NotFound();
        }
        if (!await Security_firm_project.Services.SupervisorScope.CanSeeSiteAsync(_context, User, site.Id)) return Forbid();
        else
        {
            Site = site;
        }

        return Page();
    }

    public async Task<IActionResult> OnPostAsync(int? id)
    {
        if (id is null)
        {
            return NotFound();
        }

        var site = await _context.Site.FirstOrDefaultAsync(m => m.Id == id);
        if (!_context.IsInCurrentTenant(site))
        {
            return NotFound();
        }
        if (!await Security_firm_project.Services.SupervisorScope.CanSeeSiteAsync(_context, User, site!.Id)) return Forbid();

        Site = site!;
        await Security_firm_project.Services.PatrolService.RemoveForSiteAsync(_context, Site.Id);
        _context.Site.Remove(Site);
        await _context.SaveChangesAsync();

        return RedirectToPage("./Index");
    }
}
