using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;
using Security_firm_project.Data;
using Security_firm_project.Models;
using Security_firm_project.Services;

namespace Security_firm_project.Pages.Handovers
{
    /// <summary>
    /// Shift handovers list for the company admin, supervisors (their scoped properties, with sign-off) and clients (their properties, read-only).
    /// Operations Admin uses /Ops/Handovers. Date filter = shift date (EAT), defaults to today.
    /// </summary>
    [Authorize(Roles = "Admin,SuperAdmin,Supervisor,Client,OpsAdmin")]
    public class IndexModel : PageModel
    {
        private readonly Security_firm_projectContext _db;
        private readonly IConfiguration _config;
        public IndexModel(Security_firm_projectContext db, IConfiguration config) { _db = db; _config = config; }

        [BindProperty(SupportsGet = true)] public DateTime? From { get; set; }
        [BindProperty(SupportsGet = true)] public DateTime? To { get; set; }
        [BindProperty(SupportsGet = true)] public string? Status { get; set; }
        [BindProperty(SupportsGet = true)] public int? PropertyId { get; set; }
        /// <summary>NAN-21: GuardToGuard / ViaSupervisor (empty = all).</summary>
        [BindProperty(SupportsGet = true)] public string? Type { get; set; }
        public List<ShiftHandover> Rows { get; set; } = new();
        public List<Property> Properties { get; set; } = new();
        public ShiftHandoverService.Stats Stats { get; set; } = new();
        public bool CanSignOff => ShiftHandoverService.CanSignOff(User) && !User.IsInRole("Client");
        [TempData] public string? StatusMessage { get; set; }

        public async Task<IActionResult> OnGetAsync()
        {
            if (OpsAccess.IsOpsAdmin(User) && !User.IsInRole("Admin")) return Redirect("/Ops/Handovers");
            var today = KenyaTime.Today();
            From ??= Status == "review" ? today.AddDays(-7) : today;
            To ??= today;
            if (To < From) To = From;
            var q = await ShiftHandoverService.VisibleAsync(_db, User);
            var propertyIds = await q.Select(h => h.PropertyId).Distinct().ToListAsync();
            Properties = await _db.Properties.Where(s => propertyIds.Contains(s.Id)).OrderBy(s => s.Name).ToListAsync();
            q = q.Where(h => h.ShiftDate >= From.Value.Date && h.ShiftDate <= To.Value.Date);
            if (PropertyId is int sid) q = q.Where(h => h.PropertyId == sid);
            if (Type == ShiftHandoverService.TypeViaSupervisor) q = q.Where(h => h.HandoverType == ShiftHandoverService.TypeViaSupervisor);
            else if (Type == ShiftHandoverService.TypeGuardToGuard) q = q.Where(h => h.HandoverType != ShiftHandoverService.TypeViaSupervisor);
            q = Status switch
            {
                "review" => q.Where(h => h.ReviewedAt == null && h.Status != ShiftHandoverService.Submitted
                    && h.Status != ShiftHandoverService.AwaitingSupervisor && h.Status != ShiftHandoverService.HeldBySupervisor),
                "issues" => q.Where(h => h.Status == ShiftHandoverService.AcceptedWithIssues || h.PropertyStatus == "Issues"),
                "norelief" => q.Where(h => h.NoReliefAt != null),
                "waiting" => q.Where(h => h.Status == ShiftHandoverService.Submitted || h.Status == ShiftHandoverService.AwaitingSupervisor || h.Status == ShiftHandoverService.HeldBySupervisor),
                _ => q
            };
            Rows = await q.OrderByDescending(h => h.ShiftEndUtc).Take(300).ToListAsync();
            Stats = ShiftHandoverService.StatsOf(Rows, ShiftHandoverService.Load(_config));
            return Page();
        }
    }
}
