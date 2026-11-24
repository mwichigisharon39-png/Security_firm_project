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
public class EditModel : PageModel
{
    private readonly Security_firm_projectContext _context;

    public EditModel(Security_firm_projectContext context)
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
        if (property is null)
        {
            return NotFound();
        }
        if (!await Security_firm_project.Services.SupervisorScope.CanSeePropertyAsync(_context, User, property.Id)) return Forbid();
        Property = property;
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

        var property = await _context.Properties.FirstOrDefaultAsync(s => s.Id == Property.Id);
        if (property is null || !_context.IsInCurrentTenant(property))
        {
            return NotFound();
        }
        if (!await Security_firm_project.Services.SupervisorScope.CanSeePropertyAsync(_context, User, property.Id)) return Forbid();
        if (Math.Abs(Property.Latitude) < 0.000001 && Math.Abs(Property.Longitude) < 0.000001)
        {
            ModelState.AddModelError("Property.Latitude", "Set the property's map location (latitude and longitude cannot both be 0).");
            return Page();
        }

        // Copy only the fields the form edits onto the tracked entity. Attaching the
        // posted Property would let a crafted OrganizationId hand the property to another company.
        property.Name                 = Property.Name;
        property.Address              = Property.Address;
        property.Latitude             = Property.Latitude;
        property.Longitude            = Property.Longitude;
        property.GeofenceRadiusMeters = Property.GeofenceRadiusMeters;
        property.GeofenceBufferMeters = Property.GeofenceBufferMeters < 0 ? 0 : Property.GeofenceBufferMeters;
        property.ClientUserId         = Property.ClientUserId;

        // Guard requirements: admins only (clients request changes via the portal; supervisors can't change them).
        if (User.IsInRole("Admin") && (property.DayGuardsRequired != Property.DayGuardsRequired || property.NightGuardsRequired != Property.NightGuardsRequired))
        {
            var od = property.DayGuardsRequired; var on = property.NightGuardsRequired;
            property.DayGuardsRequired   = Security_firm_project.Services.GuardCoverage.Clamp(Property.DayGuardsRequired);
            property.NightGuardsRequired = Security_firm_project.Services.GuardCoverage.Clamp(Property.NightGuardsRequired);
            await Security_firm_project.Services.GuardAllocationService.SyncDefaultsAsync(_context, property); // keep the shift requirement rows in step
            _context.AuditLogs.Add(new AuditLog { Actor = User.Identity?.Name ?? "admin", Category = "Property", Action = "Guard Requirements Updated",
                Detail = $"Property {property.Name}: day {od}->{property.DayGuardsRequired}, night {on}->{property.NightGuardsRequired}",
                Status = "Success", Timestamp = DateTime.UtcNow, OrganizationId = property.OrganizationId, PropertyId = property.Id });
        }

        AuditTrail.Add(_context, "Property", "Property updated", User.Identity?.Name, property.Name, "Success", property.OrganizationId, property.Id);
        await _context.SaveChangesAsync();

        return RedirectToPage("./Index");
    }
}
