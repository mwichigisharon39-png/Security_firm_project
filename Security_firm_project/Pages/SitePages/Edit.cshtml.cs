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
public class EditModel : PageModel
{
    private readonly Security_firm_projectContext _context;

    public EditModel(Security_firm_projectContext context)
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
        if (site is null)
        {
            return NotFound();
        }
        if (!await Security_firm_project.Services.SupervisorScope.CanSeeSiteAsync(_context, User, site.Id)) return Forbid();
        Site = site;
        return Page();
    }

    // To protect from overposting attacks, enable the specific properties you want to bind to.
    // For more details, see https://aka.ms/RazorPagesCRUD.
    public async Task<IActionResult> OnPostAsync()
    {
        if (!ModelState.IsValid)
        {
            return Page();
        }

        var site = await _context.Site.FirstOrDefaultAsync(s => s.Id == Site.Id);
        if (site is null || !_context.IsInCurrentTenant(site))
        {
            return NotFound();
        }
        if (!await Security_firm_project.Services.SupervisorScope.CanSeeSiteAsync(_context, User, site.Id)) return Forbid();

        // Copy only the fields the form edits onto the tracked entity. Attaching the
        // posted Site would let a crafted OrganizationId hand the site to another company.
        site.Name                 = Site.Name;
        site.Address              = Site.Address;
        site.Latitude             = Site.Latitude;
        site.Longitude            = Site.Longitude;
        site.GeofenceRadiusMeters = Site.GeofenceRadiusMeters;
        site.GeofenceBufferMeters = Site.GeofenceBufferMeters < 0 ? 0 : Site.GeofenceBufferMeters;
        site.ClientUserId         = Site.ClientUserId;

        // Guard requirements: admins only (clients request changes via the portal; supervisors can't change them).
        if (User.IsInRole("Admin") && (site.DayGuardsRequired != Site.DayGuardsRequired || site.NightGuardsRequired != Site.NightGuardsRequired))
        {
            var od = site.DayGuardsRequired; var on = site.NightGuardsRequired;
            site.DayGuardsRequired   = Security_firm_project.Services.GuardCoverage.Clamp(Site.DayGuardsRequired);
            site.NightGuardsRequired = Security_firm_project.Services.GuardCoverage.Clamp(Site.NightGuardsRequired);
            _context.AuditLogs.Add(new AuditLog { Actor = User.Identity?.Name ?? "admin", Category = "Site", Action = "Guard Requirements Updated",
                Detail = $"{site.Name}: day {od} -> {site.DayGuardsRequired}, night {on} -> {site.NightGuardsRequired} (set by admin)", Status = "Success", Timestamp = DateTime.UtcNow });
        }

        await _context.SaveChangesAsync();

        return RedirectToPage("./Index");
    }
}
