using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;
using Security_firm_project.Models;
using Security_firm_project.Data;
using Security_firm_project.Services;

namespace Security_firm_project.Pages.PropertyPages;

[Authorize(Roles = "Admin")]
[HasPermission(PermissionKeys.PropertiesManage)]
public class DeleteModel : PageModel
{
    private readonly Security_firm_projectContext _context;

    public DeleteModel(Security_firm_projectContext context)
    {
        _context = context;
    }

    [BindProperty]
    public Property Property { get; set; } = default!;

    public async Task<IActionResult> OnGetAsync(int? id)
    {
        if (id is null)
        {
            return NotFound();
        }

        var property = await _context.Properties.FirstOrDefaultAsync(m => m.Id == id);
        if (property is null || !_context.IsInCurrentTenant(property))
        {
            return NotFound();
        }
        if (!await Security_firm_project.Services.SupervisorScope.CanSeePropertyAsync(_context, User, property.Id)) return Forbid();
        else
        {
            Property = property;
        }

        return Page();
    }

    public async Task<IActionResult> OnPostAsync(int? id)
    {
        if (id is null)
        {
            return NotFound();
        }

        var property = await _context.Properties.FirstOrDefaultAsync(m => m.Id == id);
        if (!_context.IsInCurrentTenant(property))
        {
            return NotFound();
        }
        if (!await Security_firm_project.Services.SupervisorScope.CanSeePropertyAsync(_context, User, property!.Id)) return Forbid();

        Property = property!;
        await Security_firm_project.Services.PatrolService.RemoveForPropertyAsync(_context, Property.Id,
            HttpContext.RequestServices.GetRequiredService<Security_firm_project.Services.IUploadStorage>(), Security_firm_project.Services.PhotoLibrary.ActorOf(User));
        _context.Properties.Remove(Property);
        await _context.SaveChangesAsync();

        return RedirectToPage("./Index");
    }
}
