using System;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;
using Security_firm_project.Data;
using Security_firm_project.Models;
using Security_firm_project.Services;
using System.Collections.Generic;

namespace Security_firm_project.Pages
{
    [Authorize]
    public class IndexModel : PageModel
    {
        private readonly Security_firm_projectContext _context;

        public IndexModel(Security_firm_projectContext context)
        {
            _context = context;
        }

        public int TotalProperties { get; set; }
        public int TodayCheckIns { get; set; }
        public int HighPriorityIncidents { get; set; }
        public int TotalVisitsThisMonth { get; set; }

        // Fix CS0305: Explicit generic type System.Collections.Generic.List
        public System.Collections.Generic.List<DigitalOB> RecentIncidents { get; set; } = new System.Collections.Generic.List<DigitalOB>();

        public async Task<Microsoft.AspNetCore.Mvc.IActionResult> OnGetAsync()
        {
            // Guard-only users have their own summary at /Guard/Dashboard (keeps the check-in-first rule); admins/supervisors unchanged.
            if (User.IsInRole("Guard") && !User.IsInRole("Admin") && !User.IsInRole("Supervisor") && !User.IsInRole("SuperAdmin"))
            {
                return Redirect(GuardUrls.Dashboard(User));
            }

            TotalProperties = await _context.Properties.CountAsync();

            // Fix CS1061: Matches Attendance model property (Timestamp)
            var todayStartUtc = Security_firm_project.Services.KenyaTime.TodayStartUtc(); // today in Kenya (EAT), as UTC
            TodayCheckIns = await _context.Attendance
                .Where(a => a.Timestamp >= todayStartUtc && a.Timestamp < todayStartUtc.AddDays(1))
                .CountAsync();

            var obScope = await GuardIncidentScope.ApplyAsync(_context, User, _context.DigitalOB);
            HighPriorityIncidents = await obScope
                .Where(o => o.Priority == "High" || o.Priority == "Critical")
                .CountAsync();

            // Use the actual DbSet property name (Supervisorvisits) or use _context.Set<SupervisorVisit>()
            TotalVisitsThisMonth = await _context.Supervisorvisits
                .Where(v => v.VisitTime.Month == Security_firm_project.Services.KenyaTime.Today().Month && v.VisitTime.Year == Security_firm_project.Services.KenyaTime.Today().Year)
                .CountAsync();

            RecentIncidents = await obScope
                .Include(d => d.Property)
                .OrderByDescending(d => d.Timestamp)
                .Take(5)
                .ToListAsync();

            return Page();
        }
    }
}