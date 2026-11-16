using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.AspNetCore.Mvc.Rendering;
using Microsoft.EntityFrameworkCore;
using Security_firm_project.Data;
using Security_firm_project.Models;
using Security_firm_project.Services;

namespace Security_firm_project.Pages.Supervisor
{
    /// <summary>Simplified supervisor Digital OB: guards on duty, incidents at my site(s), incidents assigned to me.</summary>
    [Authorize(Roles = "Supervisor")]
    public class DigitalOBModel : PageModel
    {
        private readonly Security_firm_projectContext _db;
        private readonly IEmailSender _email;
        private readonly ILogger<DigitalOBModel> _logger;
        public DigitalOBModel(Security_firm_projectContext db, IEmailSender email, ILogger<DigitalOBModel> logger) { _db = db; _email = email; _logger = logger; }

        public List<Site> MySites { get; set; } = new();
        public List<Attendance> GuardsOnSite { get; set; } = new();
        public List<DigitalOB> SiteIncidents { get; set; } = new();
        public List<DigitalOB> AssignedToMe { get; set; } = new();
        public Dictionary<string, User> Users { get; set; } = new(StringComparer.OrdinalIgnoreCase);
        public SelectList SiteList { get; set; } = default!;

        [BindProperty] public DigitalOB NewEntry { get; set; } = new();
        [TempData] public string StatusMessage { get; set; } = string.Empty;
        [TempData] public bool IsSuccess { get; set; }

        /// <summary>Supervisor logs a new OB entry at one of their own sites.</summary>
        public async Task<IActionResult> OnPostAsync()
        {
            var (sup, sites) = await IncidentAssignment.SupervisorScopeAsync(_db, Me);
            if (!sites.Any(s => s.Id == NewEntry.SiteId)) { IsSuccess = false; StatusMessage = "Pick one of your sites."; return RedirectToPage(); }
            if (string.IsNullOrWhiteSpace(NewEntry.Description)) { IsSuccess = false; StatusMessage = "Description is required."; return RedirectToPage(); }
            var entry = new DigitalOB
            {
                GuardId = sup != null ? (sup.Email ?? sup.Username ?? Me) : Me,
                SiteId = NewEntry.SiteId,
                EntryType = NewEntry.EntryType == "Complaint" ? "Complaint" : "Incident",
                IncidentType = string.IsNullOrWhiteSpace(NewEntry.IncidentType) ? "Routine Log" : NewEntry.IncidentType,
                Priority = new[] { "Low", "Medium", "High", "Critical" }.Contains(NewEntry.Priority) ? NewEntry.Priority : "Low",
                Shift = NewEntry.Shift == "Night" ? "Night" : "Day",
                Description = NewEntry.Description.Trim(),
                Timestamp = DateTime.UtcNow,
                Status = "Open"
            };
            _db.DigitalOB.Add(entry);
            IncidentAssignment.Audit(_db, Me, "Log OB entry", $"Supervisor logged {entry.EntryType} ({entry.Priority}) at site #{entry.SiteId}");
            await _db.SaveChangesAsync();
            await CriticalIncidents.OnCreatedAsync(_db, _email, _logger, entry, User);
            IsSuccess = true; StatusMessage = "OB entry logged.";
            return RedirectToPage();
        }

        private string Me => User.FindFirstValue(ClaimTypes.Name) ?? User.Identity?.Name ?? "Unknown";

        public async Task OnGetAsync()
        {
            var (sup, sites) = await IncidentAssignment.SupervisorScopeAsync(_db, Me);
            await IncidentVerification.CheckOverdueAsync(_db, _email, _logger, sup?.OrganizationId ?? -1);
            MySites = sites; SiteList = new SelectList(sites, "Id", "Name");
            var ids = sites.Select(s => s.Id).ToList();

            // 1) Guards currently at site: checked in and not yet checked out (no time limit).
            GuardsOnSite = (await _db.Attendance.Include(a => a.Site)
                    .Where(a => a.SiteId != null && ids.Contains(a.SiteId.Value) && a.CheckOutTimestamp == null)
                    .OrderByDescending(a => a.Timestamp).ToListAsync())
                .GroupBy(a => a.GuardId, StringComparer.OrdinalIgnoreCase).Select(g => g.First()).ToList();

            // 2) + 3) Open incidents in the supervisor's scope, split by "assigned to me".
            var open = await IncidentAssignment.ScopedIncidents(_db, sup, sites)
                .Where(o => o.EntryType == "Incident" && (o.Status != "Resolved" || o.VerificationStatus == IncidentVerification.Pending))
                .OrderByDescending(o => o.Timestamp).Take(200).ToListAsync();
            AssignedToMe = open.Where(o => IncidentAssignment.IsAssignedTo(o, sup)).ToList();
            SiteIncidents = open.Where(o => ids.Contains(o.SiteId) && !IncidentAssignment.IsAssignedTo(o, sup)).ToList();

            Users = await IncidentAssignment.LoggersAsync(_db,
                GuardsOnSite.Select(a => a.GuardId).Concat(open.Select(o => o.GuardId)), sup?.OrganizationId);
        }

        public string NameOf(string? id) =>
            id != null && Users.TryGetValue(id, out var u) ? (u.Username ?? u.Email ?? id) : (id ?? "-");
    }
}
