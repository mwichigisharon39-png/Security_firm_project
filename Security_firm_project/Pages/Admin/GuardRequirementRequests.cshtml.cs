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
    /// <summary>Admin review of client guard-requirement requests (guards on site per day/night shift). Approve applies the numbers to the site.</summary>
    [Authorize(Roles = "Admin,Office")]
[HasPermission(PermissionKeys.ClientsManage)]
    public class GuardRequirementRequestsModel : PageModel
    {
        private readonly Security_firm_projectContext _db;
        public GuardRequirementRequestsModel(Security_firm_projectContext db) { _db = db; }

        public List<GuardRequirementRequest> Pending { get; set; } = new();
        public List<GuardRequirementRequest> Recent { get; set; } = new();
        /// <summary>Request id -> site the approval would apply to (null = client has no site yet).</summary>
        public Dictionary<int, Site?> Targets { get; set; } = new();
        /// <summary>Request id -> client display (username + email from Users via ClientUserPk).</summary>
        public Dictionary<int, string> ClientLabels { get; set; } = new();
        [TempData] public string StatusMessage { get; set; } = string.Empty;
        [TempData] public bool IsSuccess { get; set; }

        private string Me => User.FindFirstValue(ClaimTypes.Name) ?? User.Identity?.Name ?? "Unknown";

        private IQueryable<GuardRequirementRequest> Scoped()
        {
            var org = _db.TenantOrganizationId;
            return _db.GuardRequirementRequests.Include(r => r.Site).Where(r => org == null || r.OrganizationId == org);
        }

        /// <summary>Site the request applies to: its own site, else the client's site (owned via ClientUserId or by assigned-site name).</summary>
        private async Task<Site?> TargetSiteAsync(GuardRequirementRequest r)
        {
            if (r.SiteId.HasValue) return await _db.Site.FirstOrDefaultAsync(s => s.Id == r.SiteId.Value);
            var client = await _db.Users.FirstOrDefaultAsync(u => u.Id == r.ClientUserPk);
            if (client == null) return null;
            var assigned = string.IsNullOrWhiteSpace(client.AssignedSite) ? null : client.AssignedSite.Trim().ToLower();
            return await _db.Site.Where(s => s.OrganizationId == r.OrganizationId && (s.ClientUserId == client.Id || (assigned != null && s.Name.ToLower() == assigned)))
                .OrderBy(s => s.Name).FirstOrDefaultAsync();
        }

        private static string FormatClient(User? u, string fallback)
        {
            if (u == null) return string.IsNullOrWhiteSpace(fallback) ? "Unknown client" : fallback;
            var name = (u.Username ?? "").Trim();
            var email = (u.Email ?? "").Trim();
            if (name.Length > 0 && email.Length > 0 && !name.Equals(email, StringComparison.OrdinalIgnoreCase))
                return $"{name} · {email}";
            if (email.Length > 0) return email;
            if (name.Length > 0) return name;
            return string.IsNullOrWhiteSpace(fallback) ? "Unknown client" : fallback;
        }

        public async Task OnGetAsync()
        {
            Pending = await Scoped().Where(r => r.Status == "Pending").OrderBy(r => r.CreatedAt).ToListAsync();
            Recent = await Scoped().Where(r => r.Status != "Pending").OrderByDescending(r => r.ReviewedAt).Take(20).ToListAsync();
            foreach (var r in Pending) Targets[r.Id] = await TargetSiteAsync(r);

            var pks = Pending.Concat(Recent).Select(r => r.ClientUserPk).Where(id => id > 0).Distinct().ToList();
            var users = pks.Count == 0
                ? new Dictionary<int, User>()
                : await _db.Users.AsNoTracking().Where(u => pks.Contains(u.Id)).ToDictionaryAsync(u => u.Id);
            foreach (var r in Pending.Concat(Recent))
            {
                users.TryGetValue(r.ClientUserPk, out var u);
                ClientLabels[r.Id] = FormatClient(u, r.ClientUserId);
            }
        }

        private void ClearNotification(GuardRequirementRequest r)
        {
            var msg = Security_firm_projectContext.GuardRequirementNotice(r);
            foreach (var n in _db.AdminNotifications.Where(n => n.OrganizationId == r.OrganizationId && n.Type == "GuardRequirementRequested" && n.ReadAt == null && n.Message == msg))
            { n.ReadAt = DateTime.UtcNow; n.ReadBy = Me; }
        }

        public async Task<IActionResult> OnPostApproveAsync(int id, string? note)
        {
            var r = await Scoped().FirstOrDefaultAsync(x => x.Id == id);
            if (r == null || r.Status != "Pending") return Done(false, "Request not found or already reviewed.");
            note = (note ?? "").Trim();
            if (note.Length > 1000) return Done(false, "Note must be at most 1000 characters.");
            var site = await TargetSiteAsync(r);
            if (site == null) return Done(false, $"{r.ClientUserId} has no site yet. Assign the client a site first, then approve.");

            var od = site.DayGuardsRequired; var on = site.NightGuardsRequired;
            site.DayGuardsRequired = Services.GuardCoverage.Clamp(r.DayGuards);
            site.NightGuardsRequired = Services.GuardCoverage.Clamp(r.NightGuards);
            r.SiteId = site.Id; r.PreviousDayGuards ??= od; r.PreviousNightGuards ??= on;
            r.Status = "Approved"; r.ReviewedBy = Me; r.ReviewedAt = DateTime.UtcNow; r.ReviewNote = note.Length == 0 ? null : note;
            ClearNotification(r);
            _db.AuditLogs.Add(new AuditLog { Actor = Me, Category = "Site", Action = "Guard Requirements Updated",
                Detail = $"Request #{r.Id} from {r.ClientUserId} approved: {site.Name} day {od} -> {site.DayGuardsRequired}, night {on} -> {site.NightGuardsRequired}", Status = "Success", Timestamp = DateTime.UtcNow });
            await _db.SaveChangesAsync();
            return Done(true, $"Approved. {site.Name} now requires {site.DayGuardsRequired} day / {site.NightGuardsRequired} night guard(s).");
        }

        public async Task<IActionResult> OnPostRejectAsync(int id, string? note)
        {
            var r = await Scoped().FirstOrDefaultAsync(x => x.Id == id);
            if (r == null || r.Status != "Pending") return Done(false, "Request not found or already reviewed.");
            note = (note ?? "").Trim();
            if (note.Length > 1000) return Done(false, "Note must be at most 1000 characters.");
            r.Status = "Rejected"; r.ReviewedBy = Me; r.ReviewedAt = DateTime.UtcNow; r.ReviewNote = note.Length == 0 ? null : note;
            ClearNotification(r);
            _db.AuditLogs.Add(new AuditLog { Actor = Me, Category = "Client", Action = "Reject guard requirements",
                Detail = $"Request #{r.Id} from {r.ClientUserId} ({r.DayGuards} day / {r.NightGuards} night)" + (note.Length > 0 ? $": {note}" : ""), Status = "Warning", Timestamp = DateTime.UtcNow });
            await _db.SaveChangesAsync();
            return Done(true, $"Request #{r.Id} rejected.");
        }

        private IActionResult Done(bool ok, string msg) { IsSuccess = ok; StatusMessage = msg; return RedirectToPage(); }
    }
}
