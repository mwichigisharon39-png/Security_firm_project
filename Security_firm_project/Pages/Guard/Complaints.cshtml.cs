using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;
using Security_firm_project.Data;
using Security_firm_project.Models;
using Security_firm_project.Services;
using System.Security.Claims;

namespace Security_firm_project.Pages.Guard
{
    [Authorize(Roles = "Guard")]
    public class ComplaintsModel : PageModel
    {
        private readonly Security_firm_projectContext _db;
        public ComplaintsModel(Security_firm_projectContext db) => _db = db;

        public List<DigitalOB> Rows { get; set; } = new();
        public Property? Property { get; set; }
        [BindProperty] public string Description { get; set; } = "";
        [BindProperty] public string Priority { get; set; } = "Medium";
        [TempData] public string? StatusMessage { get; set; }
        [TempData] public bool IsSuccess { get; set; }

        public async Task OnGetAsync() => await LoadAsync();

        public async Task<IActionResult> OnPostAsync()
        {
            var me = await MeAsync();
            Property = me == null ? null : await PatrolService.GuardPropertyAsync(_db, me);
            Description = (Description ?? "").Trim();
            if (me == null || Property == null) { StatusMessage = "You need an assigned property before you can log a complaint."; IsSuccess = false; return RedirectToPage(); }
            if (Description.Length < 5) { StatusMessage = "Write the complaint in a few words."; IsSuccess = false; await LoadAsync(); return Page(); }
            var pri = Priority is "Low" or "Medium" or "High" or "Critical" ? Priority : "Medium";
            _db.DigitalOB.Add(new DigitalOB
            {
                GuardId = GuardIdentity.CanonicalId(me),
                PropertyId = Property.Id,
                EntryType = "Complaint",
                IncidentType = "Complaint",
                Description = Description.Length > 1000 ? Description[..1000] : Description,
                Timestamp = DateTime.UtcNow,
                Priority = pri,
                Shift = ShiftNow(),
                Status = "Open"
            });
            AuditTrail.Add(_db, "Complaint", "Complaint logged", GuardIdentity.CanonicalId(me),
                $"Property: {Property.Name}", "Success", me.OrganizationId, Property.Id);
            await _db.SaveChangesAsync();
            StatusMessage = "Complaint recorded in the occurrence book.";
            IsSuccess = true;
            return RedirectToPage();
        }

        private async Task LoadAsync()
        {
            var me = await MeAsync();
            if (me == null) return;
            Property = await PatrolService.GuardPropertyAsync(_db, me);
            var gid = GuardIdentity.CanonicalId(me);
            Rows = await _db.DigitalOB.AsNoTracking().Include(d => d.Property)
                .Where(d => d.EntryType == "Complaint" && d.GuardId == gid)
                .OrderByDescending(d => d.Timestamp).Take(40).ToListAsync();
        }

        private async Task<User?> MeAsync()
        {
            if (!int.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var id)) return null;
            return await _db.Users.AsNoTracking().FirstOrDefaultAsync(u => u.Id == id && u.Role == "Guard");
        }

        private static string ShiftNow()
        {
            var h = PatrolService.ToEat(DateTime.UtcNow).Hour;
            return h >= 6 && h < 18 ? "Day" : "Night";
        }
    }
}
