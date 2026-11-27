using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;
using Security_firm_project.Controllers;
using Security_firm_project.Data;
using Security_firm_project.Services;
using Security_firm_project.Models;

namespace Security_firm_project.Pages.Admin
{
    [Authorize(Roles = "Admin,Office")]
    public class DashboardModel : PageModel
    {
        private readonly Security_firm_projectContext _context;
        public DashboardModel(Security_firm_projectContext context) => _context = context;

        // ── KPIs ────────────────────────────────────────────────────
        public int TotalProperties            { get; set; }
        public int TotalGuardCheckIns    { get; set; }
        public int TodayCheckIns         { get; set; }
        public int HighPriorityIncidents { get; set; }
        public int TotalOBEntries        { get; set; }
        public int TotalVisitsThisMonth  { get; set; }
        public int OpenComplaints        { get; set; }
        public int TotalComplaints       { get; set; }

        // ── Operational tables ──────────────────────────────────────
        public List<Attendance>       RecentCheckIns   { get; set; } = new();
        public List<DigitalOB>        RecentIncidents  { get; set; } = new();
        public List<SupervisorVisit>  RecentVisits     { get; set; } = new();
        public List<ClientComplaints> RecentComplaints { get; set; } = new();
        public List<AuditEntry>       AuditLog         { get; set; } = new();

        // ── Personnel (built from static registry + live DB data) ───
        public List<GuardSummary>      Guards      { get; set; } = new();
        public List<SupervisorSummary> Supervisors { get; set; } = new();
        public List<ClientSummary>     Clients     { get; set; } = new();
        public List<Property>              AllProperties    { get; set; } = new();

