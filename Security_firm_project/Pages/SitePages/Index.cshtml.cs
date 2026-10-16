using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;
using Security_firm_project.Data;
using Security_firm_project.Models;

namespace Security_firm_project.Pages.SitePages
{
    [Authorize(Roles = "Admin,Supervisor")]
    public class IndexModel : PageModel
    {
        private readonly Security_firm_projectContext _context;
        public IndexModel(Security_firm_projectContext context) => _context = context;

        // ── Add-Site form ───────────────────────────────────────────
        [BindProperty] public Site NewSite { get; set; } = default!;

        // ── Sites list ──────────────────────────────────────────────
        public List<Site> Sites { get; set; } = new();

        // ── Per-site live stats ─────────────────────────────────────
        public Dictionary<int, int> TodayCheckInsBySite     { get; set; } = new();
        public Dictionary<int, int> IncidentCountBySite     { get; set; } = new();
        /// <summary>Guards required vs on site for the shift running now.</summary>

        [TempData] public string StatusMessage { get; set; } = string.Empty;
        [TempData] public bool   IsSuccess     { get; set; }

        public async Task OnGetAsync()
        {
            await LoadAsync();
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
                IsSuccess     = false;
                StatusMessage = "Your account is not linked to a company, so a site cannot be created.";
                return RedirectToPage();
            }

            // Never trust a posted OrganizationId — a site belongs to the caller's tenant.
            NewSite.OrganizationId = orgId;
            _context.Site.Add(NewSite);
            await _context.SaveChangesAsync();
            IsSuccess     = true;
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
                IsSuccess     = false;
                StatusMessage = "That site does not belong to your company.";
                return RedirectToPage();
            }

            _context.Site.Remove(site!);
            await _context.SaveChangesAsync();
            StatusMessage = $"Site \"{site!.Name}\" deleted.";
            IsSuccess     = false;
            return RedirectToPage();
        }

        private async Task LoadAsync()
        {
            Sites = await _context.Site.Include(s => s.Zone).ToListAsync();

            var today = DateTime.UtcNow.Date;

            var checkIns = await _context.Attendance
                .Where(a => a.Timestamp >= today && a.SiteId.HasValue)
                .GroupBy(a => a.SiteId!.Value)
                .Select(g => new { g.Key, Count = g.Count() })
                .ToListAsync();

            var incidents = await (await Security_firm_project.Services.GuardIncidentScope.ApplyAsync(_context, User, _context.DigitalOB))
                .GroupBy(d => d.SiteId)
                .Select(g => new { g.Key, Count = g.Count() })
                .ToListAsync();

            TodayCheckInsBySite = checkIns.ToDictionary(x => x.Key, x => x.Count);
            IncidentCountBySite = incidents.ToDictionary(x => x.Key, x => x.Count);
        }
    }
}
