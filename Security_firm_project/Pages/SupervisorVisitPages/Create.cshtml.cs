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
    public class CreateModel : PageModel
    {
        private readonly Security_firm_projectContext _context;

        public CreateModel(Security_firm_projectContext context)
        {
            _context = context;
        }

        [BindProperty]
        public SupervisorVisit SupervisorVisit { get; set; } = default!;

        public SelectList PropertyList { get; set; } = default!;

        public async Task<IActionResult> OnGetAsync()
        {
            PropertyList = new SelectList(await (await Security_firm_project.Services.SupervisorScope.ApplyAsync(_context, User, _context.Properties)).ToListAsync(), "Id", "PropertyName");
            return Page();
        }

        public async Task<IActionResult> OnPostAsync()
        {
            if (!ModelState.IsValid)
            {
                PropertyList = new SelectList(await (await Security_firm_project.Services.SupervisorScope.ApplyAsync(_context, User, _context.Properties)).ToListAsync(), "Id", "PropertyName");
                return Page();
            }

            if (!await Security_firm_project.Services.SupervisorScope.CanSeePropertyAsync(_context, User, SupervisorVisit.PropertyId)) return Forbid();
            SupervisorVisit.VisitTime = DateTime.UtcNow;
            _context.Supervisorvisits.Add(SupervisorVisit);
            await _context.SaveChangesAsync();

            return RedirectToPage("./Index");
        }
    }
}