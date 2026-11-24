using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Security_firm_project.Data;
using Security_firm_project.Models;
using Security_firm_project.Services;
using System.Security.Claims;

namespace Security_firm_project.Pages.Guard
{
    [Authorize(Roles = "Guard")]
    public class ScheduleModel : PageModel
    {
        private readonly Security_firm_projectContext _db;
        public ScheduleModel(Security_firm_projectContext db) => _db = db;

        public List<ShiftAssignment> Rows { get; set; } = new();

        public async Task OnGetAsync()
        {
            if (!int.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var id)) return;
            Rows = await ShiftRoster.UpcomingForGuardAsync(_db, id, 60);
        }
    }
}
