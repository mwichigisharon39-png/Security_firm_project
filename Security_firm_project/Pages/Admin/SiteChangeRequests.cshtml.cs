using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;
using Security_firm_project.Data;
using Security_firm_project.Services;
using Security_firm_project.Models;

namespace Security_firm_project.Pages.Admin
{
    /// <summary>Admin review of client site change requests. Approve lets the client pick a new site; reject keeps the current site.</summary>
    [Authorize(Roles = "Admin,Office")]
[HasPermission(PermissionKeys.ClientsManage)]
    public class SiteChangeRequestsModel : PageModel
    {
        private readonly Security_firm_projectContext _db;
        public SiteChangeRequestsModel(Security_firm_projectContext db) { _db = db; }

        public List<SiteChangeRequest> Pending { get; set; } = new();
        public List<SiteChangeRequest> Recent { get; set; } = new();
        [TempData] public string StatusMessage { get; set; } = string.Empty;
        [TempData] public bool IsSuccess { get; set; }

        private string Me => User.FindFirstValue(ClaimTypes.Name) ?? User.Identity?.Name ?? "Unknown";

        private IQueryable<SiteChangeRequest> Scoped()
        {
            var org = _db.TenantOrganizationId;
            return _db.SiteChangeRequests.Include(r => r.FromSite).Include(r => r.ToSite)
                .Where(r => org == null || r.OrganizationId == org);
        }

        public async Task OnGetAsync()
        {
            Pending = await Scoped().Where(r => r.Status == "Pending").OrderBy(r => r.CreatedAt).ToListAsync();
            Recent = await Scoped().Where(r => r.Status != "Pending").OrderByDescending(r => r.ReviewedAt).Take(20).ToListAsync();
        }

        [BindProperty(SupportsGet = true)] public string? ReturnUrl { get; set; }

        /// <summary>Once a request is reviewed, its "requested a site change" notification is marked read (same as a manual mark-read).</summary>
        private void ClearNotification(SiteChangeRequest r)
        {
            var msg = $"Client {r.ClientUserId} requested a site change";
            foreach (var n in _db.AdminNotifications.Where(n => n.OrganizationId == r.OrganizationId && n.Type == "SiteChangeRequested" && n.ReadAt == null && n.Message == msg))
            { n.ReadAt = DateTime.UtcNow; n.ReadBy = Me; }
        }

        private IActionResult Done(bool ok, string msg)
        {
            IsSuccess = ok; StatusMessage = msg;
            if (!string.IsNullOrEmpty(ReturnUrl) && Url.IsLocalUrl(ReturnUrl))
            {
                TempData[ok ? "Success" : "Error"] = msg; // shown by the MVC Admin/Clients view
                return LocalRedirect(ReturnUrl);
            }
            return RedirectToPage();
        }

        public async Task<IActionResult> OnPostApproveAsync(int id, string? note)
        {
            var r = await Scoped().FirstOrDefaultAsync(x => x.Id == id);
            if (r == null || r.Status != "Pending") return Done(false, "Request not found or already reviewed.");
            note = (note ?? "").Trim();
            if (note.Length > 1000) return Done(false, "Note must be at most 1000 characters.");
            // Approval only unlocks site selection for the client; the change is applied when they pick the site.
            r.Status = "Approved"; r.ReviewedBy = Me; r.ReviewedAt = DateTime.UtcNow; r.ReviewNote = note.Length == 0 ? null : note;
            ClearNotification(r);
            _db.AuditLogs.Add(new AuditLog { Actor = Me, Category = "Client", Action = "Approve site change", Detail = $"Request #{r.Id} from {r.ClientUserId} approved; awaiting client site selection", Status = "Success", Timestamp = DateTime.UtcNow });
            await _db.SaveChangesAsync();
            return Done(true, $"Approved. {r.ClientUserId} will be asked to select a new site.");
        }

        public async Task<IActionResult> OnPostRejectAsync(int id, string? note)
        {
            var r = await Scoped().FirstOrDefaultAsync(x => x.Id == id);
            if (r == null || r.Status != "Pending") return Done(false, "Request not found or already reviewed.");
            note = (note ?? "").Trim();
            if (note.Length > 1000) return Done(false, "Note must be at most 1000 characters.");
            r.Status = "Rejected"; r.ReviewedBy = Me; r.ReviewedAt = DateTime.UtcNow; r.ReviewNote = note.Length == 0 ? null : note;
            ClearNotification(r);
            _db.AuditLogs.Add(new AuditLog { Actor = Me, Category = "Client", Action = "Reject site change", Detail = $"Request #{r.Id} from {r.ClientUserId}" + (note.Length > 0 ? $": {note}" : ""), Status = "Warning", Timestamp = DateTime.UtcNow });
            await _db.SaveChangesAsync();
            return Done(true, $"Request #{r.Id} rejected.");
        }
    }
}