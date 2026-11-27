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
    public class OccurrencesModel : PageModel
    {
        private readonly Security_firm_projectContext _db;
        public OccurrencesModel(Security_firm_projectContext db) => _db = db;

        public List<DigitalOB> Rows { get; set; } = new();
        public Property? Property { get; set; }
        [BindProperty] public string Description { get; set; } = "";
        [TempData] public string? StatusMessage { get; set; }
        [TempData] public bool IsSuccess { get; set; }

        public async Task OnGetAsync() => await LoadAsync();

        public async Task<IActionResult> OnPostAsync()
        {
            var me = await MeAsync();
            Property = me == null ? null : await PatrolService.GuardPropertyAsync(_db, me);
            Description = (Description ?? "").Trim();
            if (me == null || Property == null) { StatusMessage = "You need an assigned property before you can log an occurrence."; IsSuccess = false; return RedirectToPage(); }
            if (Description.Length < 5) { StatusMessage = "Write what happened in a few words."; IsSuccess = false; await LoadAsync(); return Page(); }
            // Shift kind from the org's configured shifts (open check-in, else the property's current shift), not a fixed 06-18 split.
            var shiftKind = await ShiftKind.ForGuardNowAsync(_db, me.OrganizationId ?? Property.OrganizationId, GuardIdentity.CanonicalId(me), Property.Id);
            _db.DigitalOB.Add(new DigitalOB
            {
                GuardId = GuardIdentity.CanonicalId(me),
                PropertyId = Property.Id,
                EntryType = "Occurrence",
                IncidentType = "Routine Log",
                Description = Description.Length > 1000 ? Description[..1000] : Description,
                Timestamp = DateTime.UtcNow,
                Priority = "Low",
                Shift = shiftKind,
                Status = "Open"
            });
            AuditTrail.Add(_db, "Occurrence", "Daily occurrence logged", GuardIdentity.CanonicalId(me),
                $"Property: {Property.Name}", "Success", me.OrganizationId, Property.Id);
            await _db.SaveChangesAsync();
            StatusMessage = "Daily occurrence recorded.";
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
                .Where(d => d.EntryType == "Occurrence" && d.GuardId == gid)
                .OrderByDescending(d => d.Timestamp).Take(40).ToListAsync();
        }

        private async Task<User?> MeAsync()
        {
            if (!int.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var id)) return null;
            return await _db.Users.AsNoTracking().FirstOrDefaultAsync(u => u.Id == id && u.Role == "Guard");
        }
    }
}
