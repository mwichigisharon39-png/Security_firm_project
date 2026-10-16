using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.AspNetCore.Mvc.Rendering;
using Microsoft.EntityFrameworkCore;
using Security_firm_project.Data;
using Security_firm_project.Models;
using Security_firm_project.Services;

namespace Security_firm_project.Pages.Client
{
    /// <summary>
    /// Client site change: 1) send a reason (Pending); 2) admin approves/rejects;
    /// 3) once Approved the client picks the new site here, which applies the change (Completed).
    /// </summary>
    [Authorize(Roles = "Client")]
    public class SiteChangeModel : PageModel
    {
        private readonly Security_firm_projectContext _db;
        public SiteChangeModel(Security_firm_projectContext db) { _db = db; }

        public string? CurrentSiteName { get; set; }
        public SelectList TargetSites { get; set; } = default!;
        public List<SiteChangeRequest> MyRequests { get; set; } = new();
        public SiteChangeRequest? Open { get; set; } // Pending or Approved

        [BindProperty] public string? Reason { get; set; }
        [BindProperty] public int ToSiteId { get; set; }
        [TempData] public string StatusMessage { get; set; } = string.Empty;
        [TempData] public bool IsSuccess { get; set; }

        private string Me => User.FindFirstValue(ClaimTypes.Name) ?? User.Identity?.Name ?? "Unknown";
        private IActionResult Done(bool ok, string m) { IsSuccess = ok; StatusMessage = m; return RedirectToPage(); }

        public async Task OnGetAsync()
        {
            var scope = await ClientScope.ResolveAsync(_db, Me);
            CurrentSiteName = scope.Assigned?.Name;
            TargetSites = new SelectList(scope.OrgSites.Where(s => scope.Assigned == null || s.Id != scope.Assigned.Id), "Id", "Name");
            MyRequests = await _db.SiteChangeRequests.Include(r => r.FromSite).Include(r => r.ToSite)
                .Where(r => r.ClientUserId == Me).OrderByDescending(r => r.CreatedAt).ToListAsync();
            Open = MyRequests.FirstOrDefault(r => r.Status == "Pending" || r.Status == "Approved");
        }

        // Step 1: reason only.
        public async Task<IActionResult> OnPostAsync()
        {
            var scope = await ClientScope.ResolveAsync(_db, Me);
            if (scope.Client == null) return Done(false, "Your client account was not found.");
            var reason = (Reason ?? "").Trim();
            if (reason.Length < 5 || reason.Length > 1000) return Done(false, "Please give a reason (5 to 1000 characters).");
            if (await _db.SiteChangeRequests.AnyAsync(r => r.ClientUserPk == scope.Client.Id && (r.Status == "Pending" || r.Status == "Approved")))
                return Done(false, "You already have an open site change request.");

            _db.SiteChangeRequests.Add(new SiteChangeRequest
            {
                ClientUserId = Me,
                ClientUserPk = scope.Client.Id,
                OrganizationId = scope.Client.OrganizationId ?? scope.Assigned?.OrganizationId,
                FromSiteId = scope.Assigned?.Id,
                Reason = reason,
                Status = "Pending",
                CreatedAt = DateTime.UtcNow
            });
            _db.AuditLogs.Add(new AuditLog { Actor = Me, Category = "Client", Action = "Request site change", Detail = $"From {scope.Assigned?.Name ?? "(none)"}: {reason}", Status = "Success", Timestamp = DateTime.UtcNow });
            await _db.SaveChangesAsync();
            return Done(true, "Request sent. An admin will review it; you'll be asked to pick the new site once it's approved.");
        }

        // Step 3: after approval, pick the site; applies the change.
        public async Task<IActionResult> OnPostSelectSiteAsync()
        {
            var scope = await ClientScope.ResolveAsync(_db, Me);
            if (scope.Client == null) return Done(false, "Your client account was not found.");
            var r = await _db.SiteChangeRequests.FirstOrDefaultAsync(x => x.ClientUserPk == scope.Client.Id && x.Status == "Approved");
            if (r == null) return Done(false, "You have no approved request waiting for a site.");
            var to = scope.OrgSites.FirstOrDefault(s => s.Id == ToSiteId);
            if (to == null) return Done(false, "Pick a site from your organization.");
            if (scope.Assigned != null && to.Id == scope.Assigned.Id) return Done(false, "That is already your site.");

            // Apply: assigned site moves to the new site; new site linked to the client; old site unlinked (if linked to this client).
            var fromId = scope.Assigned?.Id ?? r.FromSiteId;
            if (fromId.HasValue)
            {
                var from = await _db.Site.FirstOrDefaultAsync(s => s.Id == fromId.Value);
                if (from != null && from.ClientUserId == scope.Client.Id) from.ClientUserId = 0;
            }
            var toTracked = await _db.Site.FirstAsync(s => s.Id == to.Id);
            toTracked.ClientUserId = scope.Client.Id;
            scope.Client.AssignedSite = to.Name;
            r.FromSiteId = fromId; r.ToSiteId = to.Id; r.Status = "Completed"; r.CompletedAt = DateTime.UtcNow;
            _db.AuditLogs.Add(new AuditLog { Actor = Me, Category = "Client", Action = "Complete site change", Detail = $"Request #{r.Id}: moved to {to.Name}", Status = "Success", Timestamp = DateTime.UtcNow });
            await _db.SaveChangesAsync();
            return Done(true, $"Done. Your site is now {to.Name}.");
        }
    }
}