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
    /// <summary>Simplified supervisor Digital OB: guards on duty, incidents at my properties, incidents assigned to me.</summary>
    [Authorize(Roles = "Supervisor")]
    public class DigitalOBModel : PageModel
    {
        private readonly Security_firm_projectContext _db;
        private readonly IEmailSender _email;
        private readonly ILogger<DigitalOBModel> _logger;
        public DigitalOBModel(Security_firm_projectContext db, IEmailSender email, ILogger<DigitalOBModel> logger) { _db = db; _email = email; _logger = logger; }

        public List<Property> MyProperties { get; set; } = new();
        public List<Attendance> GuardsOnProperty { get; set; } = new();
        public List<DigitalOB> PropertyIncidents { get; set; } = new();
        public List<DigitalOB> AssignedToMe { get; set; } = new();
        public List<DigitalOB> Complaints { get; set; } = new();
        public List<DigitalOB> Occurrences { get; set; } = new();
        public Dictionary<string, User> Users { get; set; } = new(StringComparer.OrdinalIgnoreCase);
        public SelectList PropertyList { get; set; } = default!;

        [BindProperty] public DigitalOB NewEntry { get; set; } = new();
        [TempData] public string StatusMessage { get; set; } = string.Empty;
        [TempData] public bool IsSuccess { get; set; }

        /// <summary>Supervisor logs a new OB entry at one of their own properties.</summary>
        public async Task<IActionResult> OnPostAsync()
        {
            var (sup, properties) = await IncidentAssignment.SupervisorScopeAsync(_db, Me);
            if (!properties.Any(s => s.Id == NewEntry.PropertyId)) { IsSuccess = false; StatusMessage = "Pick one of your properties."; return RedirectToPage(); }
            if (string.IsNullOrWhiteSpace(NewEntry.Description)) { IsSuccess = false; StatusMessage = "Description is required."; return RedirectToPage(); }
            var entry = new DigitalOB
            {
                GuardId = sup != null ? (sup.Email ?? sup.Username ?? Me) : Me,
                PropertyId = NewEntry.PropertyId,
                EntryType = NewEntry.EntryType is "Complaint" or "Occurrence" ? NewEntry.EntryType : "Incident",
                IncidentType = string.IsNullOrWhiteSpace(NewEntry.IncidentType) ? "Routine Log" : NewEntry.IncidentType,
                Priority = new[] { "Low", "Medium", "High", "Critical" }.Contains(NewEntry.Priority) ? NewEntry.Priority : "Low",
                Shift = NewEntry.Shift == "Night" ? "Night" : "Day",
                Description = NewEntry.Description.Trim(),
                Timestamp = DateTime.UtcNow,
                Status = "Open"
            };
            _db.DigitalOB.Add(entry);
            var obPropName = await _db.Properties.Where(p => p.Id == entry.PropertyId).Select(p => p.Name).FirstOrDefaultAsync();
            IncidentAssignment.Audit(_db, Me, AuditTrail.ObAction(entry.EntryType, "logged"),
                $"Supervisor logged {entry.EntryType} ({entry.Priority}) at {obPropName ?? "the property"}", "Success", sup?.OrganizationId, entry.PropertyId);
            await _db.SaveChangesAsync();
            await CriticalIncidents.OnCreatedAsync(_db, _email, _logger, entry, User);
            IsSuccess = true; StatusMessage = "OB entry logged.";
            return RedirectToPage();
        }

        private string Me => User.FindFirstValue(ClaimTypes.Name) ?? User.Identity?.Name ?? "Unknown";

        public async Task OnGetAsync()
        {
            var (sup, properties) = await IncidentAssignment.SupervisorScopeAsync(_db, Me);
            await IncidentVerification.CheckOverdueAsync(_db, _email, _logger, sup?.OrganizationId ?? -1);
            var ids = properties.Select(s => s.Id).ToList();
            MyProperties = ids.Count == 0 ? properties : await _db.Properties.AsNoTracking()
                .Include(s => s.Region).Include(s => s.Zone)!.ThenInclude(z => z!.Region)
                .Where(s => ids.Contains(s.Id)).OrderBy(s => s.Name).ToListAsync();
            PropertyList = new SelectList(MyProperties, "Id", "Name");

            // 1) Guards currently at property: checked in and not yet checked out (no time limit).
            GuardsOnProperty = (await _db.Attendance.Include(a => a.Property)
                    .Where(a => a.PropertyId != null && ids.Contains(a.PropertyId.Value) && a.CheckOutTimestamp == null && a.Timestamp >= OnDuty.HardCutUtc() && (a.ExtendedUntilUtc ?? a.PlannedEndUtc ?? a.Timestamp.AddHours(OnDuty.FallbackShiftHours)) >= OnDuty.GraceCutUtc())
                    .OrderByDescending(a => a.Timestamp).ToListAsync())
                .GroupBy(a => a.GuardId, StringComparer.OrdinalIgnoreCase).Select(g => g.First()).ToList();

            // 2) + 3) Open incidents in the supervisor's scope, split by "assigned to me".
            var open = await IncidentAssignment.ScopedIncidents(_db, sup, properties)
                .Where(o => o.EntryType == "Incident" && (o.Status != "Resolved" || o.VerificationStatus == IncidentVerification.Pending))
                .OrderByDescending(o => o.Timestamp).Take(200).ToListAsync();
            AssignedToMe = open.Where(o => IncidentAssignment.IsAssignedTo(o, sup)).ToList();
            PropertyIncidents = open.Where(o => ids.Contains(o.PropertyId) && !IncidentAssignment.IsAssignedTo(o, sup)).ToList();
            if (ids.Count > 0)
            {
                Complaints = await ObPropertyLocation.WithPlace(_db.DigitalOB.AsNoTracking())
                    .Where(d => ids.Contains(d.PropertyId) && d.EntryType == "Complaint")
                    .OrderByDescending(d => d.Timestamp).Take(80).ToListAsync();
                Occurrences = await ObPropertyLocation.WithPlace(_db.DigitalOB.AsNoTracking())
                    .Where(d => ids.Contains(d.PropertyId) && d.EntryType == "Occurrence")
                    .OrderByDescending(d => d.Timestamp).Take(80).ToListAsync();
            }

            Users = await IncidentAssignment.LoggersAsync(_db,
                GuardsOnProperty.Select(a => a.GuardId).Concat(open.Select(o => o.GuardId))
                    .Concat(Complaints.Select(o => o.GuardId)).Concat(Occurrences.Select(o => o.GuardId)), sup?.OrganizationId);
        }

        public string NameOf(string? id) =>
            id != null && Users.TryGetValue(id, out var u) ? (u.Username ?? u.Email ?? id) : (id ?? "-");
    }
}
