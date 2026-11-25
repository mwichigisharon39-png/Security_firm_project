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
    /// Client property change: 1) send a reason (Pending); 2) admin approves/rejects;
    /// 3) once Approved the client picks the new property here, which applies the change (Completed).
    /// </summary>
    [Authorize(Roles = "Client")]
    public class PropertyChangeModel : PageModel
    {
        private readonly Security_firm_projectContext _db;
        public PropertyChangeModel(Security_firm_projectContext db) { _db = db; }

        public string? CurrentPropertyName { get; set; }
        public SelectList TargetProperties { get; set; } = default!;
        public List<PropertyChangeRequest> MyRequests { get; set; } = new();
        public PropertyChangeRequest? Open { get; set; } // Pending or Approved

        [BindProperty] public string? Reason { get; set; }
        [BindProperty] public int ToPropertyId { get; set; }
        [TempData] public string StatusMessage { get; set; } = string.Empty;
        [TempData] public bool IsSuccess { get; set; }

        private string Me => User.FindFirstValue(ClaimTypes.Name) ?? User.Identity?.Name ?? "Unknown";
        private IActionResult Done(bool ok, string m) { IsSuccess = ok; StatusMessage = m; return RedirectToPage(); }

        public async Task OnGetAsync()
        {
            var scope = await ClientScope.ResolveAsync(_db, Me);
            CurrentPropertyName = scope.Assigned?.Name;
            TargetProperties = new SelectList(scope.OrgProperties.Where(s => scope.Assigned == null || s.Id != scope.Assigned.Id), "Id", "Name");
            MyRequests = await _db.PropertyChangeRequests.Include(r => r.FromProperty).Include(r => r.ToProperty)
                .Where(r => r.ClientUserId == Me).OrderByDescending(r => r.CreatedAt).ToListAsync();
            // NAN-27: only requests from the properties in view (all own properties, or the one chosen in the switcher).
            var inView = scope.Properties.Select(p => p.Id).ToHashSet();
            MyRequests = MyRequests.Where(r => r.FromPropertyId == null || inView.Contains(r.FromPropertyId.Value)).ToList();
            Open = MyRequests.FirstOrDefault(r => r.Status == "Pending" || r.Status == "Approved");
        }

        // Step 1: reason only.
        public async Task<IActionResult> OnPostAsync()
        {
            var scope = await ClientScope.ResolveAsync(_db, Me);
            if (scope.Client == null) return Done(false, "Your client account was not found.");
            var reason = (Reason ?? "").Trim();
            if (reason.Length < 5 || reason.Length > 1000) return Done(false, "Please give a reason (5 to 1000 characters).");
            if (await _db.PropertyChangeRequests.AnyAsync(r => r.ClientUserPk == scope.Client.Id && (r.Status == "Pending" || r.Status == "Approved")))
                return Done(false, "You already have an open property change request.");

            _db.PropertyChangeRequests.Add(new PropertyChangeRequest
            {
                ClientUserId = Me,
                ClientUserPk = scope.Client.Id,
                OrganizationId = scope.Client.OrganizationId ?? scope.Assigned?.OrganizationId,
                FromPropertyId = scope.Assigned?.Id,
                Reason = reason,
                Status = "Pending",
                CreatedAt = DateTime.UtcNow
            });
            _db.AuditLogs.Add(new AuditLog { Actor = Me, Category = "Client", Action = "Request property change", Detail = $"From {scope.Assigned?.Name ?? "(none)"}: {reason}", Status = "Success", Timestamp = DateTime.UtcNow });
            await _db.SaveChangesAsync();
            return Done(true, "Request sent. An admin will review it; you'll be asked to pick the new property once it's approved.");
        }

        // Step 3: after approval, pick the property; applies the change.
        public async Task<IActionResult> OnPostSelectPropertyAsync()
        {
            var scope = await ClientScope.ResolveAsync(_db, Me);
            if (scope.Client == null) return Done(false, "Your client account was not found.");
            var r = await _db.PropertyChangeRequests.FirstOrDefaultAsync(x => x.ClientUserPk == scope.Client.Id && x.Status == "Approved");
            if (r == null) return Done(false, "You have no approved request waiting for a property.");
            var to = scope.OrgProperties.FirstOrDefault(s => s.Id == ToPropertyId);
            if (to == null) return Done(false, "Pick a property from your organization.");
            if (scope.Assigned != null && to.Id == scope.Assigned.Id) return Done(false, "That is already your property.");

            // Apply: assigned property moves to the new property; new property linked to the client; old property unlinked (if linked to this client).
            var fromId = scope.Assigned?.Id ?? r.FromPropertyId;
            if (fromId.HasValue)
            {
                var from = await _db.Properties.FirstOrDefaultAsync(s => s.Id == fromId.Value);
                if (from != null && from.ClientUserId == scope.Client.Id) from.ClientUserId = 0;
            }
            var toTracked = await _db.Properties.FirstAsync(s => s.Id == to.Id);
            toTracked.ClientUserId = scope.Client.Id;
            scope.Client.AssignedProperty = to.Name;
            scope.Client.AssignedPropertyId = to.Id;
            r.FromPropertyId = fromId; r.ToPropertyId = to.Id; r.Status = "Completed"; r.CompletedAt = DateTime.UtcNow;
            _db.AuditLogs.Add(new AuditLog { Actor = Me, Category = "Client", Action = "Complete property change", Detail = $"Property change request from {r.ClientUserId}: moved to {to.Name}", Status = "Success", Timestamp = DateTime.UtcNow });
            await _db.SaveChangesAsync();
            return Done(true, $"Done. Your property is now {to.Name}.");
        }
    }
}