using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.AspNetCore.Mvc.Rendering;
using Microsoft.EntityFrameworkCore;
using Security_firm_project.Data;
using Security_firm_project.Models;
using Security_firm_project.Services;

namespace Security_firm_project.Pages.DigitalOBPages
{
    [Authorize(Roles = "Admin,Supervisor,Guard,Office")]
[HasPermission(PermissionKeys.ObCreate)]
    public class CreateModel : PageModel
    {
        private readonly Security_firm_projectContext _context;
        private readonly IEmailSender _email;
        private readonly ILogger<CreateModel> _logger;

        public CreateModel(Security_firm_projectContext context, IEmailSender email, ILogger<CreateModel> logger)
        {
            _context = context;
            _email = email;
            _logger = logger;
        }

        [BindProperty]
        public DigitalOB DigitalOB { get; set; } = default!;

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

            if (!await Security_firm_project.Services.SupervisorScope.CanSeePropertyAsync(_context, User, DigitalOB.PropertyId)) return Forbid();
            DigitalOB.Timestamp = DateTime.UtcNow;
            IndexModel.SanitizeNewEntry(DigitalOB, User);
            _context.DigitalOB.Add(DigitalOB);
            await _context.SaveChangesAsync();
            await CriticalIncidents.OnCreatedAsync(_context, _email, _logger, DigitalOB, User);

            return RedirectToPage("./Index");
        }
    }
}