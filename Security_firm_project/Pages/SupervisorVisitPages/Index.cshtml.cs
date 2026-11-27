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
        public SelectList PropertyList { get; set; } = default!;

        public List<SupervisorVisit> Visits { get; set; } = new();

        [TempData] public string StatusMessage { get; set; } = string.Empty;
        [TempData] public bool   IsSuccess     { get; set; }

        public async Task OnGetAsync()
        {
            await LoadAsync();
        }

        public async Task<IActionResult> OnPostAsync()
        {
            if (!await Security_firm_project.Services.SupervisorScope.CanSeePropertyAsync(_context, User, NewVisit.PropertyId)) return Forbid();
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
            if (visit != null && (!await Security_firm_project.Services.OrgScope.PropertyInOrgAsync(_context, visit.PropertyId)
                || !await Security_firm_project.Services.SupervisorScope.CanSeePropertyAsync(_context, User, visit.PropertyId))) return Forbid();
            if (visit != null) { _context.Supervisorvisits.Remove(visit); await _context.SaveChangesAsync(); }
            StatusMessage = "Visit deleted.";
            IsSuccess     = false;
            return RedirectToPage();
        }

        private async Task LoadAsync()
        {
            PropertyList = new SelectList(await (await Security_firm_project.Services.SupervisorScope.ApplyAsync(_context, User, _context.Properties)).ToListAsync(), "Id", "Name");
            var scopeIds = await Security_firm_project.Services.SupervisorScope.VisiblePropertyIdsAsync(_context, User);
            Visits   = await _context.Supervisorvisits
                .Include(v => v.Property)
                .Where(v => scopeIds == null || (v.PropertyId.HasValue && scopeIds.Contains(v.PropertyId.Value)))
                .OrderByDescending(v => v.VisitTime)
                .Take(50)
                .ToListAsync();
        }
    }
}
