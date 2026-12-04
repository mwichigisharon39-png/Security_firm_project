using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;
using Security_firm_project.Data;
using Security_firm_project.Models;
using Security_firm_project.Services;

namespace Security_firm_project.Pages.PropertyPages
{
    [Authorize(Roles = "Admin,Supervisor,Office")]
[HasPermission(PermissionKeys.PropertiesManage)]
    public class IndexModel : PageModel
    {
        private readonly Security_firm_projectContext _context;
        public IndexModel(Security_firm_projectContext context) => _context = context;

        [BindProperty] public Property NewProperty { get; set; } = default!;

        public List<Property> Properties { get; set; } = new();

        public Dictionary<int, int> TodayCheckInsByProperty { get; set; } = new();
        public Dictionary<int, int> IncidentCountByProperty { get; set; } = new();
        /// <summary>Guards required vs on site for the shift running now (temporary cover candidates).</summary>
        public Dictionary<int, GuardCoverAssignment.PropertyCoverState> ShiftCoverByProperty { get; set; } = new();
        public string? CurrentShiftLabel { get; set; }

        [TempData] public string StatusMessage { get; set; } = string.Empty;
        [TempData] public bool IsSuccess { get; set; }

        public async Task OnGetAsync()
        {
            await LoadAsync();
        }

        public async Task<IActionResult> OnPostAssignCoverAsync(int propertyId, int coverUserId, int? missingUserId, string? note, bool confirmCover)
        {
            if (!await SupervisorScope.CanSeePropertyAsync(_context, User, propertyId))
                return Forbid();

            // Supervisors: same-site candidates only (allowCrossProperty false). Admins on this page may cross-site.
            var allowCross = User.IsInRole("Admin") || User.IsInRole("SuperAdmin");
            var (ok, msg) = await GuardCoverAssignment.AssignAsync(_context, User, propertyId, coverUserId, missingUserId, note,
                allowCrossProperty: allowCross, confirmed: confirmCover);
            IsSuccess = ok;
            StatusMessage = msg;
            return RedirectToPage();
        }

        public async Task<IActionResult> OnPostAddAsync()
        {
            if (!User.IsInRole("Admin"))
            {
                return Forbid();
            }
            var orgId = _context.TenantOrganizationId;
            if (!orgId.HasValue || orgId.Value <= 0)
            {
                IsSuccess = false;
                StatusMessage = "Your account is not linked to a company, so a property cannot be created.";
                return RedirectToPage();
            }

            if (Math.Abs(NewProperty.Latitude) < 0.000001 && Math.Abs(NewProperty.Longitude) < 0.000001)
            {
                IsSuccess = false;
                StatusMessage = "Set the property's map location (latitude and longitude cannot both be 0).";
                return RedirectToPage();
            }

            // Never trust a posted OrganizationId — a property belongs to the caller's tenant.
            NewProperty.OrganizationId = orgId.Value;
            var (typeId, subTypeId) = await PropertyDefaults.EnsureTypeAsync(_context, orgId.Value);
            if (NewProperty.PropertyTypeId <= 0) NewProperty.PropertyTypeId = typeId;
            if (NewProperty.PropertySubTypeId <= 0) NewProperty.PropertySubTypeId = subTypeId;
            _context.Properties.Add(NewProperty);
            await _context.SaveChangesAsync();
            AuditTrail.Add(_context, "Property", "Property created", User.Identity?.Name, NewProperty.Name, "Success", orgId, NewProperty.Id);
            await _context.SaveChangesAsync();
            IsSuccess = true;
            StatusMessage = $"Property \"{NewProperty.Name}\" added successfully.";
            return RedirectToPage();
        }

        public async Task<IActionResult> OnPostDeleteAsync(int id)
        {
            if (!User.IsInRole("Admin"))
            {
                return Forbid();
            }
            var property = await _context.Properties.FirstOrDefaultAsync(s => s.Id == id);
            if (!_context.IsInCurrentTenant(property))
            {
                IsSuccess = false;
                StatusMessage = "That property does not belong to your company.";
                return RedirectToPage();
            }

            await Security_firm_project.Services.PatrolService.RemoveForPropertyAsync(_context, property!.Id,
                HttpContext.RequestServices.GetRequiredService<Security_firm_project.Services.IUploadStorage>(), Security_firm_project.Services.PhotoLibrary.ActorOf(User));
            _context.Properties.Remove(property!);
            await _context.SaveChangesAsync();
            StatusMessage = $"Property \"{property!.Name}\" deleted.";
            IsSuccess = false;
            return RedirectToPage();
        }

        private async Task LoadAsync()
        {
            // Supervisors only see the properties they head; admins see every property.
            var scopeIds = await SupervisorScope.VisiblePropertyIdsAsync(_context, User);
            Properties = await _context.Properties.Include(s => s.Zone)!.ThenInclude(z => z!.Region).Where(s => scopeIds == null || scopeIds.Contains(s.Id)).ToListAsync();

            var today = KenyaTime.TodayStartUtc(); // start of today in Kenya (EAT), as UTC

            var checkIns = await _context.Attendance
                .Where(a => a.Timestamp >= today && a.PropertyId.HasValue && (scopeIds == null || scopeIds.Contains(a.PropertyId.Value)))
                .GroupBy(a => a.PropertyId!.Value)
                .Select(g => new { g.Key, Count = g.Count() })
                .ToListAsync();

            var incidents = await (await GuardIncidentScope.ApplyAsync(_context, User, _context.DigitalOB))
                .Where(d => scopeIds == null || scopeIds.Contains(d.PropertyId))
                .GroupBy(d => d.PropertyId)
                .Select(g => new { g.Key, Count = g.Count() })
                .ToListAsync();

            TodayCheckInsByProperty = checkIns.ToDictionary(x => x.Key, x => x.Count);
            IncidentCountByProperty = incidents.ToDictionary(x => x.Key, x => x.Count);

            var allowCross = User.IsInRole("Admin") || User.IsInRole("SuperAdmin");
            var states = await GuardCoverAssignment.LoadStatesAsync(_context, User, Properties, allowCrossProperty: allowCross);
            ShiftCoverByProperty = states.ToDictionary(s => s.Property.Id);
            CurrentShiftLabel = states.FirstOrDefault()?.ShiftName;
        }
    }
}