        public async Task OnGetAsync()
        {
            var today      = KenyaTime.TodayStartUtc(); // start of today in Kenya (EAT), as UTC
            var monthStart = new DateTime(DateTime.UtcNow.Year, DateTime.UtcNow.Month, 1, 0, 0, 0, DateTimeKind.Utc);

            // ── KPIs ─────────────────────────────────────────────────
            TotalProperties            = await _context.Properties.CountAsync();
            TotalGuardCheckIns    = await _context.Attendance.CountAsync();
            TodayCheckIns         = await _context.Attendance.CountAsync(a => a.Timestamp >= today);
            TotalOBEntries        = await _context.DigitalOB.CountAsync();
            HighPriorityIncidents = await _context.DigitalOB.CountAsync(o => o.Priority == "High" || o.Priority == "Critical");
            TotalVisitsThisMonth  = await _context.Supervisorvisits.CountAsync(v => v.VisitTime >= monthStart);
            OpenComplaints        = await _context.ClientComplaints.CountAsync(c => c.Status == "Open");
            TotalComplaints       = await _context.ClientComplaints.CountAsync(c => _context.TenantOrganizationId == null || (c.Property != null && c.Property.OrganizationId == _context.TenantOrganizationId)) + await _context.DigitalOB.CountAsync(o => o.EntryType == "Complaint"); // client + guard OB complaints

            // ── Operational tables ────────────────────────────────────
            RecentCheckIns = await _context.Attendance
                .Include(a => a.Property).OrderByDescending(a => a.Timestamp).Take(20).ToListAsync();

            RecentIncidents = await _context.DigitalOB
                .Include(d => d.Property).OrderByDescending(d => d.Timestamp).Take(20).ToListAsync();

            RecentVisits = await _context.Supervisorvisits
                .Include(v => v.Property).OrderByDescending(v => v.VisitTime).Take(20).ToListAsync();

            RecentComplaints = await _context.ClientComplaints
                .Include(c => c.Property).OrderByDescending(c => c.CreatedAt).Take(20).ToListAsync();

            AllProperties = await _context.Properties.ToListAsync();
            // Expose available properties for in-page assignment modal
            ViewData["AvailableProperties"] = AllProperties;
            AuditLog = BuildAuditLog();

            // ── Guards: start from registry, enrich with live DB data ─
            var guardEmails = AccountController.Users
                .Where(u => u.Value.Role == "Guard")
                .Select(u => u.Key)
                .ToList();

            // Latest check-in per guard from DB
            var latestCheckIns = await _context.Attendance
                .Include(a => a.Property)
                .Where(a => guardEmails.Contains(a.GuardId))
                .GroupBy(a => a.GuardId)
                .Select(g => new
                {
                    GuardId      = g.Key,
                    LastCheckIn  = g.Max(a => a.Timestamp),
                    LastPropertyName = g.OrderByDescending(a => a.Timestamp).First().Property!.Name,
                    WithinGeo    = g.OrderByDescending(a => a.Timestamp).First().IsWithinGeofence
                })
                .ToListAsync();

            var checkInLookup = latestCheckIns.ToDictionary(c => c.GuardId);

            // Build guards list from registry. Do NOT auto-assign based on last check-in; Admin must assign properties manually.
            Guards = guardEmails.Select(email =>
            {
                var reg = AccountController.Users[email];
                checkInLookup.TryGetValue(email, out var ci);
                return new GuardSummary
                {
                    GuardId      = email,
                    // Preserve assigned property only if explicitly set by Admin (registry). Do not infer from attendance data.
                    AssignedProperty = reg.AssignedProperty,
                    Contact      = email,
                    LastCheckIn  = ci?.LastCheckIn ?? DateTime.MinValue,
                    IsCheckedIn  = ci != null && ci.LastCheckIn >= today && ci.WithinGeo
                };
            }).OrderBy(g => g.GuardId).ToList();

            // ── Supervisors: registry + live visit data ───────────────
            var supervisorEmails = AccountController.Users
                .Where(u => u.Value.Role == "Supervisor")
                .Select(u => u.Key)
                .ToList();

            var supervisorVisits = await _context.Supervisorvisits
                .Include(v => v.Property)
                .Where(v => supervisorEmails.Contains(v.SupervisorId))
                .GroupBy(v => v.SupervisorId)
                .Select(g => new
                {
                    SupervisorId = g.Key,
                    LastVisit    = g.Max(v => v.VisitTime),
                    PropertiesCovered = g.Select(v => v.Property!.Name).Distinct().ToList(),
                    TotalVisits  = g.Count()
                })
                .ToListAsync();

            var visitLookup = supervisorVisits.ToDictionary(v => v.SupervisorId);

            Supervisors = supervisorEmails.Select(email =>
            {
                var reg = AccountController.Users[email];
                visitLookup.TryGetValue(email, out var vs);
                return new SupervisorSummary
                {
                    SupervisorId = email,
                    Contact      = email,
                    Region       = reg.Region,
                    PropertiesCovered = vs != null ? string.Join(", ", vs.PropertiesCovered) : reg.AssignedProperty,
                    LastVisit    = vs?.LastVisit ?? DateTime.MinValue,
                    TotalVisits  = vs?.TotalVisits ?? 0
                };
            }).OrderBy(s => s.SupervisorId).ToList();

            // ── Clients: registry + live complaint data ───────────────
            var clientEmails = AccountController.Users
                .Where(u => u.Value.Role == "Client")
                .Select(u => u.Key)
                .ToList();

            var clientComplaints = await _context.ClientComplaints
                .Include(c => c.Property)
                .Where(c => clientEmails.Contains(c.ClientUserId))
                .GroupBy(c => c.ClientUserId)
                .Select(g => new
                {
                    ClientId     = g.Key,
                    PropertiesCovered = g.Select(c => c.Property!.Name).Distinct().ToList(),
                    TotalComps   = g.Count(),
                    OpenComps    = g.Count(c => c.Status == "Open"),
                    LastActivity = g.Max(c => c.CreatedAt)
                })
                .ToListAsync();

            var complaintLookup = clientComplaints.ToDictionary(c => c.ClientId);

            Clients = clientEmails.Select(email =>
            {
                var reg = AccountController.Users[email];
                complaintLookup.TryGetValue(email, out var cc);
                return new ClientSummary
                {
                    ClientId        = email,
                    AccountEmail    = email,
                    AssignedProperties   = cc != null ? string.Join(", ", cc.PropertiesCovered) : reg.AssignedProperty,
                    ContactPhone    = "—",
                    TotalComplaints = cc?.TotalComps   ?? 0,
                    OpenComplaints  = cc?.OpenComps    ?? 0,
                    Status          = "Active",
                    LastActivity    = cc?.LastActivity ?? DateTime.MinValue
                };
            }).OrderBy(c => c.ClientId).ToList();
        }

