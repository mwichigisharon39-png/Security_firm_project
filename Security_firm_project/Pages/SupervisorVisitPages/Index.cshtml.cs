using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.AspNetCore.Mvc.Rendering;
using Microsoft.EntityFrameworkCore;
using Security_firm_project.Data;
using Security_firm_project.Models;

namespace Security_firm_project.Pages.SupervisorVisitPages
{
    [Authorize(Roles = "Admin,Supervisor")]
    public class IndexModel : PageModel
    {
        private readonly Security_firm_projectContext _context;
        public IndexModel(Security_firm_projectContext context) => _context = context;

        [BindProperty] public SupervisorVisit NewVisit { get; set; } = default!;
        public SelectList SiteList { get; set; } = default!;

        public List<SupervisorVisit> Visits { get; set; } = new();

        [TempData] public string StatusMessage { get; set; } = string.Empty;
        [TempData] public bool   IsSuccess     { get; set; }

        public async Task OnGetAsync()
        {
            await LoadAsync();
        }

        public async Task<IActionResult> OnPostAsync()
        {
            if (!await Security_firm_project.Services.SupervisorScope.CanSeeSiteAsync(_context, User, NewVisit.SiteId)) return Forbid();
            NewVisit.VisitTime = DateTime.UtcNow;
            _context.Supervisorvisits.Add(NewVisit);
            await _context.SaveChangesAsync();
            IsSuccess     = true;
            StatusMessage = "Visit logged successfully.";
            return RedirectToPage();
        }

        public async Task<IActionResult> OnPostDeleteAsync(int id)
        {
            var visit = await _context.Supervisorvisits.FindAsync(id);
            if (visit != null && !await Security_firm_project.Services.SupervisorScope.CanSeeSiteAsync(_context, User, visit.SiteId)) return Forbid();
            if (visit != null) { _context.Supervisorvisits.Remove(visit); await _context.SaveChangesAsync(); }
            StatusMessage = "Visit deleted.";
            IsSuccess     = false;
            return RedirectToPage();
        }

        private async Task LoadAsync()
        {
            SiteList = new SelectList(await (await Security_firm_project.Services.SupervisorScope.ApplyAsync(_context, User, _context.Site)).ToListAsync(), "Id", "Name");
            var scopeIds = await Security_firm_project.Services.SupervisorScope.VisibleSiteIdsAsync(_context, User);
            Visits   = await _context.Supervisorvisits
                .Include(v => v.Site)
                .Where(v => scopeIds == null || (v.SiteId.HasValue && scopeIds.Contains(v.SiteId.Value)))
                .OrderByDescending(v => v.VisitTime)
                .Take(50)
                .ToListAsync();
        }
    }
}
