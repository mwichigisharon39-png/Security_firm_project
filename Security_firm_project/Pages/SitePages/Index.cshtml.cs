using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;
using Security_firm_project.Data;
using Security_firm_project.Models;
using Security_firm_project.Services;

namespace Security_firm_project.Pages.SitePages
{
    [Authorize(Roles = "Admin,Supervisor,Office")]
[HasPermission(PermissionKeys.SitesManage)]
    public class IndexModel : PageModel
    {
        private readonly Security_firm_projectContext _context;
        public IndexModel(Security_firm_projectContext context) => _context = context;

        [BindProperty] public Site NewSite { get; set; } = default!;

        public List<Site> Sites { get; set; } = new();

        public Dictionary<int, int> TodayCheckInsBySite { get; set; } = new();
        public Dictionary<int, int> IncidentCountBySite { get; set; } = new();
        /// <summary>Guards required vs on site for the shift running now (temporary cover candidates).</summary>
        public Dictionary<int, GuardCoverAssignment.SiteCoverState> ShiftCoverBySite { get; set; } = new();
        public string? CurrentShiftLabel { get; set; }

        [TempData] public string StatusMessage { get; set; } = string.Empty;
        [TempData] public bool IsSuccess { get; set; }

        public async Task OnGetAsync()
        {
            await LoadAsync();
        }

        public async Task<IActionResult> OnPostAssignCoverAsync(int siteId, int coverUserId, int? missingUserId, string? note, bool confirmCover)
        {
            if (!await SupervisorScope.CanSeeSiteAsync(_context, User, siteId))
                return Forbid();

            // Supervisors: same-site candidates only (allowCrossSite false). Admins on this page may cross-site.
            var allowCross = User.IsInRole("Admin") || User.IsInRole("SuperAdmin");
            var (ok, msg) = await GuardCoverAssignment.AssignAsync(_context, User, siteId, coverUserId, missingUserId, note,
                allowCrossSite: allowCross, confirmed: confirmCover);
            IsSuccess = ok;
            StatusMessage = msg;
            return RedirectToPage();
        }

        public async Task<IActionResult> OnPostAddAsync()
        {
            if (!User.IsInRole("Admin") && !User.IsInRole("Supervisor"))
            {
                return Forbid();
            }
            var orgId = _context.TenantOrganizationId;
            if (orgId.HasValue && orgId.Value <= 0)
            {
                IsSuccess = false;
                StatusMessage = "Your account is not linked to a company, so a site cannot be created.";
                return RedirectToPage();
            }

            // Never trust a posted OrganizationId â€” a site belongs to the caller's tenant.
            NewSite.OrganizationId = orgId;
            _context.Site.Add(NewSite);
            await _context.SaveChangesAsync();
            IsSuccess = true;
            StatusMessage = $"Site \"{NewSite.Name}\" added successfully.";
            return RedirectToPage();
        }

        public async Task<IActionResult> OnPostDeleteAsync(int id)
        {
            if (!User.IsInRole("Admin"))
            {
                return Forbid();
            }
            var site = await _context.Site.FirstOrDefaultAsync(s => s.Id == id);
            if (!_context.IsInCurrentTenant(site))
            {
                IsSuccess = false;
                StatusMessage = "That site does not belong to your company.";
                return RedirectToPage();
            }

            await Security_firm_project.Services.PatrolService.RemoveForSiteAsync(_context, site!.Id);
            _context.Site.Remove(site!);
            await _context.SaveChangesAsync();
            StatusMessage = $"Site \"{site!.Name}\" deleted.";
            IsSuccess = false;
            return RedirectToPage();
        }

        private async Task LoadAsync()
        {
            // Supervisors only see the sites they head; admins see every site.
            var scopeIds = await SupervisorScope.VisibleSiteIdsAsync(_context, User);
            Sites = await _context.Site.Include(s => s.Zone)!.ThenInclude(z => z!.Region).Where(s => scopeIds == null || scopeIds.Contains(s.Id)).ToListAsync();

            var today = DateTime.UtcNow.Date;

            var checkIns = await _context.Attendance
                .Where(a => a.Timestamp >= today && a.SiteId.HasValue && (scopeIds == null || scopeIds.Contains(a.SiteId.Value)))
                .GroupBy(a => a.SiteId!.Value)
                .Select(g => new { g.Key, Count = g.Count() })
                .ToListAsync();

            var incidents = await (await GuardIncidentScope.ApplyAsync(_context, User, _context.DigitalOB))
                .Where(d => scopeIds == null || scopeIds.Contains(d.SiteId))
                .GroupBy(d => d.SiteId)
                .Select(g => new { g.Key, Count = g.Count() })
                .ToListAsync();

            TodayCheckInsBySite = checkIns.ToDictionary(x => x.Key, x => x.Count);
            IncidentCountBySite = incidents.ToDictionary(x => x.Key, x => x.Count);

            var allowCross = User.IsInRole("Admin") || User.IsInRole("SuperAdmin");
            var states = await GuardCoverAssignment.LoadStatesAsync(_context, User, Sites, allowCrossSite: allowCross);
            ShiftCoverBySite = states.ToDictionary(s => s.Site.Id);
            CurrentShiftLabel = states.FirstOrDefault()?.ShiftName;
        }
    }
}