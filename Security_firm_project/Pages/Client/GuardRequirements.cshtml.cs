using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;
using Security_firm_project.Data;
using Security_firm_project.Models;
using Security_firm_project.Services;

namespace Security_firm_project.Pages.Client
{
    /// <summary>
    /// Client view of guards required on site (day / night) with live coverage counts, and requests to change them.
    /// Changes need admin approval (Admin/GuardRequirementRequests); they are applied to the property when approved.
    /// </summary>
    [Authorize(Roles = "Client")]
    public class GuardRequirementsModel : PageModel
    {
        private readonly Security_firm_projectContext _db;
        public GuardRequirementsModel(Security_firm_projectContext db) { _db = db; }

        public List<Property> Properties { get; set; } = new();
        public List<GuardRequirementRequest> MyRequests { get; set; } = new();

        [BindProperty] public int PropertyId { get; set; }
        [BindProperty] public int DayGuards { get; set; } = 1;
        [BindProperty] public int NightGuards { get; set; } = 1;
        [BindProperty] public string? Reason { get; set; }
        [BindProperty(SupportsGet = true, Name = "property")] public int? SelectedPropertyId { get; set; }
        [TempData] public string StatusMessage { get; set; } = string.Empty;
        [TempData] public bool IsSuccess { get; set; }

        private string Me => User.FindFirstValue(ClaimTypes.Name) ?? User.Identity?.Name ?? "Unknown";
        private IActionResult Done(bool ok, string m) { IsSuccess = ok; StatusMessage = m; return RedirectToPage(); }

        public async Task OnGetAsync()
        {
            await PortalShell.ApplyAsync(_db, User, ViewData, "guards");
            var scope = await ClientScope.ResolveAsync(_db, Me);
            Properties = scope.Properties;
            if (scope.Client != null)
                MyRequests = await _db.GuardRequirementRequests.Include(r => r.Property)
                    .Where(r => r.ClientUserPk == scope.Client.Id).OrderByDescending(r => r.CreatedAt).Take(30).ToListAsync();
            // NAN-27: only requests for the properties in view (all own properties, or the one chosen in the switcher).
            var inView = Properties.Select(p => p.Id).ToHashSet();
            MyRequests = MyRequests.Where(r => r.PropertyId == null || inView.Contains(r.PropertyId.Value)).ToList();
            var first = Properties.FirstOrDefault(s => s.Id == SelectedPropertyId) ?? Properties.FirstOrDefault();
            if (first != null) { PropertyId = first.Id; DayGuards = first.DayGuardsRequired; NightGuards = first.NightGuardsRequired; }
        }

        public async Task<IActionResult> OnPostAsync()
        {
            var scope = await ClientScope.ResolveAsync(_db, Me);
            if (scope.Client == null) return Done(false, "Your client account was not found.");
            var property = scope.Properties.FirstOrDefault(s => s.Id == PropertyId);
            if (property == null) return Done(false, "Select one of your properties.");
            // NAN-43: a request must ask for at least one guard on each shift (0 would leave the site unguarded).
            const int MinRequested = 1;
            if (DayGuards < MinRequested || DayGuards > GuardCoverage.MaxGuards || NightGuards < MinRequested || NightGuards > GuardCoverage.MaxGuards)
                return Done(false, $"Guards must be between {MinRequested} and {GuardCoverage.MaxGuards} for each shift. To stop a shift's guarding, please call your security company.");
            if (DayGuards == property.DayGuardsRequired && NightGuards == property.NightGuardsRequired)
                return Done(false, "These are already your current numbers.");
            var reason = (Reason ?? "").Trim();
            if (reason.Length > 1000) return Done(false, "Reason must be at most 1000 characters.");
            if (await _db.GuardRequirementRequests.AnyAsync(r => r.ClientUserPk == scope.Client.Id && r.Status == "Pending" && (r.PropertyId == property.Id || r.PropertyId == null)))
                return Done(false, "You already have a pending request for this property.");

            _db.GuardRequirementRequests.Add(new GuardRequirementRequest
            {
                ClientUserId = Me, ClientUserPk = scope.Client.Id,
                OrganizationId = property.OrganizationId,
                PropertyId = property.Id, PreviousDayGuards = property.DayGuardsRequired, PreviousNightGuards = property.NightGuardsRequired,
                DayGuards = DayGuards, NightGuards = NightGuards, Reason = reason.Length == 0 ? null : reason,
                Source = "Change", Status = "Pending", CreatedAt = DateTime.UtcNow
            });
            _db.AuditLogs.Add(new AuditLog { Actor = Me, Category = "Client", Action = "Guard Requirements Requested",
                Detail = $"{property.Name}: day {property.DayGuardsRequired} -> {DayGuards}, night {property.NightGuardsRequired} -> {NightGuards} (pending admin approval)" + (reason.Length > 0 ? $": {reason}" : ""),
                Status = "Success", Timestamp = DateTime.UtcNow });
            await _db.SaveChangesAsync();
            return Done(true, "Request sent. Your security company will review it; the new numbers apply once approved.");
        }
    }
}
