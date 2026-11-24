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
    public Property Property { get; set; } = default!;

    // To protect from overposting attacks, see https://aka.ms/RazorPagesCRUD.
    public async Task<IActionResult> OnPostAsync()
    {
        if (Math.Abs(Property.Latitude) < 0.000001 && Math.Abs(Property.Longitude) < 0.000001)
            ModelState.AddModelError("Property.Latitude", "Set the property's map location (latitude and longitude cannot both be 0).");
        if (!ModelState.IsValid)
        {
            return Page();
        }

        var orgId = _context.TenantOrganizationId;
        if (!orgId.HasValue || orgId.Value <= 0)
        {
            return Forbid();
        }

        // Never trust a posted OrganizationId — a property belongs to the caller's tenant.
        Property.OrganizationId = orgId.Value;
        var (typeId, subTypeId) = await PropertyDefaults.EnsureTypeAsync(_context, orgId.Value);
        if (Property.PropertyTypeId <= 0) Property.PropertyTypeId = typeId;
        if (Property.PropertySubTypeId <= 0) Property.PropertySubTypeId = subTypeId;
        _context.Properties.Add(Property);
        await _context.SaveChangesAsync();
        AuditTrail.Add(_context, "Property", "Property created", User.Identity?.Name, Property.Name, "Success", orgId, Property.Id);
        await _context.SaveChangesAsync();

        return RedirectToPage("./Index");
    }
}
