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
    /// <summary>Supervisor: assign simple incidents at their properties to one guard of that property; optionally with how-to-handle instructions.</summary>
    [Authorize(Roles = "Supervisor")]
    public class IncidentsModel : PageModel
    {
        private readonly Security_firm_projectContext _db;
        private readonly IEmailSender _email;
        private readonly ILogger<IncidentsModel> _logger;
        public IncidentsModel(Security_firm_projectContext db, IEmailSender email, ILogger<IncidentsModel> logger) { _db = db; _email = email; _logger = logger; }

        public List<DigitalOB> Entries { get; set; } = new();
        public Dictionary<int, List<IncidentAssignment.GuardOption>> GuardsByProperty { get; set; } = new();
        public List<Property> MyProperties { get; set; } = new();
        public Dictionary<string, User> Loggers { get; set; } = new(StringComparer.OrdinalIgnoreCase);
        public User? Supervisor { get; set; }
        public int AssignedToMeOpen { get; set; }
        [BindProperty(SupportsGet = true)] public string? Show { get; set; } // open (default) | all

        [TempData] public string StatusMessage { get; set; } = string.Empty;
        [TempData] public bool IsSuccess { get; set; }

        private string Me => User.FindFirstValue(ClaimTypes.Name) ?? User.Identity?.Name ?? "Unknown";

        public async Task OnGetAsync()
        {
            var (sup, properties) = await IncidentAssignment.SupervisorScopeAsync(_db, Me);
            Supervisor = sup; MyProperties = properties;
            var q = IncidentAssignment.ScopedIncidents(_db, sup, properties);
            await IncidentVerification.CheckOverdueAsync(_db, _email, _logger, sup?.OrganizationId ?? -1);
            if (Show != "all") q = q.Where(o => o.Status != "Resolved" || o.VerificationStatus == IncidentVerification.Pending);
            var list = await q.OrderByDescending(o => o.Timestamp).Take(200).ToListAsync();
            // Incidents the admin assigned to me come first.
            Entries = list.OrderByDescending(o => IncidentAssignment.IsAssignedTo(o, sup) && o.Status != "Resolved").ThenByDescending(o => o.Timestamp).ToList();
            AssignedToMeOpen = Entries.Count(o => IncidentAssignment.IsAssignedTo(o, sup) && o.Status != "Resolved");
            Loggers = await IncidentAssignment.LoggersAsync(_db, Entries.Select(o => o.GuardId), sup?.OrganizationId);
            foreach (var s in Entries.Select(o => o.Property!).Concat(properties).GroupBy(s => s.Id).Select(g => g.First()))
                GuardsByProperty[s.Id] = await IncidentAssignment.EligibleGuardsAsync(_db, s);
        }

        private async Task<(DigitalOB? Entry, string? Error)> LoadOwnedAsync(int id)
        {
            var (sup, properties) = await IncidentAssignment.SupervisorScopeAsync(_db, Me);
            var e = await IncidentAssignment.ScopedIncidents(_db, sup, properties).FirstOrDefaultAsync(o => o.Id == id);
            return e == null ? (null, "Incident not found at your properties.") : (e, null);
        }

        private IActionResult Done(bool ok, string msg) { IsSuccess = ok; StatusMessage = msg; return RedirectToPage(new { Show }); }

        public async Task<IActionResult> OnPostAssignAsync(int id, string? guardId, string? howToHandle)
        {
            var (e, err) = await LoadOwnedAsync(id);
            if (e == null) { IncidentAssignment.Audit(_db, Me, "Assign incident to guard", "Denied: OB entry not in supervisor scope", "Failed"); await _db.SaveChangesAsync(); return Done(false, err!); }
            if (!IncidentAssignment.IsAssignable(e))
                return Done(false, e.Status == "Resolved" ? "This incident is already resolved." : $"{RefLabels.Ob(e)} is {e.Priority} priority (not delegated to a supervisor) or escalated, so it stays with the admin and can't be assigned to a guard.");
            if (string.IsNullOrWhiteSpace(guardId)) return Done(false, "Select a guard.");
            howToHandle = (howToHandle ?? "").Trim();
            if (howToHandle.Length > 1000) return Done(false, "How to handle must be at most 1000 characters.");

            var eligible = await IncidentAssignment.EligibleGuardsAsync(_db, e.Property!);
            var g = eligible.FirstOrDefault(x => string.Equals(x.GuardId, guardId.Trim(), StringComparison.OrdinalIgnoreCase));
            if (g == null)
            {
                IncidentAssignment.Audit(_db, Me, "Assign incident to guard", $"Denied: '{guardId}' is not a guard of {e.Property!.Name} ({RefLabels.Ob(e)})", "Failed");
                await _db.SaveChangesAsync();
                return Done(false, $"That guard is not assigned to {e.Property!.Name}.");
            }
            if (string.Equals(e.AssignedGuardId, g.GuardId, StringComparison.OrdinalIgnoreCase) && e.GuardStatus != "Resolved")
            {
                // Same guard: just update the instructions.
                if ((e.HandlingInstructions ?? "") == howToHandle) return Done(false, $"{RefLabels.Ob(e)} is already assigned to {g.GuardId}.");
                e.HandlingInstructions = howToHandle.Length == 0 ? null : howToHandle;
                IncidentAssignment.Audit(_db, Me, "Update handling instructions", $"{RefLabels.Ob(e)} instructions updated for {g.GuardId}");
                await _db.SaveChangesAsync();
                return Done(true, $"Instructions for {RefLabels.Ob(e)} updated.");
            }

            var previous = e.AssignedGuardId;
            e.AssignedGuardId = g.GuardId;
            e.GuardStatus = "Assigned";
            e.GuardAssignedBy = Me;
            e.GuardAssignedAt = DateTime.UtcNow;
            e.GuardResolutionNote = null;
            e.GuardResolvedAt = null;
            e.HandlingInstructions = howToHandle.Length == 0 ? null : howToHandle;
            e.Status = "Assigned";
            if (string.IsNullOrEmpty(e.AssignedSupervisor)) e.AssignedSupervisor = Me;
            var action = previous == null ? "Assign incident to guard" : "Reassign incident to guard";
            IncidentAssignment.Audit(_db, Me, action, previous == null
                ? $"{RefLabels.Ob(e)} ({e.Priority}, {e.Property!.Name}) assigned to {g.GuardId}"
                : $"{RefLabels.Ob(e)} ({e.Priority}, {e.Property!.Name}) reassigned from {previous} to {g.GuardId}");
            GuardNotifications.Add(_db, await GuardIdentity.FindGuardAsync(_db, g.GuardId), GuardNotifications.IncidentAssigned,
                $"{RefLabels.Ob(e)} ({e.Priority}) at {e.Property!.Name} was assigned to you by {Me}.{(howToHandle.Length > 0 ? " Instructions: " + howToHandle : "")}",
                GuardNotifications.IncidentLink(e.Id), CriticalIncidents.IsCritical(e));
            await CriticalIncidents.AddTimelineAsync(_db, e, Me, "Supervisor", "Update",
                $"{(previous == null ? "Assigned" : $"Reassigned from {previous}")} to guard {g.GuardId}.{(howToHandle.Length > 0 ? " Instructions: " + howToHandle : "")}");
            await _db.SaveChangesAsync();
            return Done(true, previous == null ? $"{RefLabels.Ob(e)} assigned to {g.GuardId}." : $"{RefLabels.Ob(e)} reassigned from {previous} to {g.GuardId}.");
        }
    }
}