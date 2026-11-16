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
        public List<Site> Sites { get; set; } = new();
        public List<ShiftRoster.SlotInfo> Slots { get; set; } = new();
        public List<ShiftRoster.GuardStatus> Candidates { get; set; } = new();
        public List<ShiftAssignment> Rows { get; set; } = new();
        public int MinRestHours { get; set; }

        [BindProperty(SupportsGet = true)] public int? RegionId { get; set; }
        [BindProperty(SupportsGet = true)] public int? ZoneId { get; set; }
        [BindProperty(SupportsGet = true)] public int? SiteId { get; set; }
        [BindProperty(SupportsGet = true)] public string? ShiftName { get; set; }
        [BindProperty(SupportsGet = true)] public DateTime? Date { get; set; }

        [TempData] public string? StatusMessage { get; set; }
        [TempData] public bool IsSuccess { get; set; }

        public async Task OnGetAsync()
        {
            await LoadAsync();
        }

        public async Task<IActionResult> OnPostAssignAsync(int siteId, string shiftName, DateTime date, int[]? guardUserIds, bool asCover, string? notes)
        {
            var (ok, msg, _) = await ShiftRoster.AssignAsync(_db, User, _config, siteId, date, shiftName,
                guardUserIds ?? Array.Empty<int>(), asCover, notes);
            IsSuccess = ok;
            StatusMessage = msg;
            return RedirectToPage(new { siteId, shiftName, date = date.ToString("yyyy-MM-dd") });
        }

        public async Task<IActionResult> OnPostRemoveAsync(int id, int? siteId, string? shiftName, DateTime? date)
        {
            var (ok, msg) = await ShiftRoster.RemoveAsync(_db, User, id);
            IsSuccess = ok;
            StatusMessage = msg;
            return RedirectToPage(new { siteId, shiftName, date = date?.ToString("yyyy-MM-dd") });
        }

        private async Task LoadAsync()
        {
            MinRestHours = ShiftRoster.MinRestHours(_config);
            var orgId = await ShiftResolver.ResolveOrgIdAsync(_db, User);
            var scopeSites = await SupervisorScope.VisibleSiteIdsAsync(_db, User);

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

            var sitesQ = _db.Site.AsNoTracking().Include(s => s.Zone)
                .Where(s => s.OrganizationId == orgId);
            if (scopeSites != null)
                sitesQ = sitesQ.Where(s => scopeSites.Contains(s.Id));
            Sites = await sitesQ.OrderBy(s => s.Name).ToListAsync();

            var day = (Date ?? KenyaTime.Today()).Date;
            Date = day;
            Slots = await ShiftRoster.SlotsForDateAsync(_db, orgId, day);
            if (string.IsNullOrWhiteSpace(ShiftName) || ShiftRoster.FindSlot(Slots, ShiftName) == null)
                ShiftName = Slots.FirstOrDefault()?.Name ?? "Day";

            if (SiteId is int sid && Sites.Any(s => s.Id == sid))
            {
                var site = Sites.First(s => s.Id == sid);
                // Sync cascade selects from the chosen site.
                ZoneId ??= site.ZoneId;
                RegionId ??= site.Zone?.RegionId;
                var slot = ShiftRoster.FindSlot(Slots, ShiftName)!;
                Candidates = await ShiftRoster.CandidatesAsync(_db, orgId, site, day, slot, MinRestHours);
                Rows = await ShiftRoster.ForSiteDateAsync(_db, sid, day);
            }
        }
    }
}
