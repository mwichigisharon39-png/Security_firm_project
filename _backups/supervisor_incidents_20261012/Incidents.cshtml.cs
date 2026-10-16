using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;
using Security_firm_project.Data;
using Security_firm_project.Models;
using Security_firm_project.Services;

namespace Security_firm_project.Pages.Supervisor
{
    /// <summary>Supervisor: assign simple incidents at their site(s) to one guard of that site; escalate others to admin.</summary>
    [Authorize(Roles = "Supervisor")]
    public class IncidentsModel : PageModel
    {
        private readonly Security_firm_projectContext _db;
        public IncidentsModel(Security_firm_projectContext db) { _db = db; }

        public List<DigitalOB> Entries { get; set; } = new();
        public Dictionary<int, List<IncidentAssignment.GuardOption>> GuardsBySite { get; set; } = new();
        public List<Site> MySites { get; set; } = new();
        [BindProperty(SupportsGet = true)] public string? Show { get; set; } // open (default) | all

        [TempData] public string StatusMessage { get; set; } = string.Empty;
        [TempData] public bool IsSuccess { get; set; }

        private string Me => User.FindFirstValue(ClaimTypes.Name) ?? User.Identity?.Name ?? "Unknown";

        public async Task OnGetAsync()
        {
            var (_, sites) = await IncidentAssignment.SupervisorScopeAsync(_db, Me);
            MySites = sites;
            var ids = sites.Select(s => s.Id).ToList();
            var q = _db.DigitalOB.Include(o => o.Site).Where(o => ids.Contains(o.SiteId));
            if (Show != "all") q = q.Where(o => o.Status != "Resolved");
            Entries = await q.OrderByDescending(o => o.Timestamp).Take(200).ToListAsync();
            foreach (var s in sites) GuardsBySite[s.Id] = await IncidentAssignment.EligibleGuardsAsync(_db, s);
        }

        private async Task<(DigitalOB? Entry, string? Error)> LoadOwnedAsync(int id)
        {
            var (_, sites) = await IncidentAssignment.SupervisorScopeAsync(_db, Me);
            var ids = sites.Select(s => s.Id).ToList();
            var e = await _db.DigitalOB.Include(o => o.Site).FirstOrDefaultAsync(o => o.Id == id && ids.Contains(o.SiteId));
            return e == null ? (null, "Incident not found at your site(s).") : (e, null);
        }

        private IActionResult Done(bool ok, string msg) { IsSuccess = ok; StatusMessage = msg; return RedirectToPage(new { Show }); }

        public async Task<IActionResult> OnPostAssignAsync(int id, string? guardId)
        {
            var (e, err) = await LoadOwnedAsync(id);
            if (e == null) { IncidentAssignment.Audit(_db, Me, "Assign incident to guard", $"Denied: OB #{id} not in supervisor scope", "Failed"); await _db.SaveChangesAsync(); return Done(false, err!); }
            if (!IncidentAssignment.IsAssignable(e))
                return Done(false, e.Status == "Resolved" ? "This incident is already resolved." : $"OB #{e.Id} is {e.Priority} priority or escalated, so it stays with the admin and can't be assigned to a guard.");
            if (string.IsNullOrWhiteSpace(guardId)) return Done(false, "Select a guard.");

            var eligible = await IncidentAssignment.EligibleGuardsAsync(_db, e.Site!);
            var g = eligible.FirstOrDefault(x => string.Equals(x.GuardId, guardId.Trim(), StringComparison.OrdinalIgnoreCase));
            if (g == null)
            {
                IncidentAssignment.Audit(_db, Me, "Assign incident to guard", $"Denied: '{guardId}' is not a guard of {e.Site!.Name} (OB #{e.Id})", "Failed");
                await _db.SaveChangesAsync();
                return Done(false, $"That guard is not assigned to {e.Site!.Name}.");
            }
            if (string.Equals(e.AssignedGuardId, g.GuardId, StringComparison.OrdinalIgnoreCase) && e.GuardStatus != "Resolved")
                return Done(false, $"OB #{e.Id} is already assigned to {g.GuardId}.");

            var previous = e.AssignedGuardId;
            e.AssignedGuardId = g.GuardId;
            e.GuardStatus = "Assigned";
            e.GuardAssignedBy = Me;
            e.GuardAssignedAt = DateTime.UtcNow;
            e.GuardResolutionNote = null;
            e.GuardResolvedAt = null;
            e.Status = "Assigned";
            if (string.IsNullOrEmpty(e.AssignedSupervisor)) e.AssignedSupervisor = Me;
            var action = previous == null ? "Assign incident to guard" : "Reassign incident to guard";
            IncidentAssignment.Audit(_db, Me, action, previous == null
                ? $"OB #{e.Id} ({e.Priority}, {e.Site!.Name}) assigned to {g.GuardId}"
                : $"OB #{e.Id} ({e.Priority}, {e.Site!.Name}) reassigned from {previous} to {g.GuardId}");
            await _db.SaveChangesAsync();
            return Done(true, previous == null ? $"OB #{e.Id} assigned to {g.GuardId}." : $"OB #{e.Id} reassigned from {previous} to {g.GuardId}.");
        }

        public async Task<IActionResult> OnPostEscalateAsync(int id, string? note)
        {
            var (e, err) = await LoadOwnedAsync(id);
            if (e == null) return Done(false, err!);
            if (e.Status == "Resolved") return Done(false, "This incident is already resolved.");
            if (e.EscalatedToAdminAt != null) return Done(false, $"OB #{e.Id} is already escalated to the admin.");
            note = (note ?? "").Trim();
            if (note.Length > 500) return Done(false, "Escalation note must be at most 500 characters.");

            var previous = e.AssignedGuardId;
            e.EscalatedToAdminAt = DateTime.UtcNow;
            e.EscalatedBy = Me;
            e.EscalationNote = note.Length == 0 ? null : note;
            if (previous != null && e.GuardStatus != "Resolved") { e.AssignedGuardId = null; e.GuardStatus = null; }
            e.Status = "Open";
            IncidentAssignment.Audit(_db, Me, "Escalate incident to admin", $"OB #{e.Id} ({e.Priority}, {e.Site!.Name}) escalated" + (previous != null ? $"; unassigned from {previous}" : "") + (note.Length > 0 ? $": {note}" : ""), "Warning");
            await _db.SaveChangesAsync();
            return Done(true, $"OB #{e.Id} escalated to the admin.");
        }
    }
}