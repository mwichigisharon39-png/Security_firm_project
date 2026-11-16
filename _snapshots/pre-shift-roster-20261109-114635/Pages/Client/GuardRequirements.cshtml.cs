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
    /// Changes need admin approval (Admin/GuardRequirementRequests); they are applied to the site when approved.
    /// </summary>
    [Authorize(Roles = "Client")]
    public class GuardRequirementsModel : PageModel
    {
        private readonly Security_firm_projectContext _db;
        public GuardRequirementsModel(Security_firm_projectContext db) { _db = db; }

        public List<Site> Sites { get; set; } = new();
        public List<GuardRequirementRequest> MyRequests { get; set; } = new();

        [BindProperty] public int SiteId { get; set; }
        [BindProperty] public int DayGuards { get; set; } = 1;
        [BindProperty] public int NightGuards { get; set; } = 1;
        [BindProperty] public string? Reason { get; set; }
        [BindProperty(SupportsGet = true, Name = "site")] public int? SelectedSiteId { get; set; }
        [TempData] public string StatusMessage { get; set; } = string.Empty;
        [TempData] public bool IsSuccess { get; set; }

        private string Me => User.FindFirstValue(ClaimTypes.Name) ?? User.Identity?.Name ?? "Unknown";
        private IActionResult Done(bool ok, string m) { IsSuccess = ok; StatusMessage = m; return RedirectToPage(); }

        public async Task OnGetAsync()
        {
            var scope = await ClientScope.ResolveAsync(_db, Me);
            Sites = scope.Sites;
            if (scope.Client != null)
                MyRequests = await _db.GuardRequirementRequests.Include(r => r.Site)
                    .Where(r => r.ClientUserPk == scope.Client.Id).OrderByDescending(r => r.CreatedAt).Take(30).ToListAsync();
            var first = Sites.FirstOrDefault(s => s.Id == SelectedSiteId) ?? Sites.FirstOrDefault();
            if (first != null) { SiteId = first.Id; DayGuards = first.DayGuardsRequired; NightGuards = first.NightGuardsRequired; }
        }

        public async Task<IActionResult> OnPostAsync()
        {
            var scope = await ClientScope.ResolveAsync(_db, Me);
            if (scope.Client == null) return Done(false, "Your client account was not found.");
            var site = scope.Sites.FirstOrDefault(s => s.Id == SiteId);
            if (site == null) return Done(false, "Select one of your sites.");
            if (DayGuards < GuardCoverage.MinGuards || DayGuards > GuardCoverage.MaxGuards || NightGuards < GuardCoverage.MinGuards || NightGuards > GuardCoverage.MaxGuards)
                return Done(false, $"Guards must be between {GuardCoverage.MinGuards} and {GuardCoverage.MaxGuards} for each shift.");
            if (DayGuards == site.DayGuardsRequired && NightGuards == site.NightGuardsRequired)
                return Done(false, "These are already your current numbers.");
            var reason = (Reason ?? "").Trim();
            if (reason.Length > 1000) return Done(false, "Reason must be at most 1000 characters.");
            if (await _db.GuardRequirementRequests.AnyAsync(r => r.ClientUserPk == scope.Client.Id && r.Status == "Pending" && (r.SiteId == site.Id || r.SiteId == null)))
                return Done(false, "You already have a pending request for this site.");

            _db.GuardRequirementRequests.Add(new GuardRequirementRequest
            {
                ClientUserId = Me, ClientUserPk = scope.Client.Id,
                OrganizationId = site.OrganizationId ?? scope.Client.OrganizationId,
                SiteId = site.Id, PreviousDayGuards = site.DayGuardsRequired, PreviousNightGuards = site.NightGuardsRequired,
                DayGuards = DayGuards, NightGuards = NightGuards, Reason = reason.Length == 0 ? null : reason,
                Source = "Change", Status = "Pending", CreatedAt = DateTime.UtcNow
            });
            _db.AuditLogs.Add(new AuditLog { Actor = Me, Category = "Client", Action = "Guard Requirements Requested",
                Detail = $"{site.Name}: day {site.DayGuardsRequired} -> {DayGuards}, night {site.NightGuardsRequired} -> {NightGuards} (pending admin approval)" + (reason.Length > 0 ? $": {reason}" : ""),
                Status = "Success", Timestamp = DateTime.UtcNow });
            await _db.SaveChangesAsync();
            return Done(true, "Request sent. Your security company will review it; the new numbers apply once approved.");
        }
    }
}
