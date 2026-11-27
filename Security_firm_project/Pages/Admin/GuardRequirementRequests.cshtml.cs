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
    /// <summary>Admin review of client guard-requirement requests (guards on site per day/night shift). Approve applies the numbers to the property.</summary>
    [Authorize(Roles = "Admin,Office")]
[HasPermission(PermissionKeys.ClientsManage)]
    public class GuardRequirementRequestsModel : PageModel
    {
        private readonly Security_firm_projectContext _db;
        public GuardRequirementRequestsModel(Security_firm_projectContext db) { _db = db; }

        public List<GuardRequirementRequest> Pending { get; set; } = new();
        public List<GuardRequirementRequest> Recent { get; set; } = new();
        /// <summary>Request id -> property the approval would apply to (null = client has no property yet).</summary>
        public Dictionary<int, Property?> Targets { get; set; } = new();
        /// <summary>Request id -> client display (username + email from Users via ClientUserPk).</summary>
        public Dictionary<int, string> ClientLabels { get; set; } = new();
        [TempData] public string StatusMessage { get; set; } = string.Empty;
        [TempData] public bool IsSuccess { get; set; }

        private string Me => User.FindFirstValue(ClaimTypes.Name) ?? User.Identity?.Name ?? "Unknown";

        private IQueryable<GuardRequirementRequest> Scoped()
        {
            var org = _db.TenantOrganizationId;
            return _db.GuardRequirementRequests.Include(r => r.Property).Where(r => org == null || r.OrganizationId == org);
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
            foreach (var r in Pending) Targets[r.Id] = await GuardRequirementReview.TargetPropertyAsync(_db, r);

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

        // NAN-43: approve / reject live in GuardRequirementReview so the Ops Requests tab does exactly the same.
        public async Task<IActionResult> OnPostApproveAsync(int id, string? note)
        {
            var (ok, msg) = await GuardRequirementReview.ApproveAsync(_db, _db.TenantOrganizationId, id, Me, note);
            return Done(ok, msg);
        }

        public async Task<IActionResult> OnPostRejectAsync(int id, string? note)
        {
            var (ok, msg) = await GuardRequirementReview.RejectAsync(_db, _db.TenantOrganizationId, id, Me, note);
            return Done(ok, msg);
        }

        private IActionResult Done(bool ok, string msg) { IsSuccess = ok; StatusMessage = msg; return RedirectToPage(); }
    }
}
