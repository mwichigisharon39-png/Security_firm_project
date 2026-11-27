using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;
using Security_firm_project.Data;
using Security_firm_project.Models;
using Security_firm_project.Services;
using System.Security.Claims;

namespace Security_firm_project.Pages.Roster
{
    [Authorize(Roles = "Admin,Supervisor,Office")]
[HasPermission(PermissionKeys.RosterAssign)]
    public class IndexModel : PageModel
    {
        private readonly Security_firm_projectContext _db;
        private readonly IConfiguration _config;

        public IndexModel(Security_firm_projectContext db, IConfiguration config)
        {
            _db = db;
            _config = config;
        }

        public List<Region> Regions { get; set; } = new();
        public List<Zone> Zones { get; set; } = new();
        public List<Property> Properties { get; set; } = new();
        public List<ShiftRoster.SlotInfo> Slots { get; set; } = new();
        public List<ShiftRoster.GuardStatus> Candidates { get; set; } = new();
        public List<ShiftAssignment> Rows { get; set; } = new();
        public int MinRestHours { get; set; }

        [BindProperty(SupportsGet = true)] public int? RegionId { get; set; }
        [BindProperty(SupportsGet = true)] public int? ZoneId { get; set; }
        [BindProperty(SupportsGet = true)] public int? PropertyId { get; set; }
        [BindProperty(SupportsGet = true)] public string? ShiftName { get; set; }
        [BindProperty(SupportsGet = true)] public DateTime? Date { get; set; }

        [TempData] public string? StatusMessage { get; set; }
        [TempData] public bool IsSuccess { get; set; }

        public async Task OnGetAsync()
        {
            await LoadAsync();
        }

        public async Task<IActionResult> OnPostAssignAsync(int propertyId, string shiftName, DateTime date, int[]? guardUserIds, bool asCover, string? notes)
        {
            var (ok, msg, _) = await ShiftRoster.AssignAsync(_db, User, _config, propertyId, date, shiftName,
                guardUserIds ?? Array.Empty<int>(), asCover, notes);
            IsSuccess = ok;
            StatusMessage = msg;
            return RedirectToPage(new { propertyId, shiftName, date = date.ToString("yyyy-MM-dd") });
        }

        public async Task<IActionResult> OnPostRemoveAsync(int id, int? propertyId, string? shiftName, DateTime? date)
        {
            var (ok, msg) = await ShiftRoster.RemoveAsync(_db, User, id);
            IsSuccess = ok;
            StatusMessage = msg;
            return RedirectToPage(new { propertyId, shiftName, date = date?.ToString("yyyy-MM-dd") });
        }

        private async Task LoadAsync()
        {
            MinRestHours = ShiftRoster.MinRestHours(_config);
            var orgId = await ShiftResolver.ResolveOrgIdAsync(_db, User);
            var scopeProperties = await SupervisorScope.VisiblePropertyIdsAsync(_db, User);

            Regions = await _db.Regions.AsNoTracking()
                .Where(r => r.OrganizationId == orgId && r.IsActive)
                .OrderBy(r => r.Name).ToListAsync();
            if (await SupervisorScope.VisibleRegionIdsAsync(_db, User) is { } rids)
                Regions = Regions.Where(r => rids.Contains(r.Id)).ToList();

            Zones = await _db.Zones.AsNoTracking()
                .Where(z => z.OrganizationId == orgId)
                .OrderBy(z => z.Name).ToListAsync();
            if (await SupervisorScope.VisibleZoneIdsAsync(_db, User) is { } zids)
                Zones = Zones.Where(z => zids.Contains(z.Id)).ToList();

            var propertiesQ = _db.Properties.AsNoTracking().Include(s => s.Zone)
                .Where(s => s.OrganizationId == orgId);
            if (scopeProperties != null)
                propertiesQ = propertiesQ.Where(s => scopeProperties.Contains(s.Id));
            Properties = await propertiesQ.OrderBy(s => s.Name).ToListAsync();

            var today = KenyaTime.Today();
            var day = (Date ?? today).Date;
            if (day < ShiftRoster.WindowStart()) day = ShiftRoster.WindowStart();
            if (day > ShiftRoster.WindowEnd()) day = ShiftRoster.WindowEnd();
            Date = day;
            Slots = await ShiftRoster.SlotsForDateAsync(_db, orgId, day, PropertyId);
            if (string.IsNullOrWhiteSpace(ShiftName) || ShiftRoster.FindSlot(Slots, ShiftName) == null)
                ShiftName = Slots.FirstOrDefault()?.Name ?? "Day";

            if (PropertyId is int sid && Properties.Any(s => s.Id == sid))
            {
                var property = Properties.First(s => s.Id == sid);
                // Sync cascade selects from the chosen property.
                ZoneId ??= property.ZoneId;
                RegionId ??= property.Zone?.RegionId;
                var slot = ShiftRoster.FindSlot(Slots, ShiftName)!;
                Candidates = await ShiftRoster.CandidatesAsync(_db, orgId, property, day, slot, MinRestHours);
                Rows = await ShiftRoster.ForPropertyDateAsync(_db, sid, day);
            }
        }
    }
}