        public async Task<IActionResult> OnPostAssignPropertyAsync(string guardId, int propertyId)
        {
            if (string.IsNullOrWhiteSpace(guardId))
                return RedirectToPage();

            var property = await _context.Properties.FirstOrDefaultAsync(s => s.Id == propertyId);
            if (_context.IsInCurrentTenant(property))
            {
                // Update in-memory registry used by the app (AccountController.Users)
                if (AccountController.Users.ContainsKey(guardId))
                {
                    var existing = AccountController.Users[guardId];
                    AccountController.Users[guardId] = (existing.Password, existing.Role, property!.Name, existing.Region);
                }
            }

            return RedirectToPage();
        }

        private List<AuditEntry> BuildAuditLog()
        {
            var entries = new List<AuditEntry>();
            foreach (var c in RecentCheckIns)
                entries.Add(new AuditEntry { Timestamp = c.Timestamp, Actor = c.GuardId,
                    Action = "Guard Check-In",
                    Detail = $"Property: {c.Property?.Name ?? c.PropertyId.ToString()} — Geofence: {c.IsWithinGeofence}",
                    Category = "Attendance" });
            foreach (var o in RecentIncidents)
                entries.Add(new AuditEntry { Timestamp = o.Timestamp, Actor = o.GuardId,
                    Action = $"Incident — {o.IncidentType}",
                    Detail = $"Property: {o.Property?.Name ?? o.PropertyId.ToString()} | Priority: {o.Priority}",
                    Category = "Incident" });
            foreach (var v in RecentVisits)
                entries.Add(new AuditEntry { Timestamp = v.VisitTime, Actor = v.SupervisorId,
                    Action = "Supervisor Visit",
                    Detail = $"Property: {v.Property?.Name ?? v.PropertyId.ToString()} | Satisfactory: {v.IsPropertySatisfactory}",
                    Category = "Supervision" });
            foreach (var c in RecentComplaints)
                entries.Add(new AuditEntry { Timestamp = c.CreatedAt, Actor = c.ClientUserId,
                    Action = $"Complaint — {c.Subject}",
                    Detail = $"Property: {c.Property?.Name ?? c.PropertyId.ToString()} | Status: {c.Status}",
                    Category = "Complaint" });
            return entries.OrderByDescending(e => e.Timestamp).Take(40).ToList();
        }
    }

    public class AuditEntry
    {
        public DateTime Timestamp { get; set; }
        public string Actor    { get; set; } = string.Empty;
        public string Action   { get; set; } = string.Empty;
        public string Detail   { get; set; } = string.Empty;
        public string Category { get; set; } = string.Empty;
    }

    public class GuardSummary
    {
        public string   GuardId      { get; set; } = string.Empty;
        public string   AssignedProperty { get; set; } = string.Empty;
        public string   Contact      { get; set; } = string.Empty;
        public DateTime LastCheckIn  { get; set; }
        public bool     IsCheckedIn  { get; set; }
    }

    public class SupervisorSummary
    {
        public string   SupervisorId  { get; set; } = string.Empty;
        public string   Contact       { get; set; } = string.Empty;
        public string   Region        { get; set; } = string.Empty;
        public string   PropertiesCovered  { get; set; } = string.Empty;
        public DateTime LastVisit     { get; set; }
        public int      TotalVisits   { get; set; }
    }

    public class ClientSummary
    {
        public string   ClientId        { get; set; } = string.Empty;
        public string   AccountEmail    { get; set; } = string.Empty;
        public string   AssignedProperties   { get; set; } = string.Empty;
        public string   ContactPhone    { get; set; } = string.Empty;
        public int      TotalComplaints { get; set; }
        public int      OpenComplaints  { get; set; }
        public string   Status          { get; set; } = "Active";
        public DateTime LastActivity    { get; set; }
    }
}
