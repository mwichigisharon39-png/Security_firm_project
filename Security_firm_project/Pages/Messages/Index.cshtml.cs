using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;
using Security_firm_project.Data;
using Security_firm_project.Models;
using Security_firm_project.Services;

namespace Security_firm_project.Pages.Messages
{
    /// <summary>Admin: compose messages/warnings to guards (CC to covering supervisors) and list sent messages.</summary>
    [Authorize(Roles = "Admin")]
    public class IndexModel : PageModel
    {
        private readonly Security_firm_projectContext _db;
        private readonly ILogger<IndexModel> _logger;
        public IndexModel(Security_firm_projectContext db, ILogger<IndexModel> logger) { _db = db; _logger = logger; }

        public List<User> Guards { get; set; } = new();
        public List<User> Supervisors { get; set; } = new();
        /// <summary>"guards" (default) or "supervisors".</summary>
        [BindProperty(SupportsGet = true)] public string? Tab { get; set; }
        public bool SupTab => string.Equals(Tab, "supervisors", StringComparison.OrdinalIgnoreCase);
        public List<Property> Properties { get; set; } = new();
        public List<Zone> Zones { get; set; } = new();
        public List<GuardMessage> Sent { get; set; } = new();
        public Dictionary<int, int> ReplyCounts { get; set; } = new();

        [BindProperty(SupportsGet = true)] public string? FType { get; set; }
        [BindProperty(SupportsGet = true)] public int? FGuard { get; set; }
        [BindProperty(SupportsGet = true)] public bool Unack { get; set; }
        [BindProperty(SupportsGet = true)] public int? To { get; set; } // preselect guard

        [TempData] public string StatusMessage { get; set; } = string.Empty;
        [TempData] public bool IsSuccess { get; set; }

        private int Org => EmergencyExitService.OrgId(User);
        private string Me => CriticalIncidents.NameOf(User);

        public async Task OnGetAsync()
        {
            var org = Org;
            Guards = await _db.Users.Where(u => u.Role == "Guard" && u.OrganizationId == org).OrderBy(u => u.Username ?? u.Email).ToListAsync();
            Properties = await _db.Properties.Where(s => s.OrganizationId == org).OrderBy(s => s.Name).ToListAsync();
            Supervisors = await _db.Users.Where(u => u.Role == "Supervisor" && u.OrganizationId == org).OrderBy(u => u.Username ?? u.Email).ToListAsync();
            Zones = await _db.Zones.Where(z => z.OrganizationId == org).OrderBy(z => z.Name).ToListAsync();
            var role = SupTab ? GuardMessaging.ToSupervisor : GuardMessaging.ToGuard;
            var q = _db.GuardMessages.Include(m => m.Copies).Where(m => m.OrganizationId == org && m.RecipientRole == role);
            if (!string.IsNullOrWhiteSpace(FType) && GuardMessaging.Types.Contains(FType)) q = q.Where(m => m.Type == FType);
            if (FGuard.HasValue) q = q.Where(m => m.GuardUserId == FGuard.Value);
            if (Unack) q = q.Where(m => m.AcknowledgedAt == null && GuardMessaging.WarningTypes.Contains(m.Type));
            Sent = await q.OrderByDescending(m => m.SentAt).Take(300).ToListAsync();
            var ids = Sent.Select(m => m.Id).ToList();
            ReplyCounts = await _db.GuardMessageReplies.Where(r => ids.Contains(r.GuardMessageId)).GroupBy(r => r.GuardMessageId)
                .Select(g => new { g.Key, C = g.Count() }).ToDictionaryAsync(x => x.Key, x => x.C);
        }

        private IActionResult Done(bool ok, string msg) { IsSuccess = ok; StatusMessage = msg; return RedirectToPage(new { Tab }); }

        /// <summary>Admin -> supervisor(s). Bulk (all / zone) = General notice only. No CC.</summary>
        public async Task<IActionResult> OnPostSendSupervisorAsync(string? mode, int? supervisorUserId, int? zoneId, string? type, string? subject, string? body, int? digitalOBId)
        {
            Tab = "supervisors";
            var org = Org;
            type = GuardMessaging.Types.FirstOrDefault(t => t == type);
            subject = (subject ?? "").Trim(); body = (body ?? "").Trim();
            if (type == null) return Done(false, "Pick a message type.");
            if (subject.Length < 3 || subject.Length > 200) return Done(false, "Subject must be 3-200 characters.");
            if (body.Length < 5 || body.Length > 4000) return Done(false, "Message must be 5-4000 characters.");
            if (digitalOBId.HasValue && !await _db.DigitalOB.AnyAsync(o => o.Id == digitalOBId && o.Property != null && o.Property.OrganizationId == org))
                return Done(false, $"OB #{digitalOBId} was not found in your organization.");
            var sender = await GuardMessaging.CurrentUserAsync(_db, User);
            List<User> targets; string? bulkKey = null;
            if (mode == "all" || mode == "zone")
            {
                if (type != GuardMessaging.General)
                {
                    GuardMessaging.Audit(_db, Me, "Send supervisor message", $"Denied: bulk {type} (bulk is for General notice only)", "Failed");
                    await _db.SaveChangesAsync();
                    return Done(false, "Bulk sending is only allowed for General notices. Warnings and commendations go to one supervisor.");
                }
                if (digitalOBId.HasValue) return Done(false, "A linked incident applies to single-supervisor messages only.");
                var q = _db.Users.Where(u => u.Role == "Supervisor" && u.OrganizationId == org);
                if (mode == "zone")
                {
                    var z = await _db.Zones.FirstOrDefaultAsync(x => x.Id == zoneId && x.OrganizationId == org);
                    if (z == null) return Done(false, "Pick a zone.");
                    var ids = await _db.SupervisorZones.Where(sz => sz.ZoneId == z.Id).Select(sz => sz.UserId).ToListAsync();
                    var propertySups = await _db.Properties.Where(s => s.OrganizationId == org && s.ZoneId == z.Id && s.SupervisorUserId != null).Select(s => s.SupervisorUserId!.Value).ToListAsync();
                    ids.AddRange(propertySups);
                    var zoneProps = await _db.Properties.Where(s => s.OrganizationId == org && s.ZoneId == z.Id).Select(s => s.Id).ToListAsync();
                    ids.AddRange(await Security_firm_project.Services.PropertySupervisorLinks.SupervisorIdsAsync(_db, zoneProps)); // covering too
                    q = q.Where(u => ids.Contains(u.Id));
                }
                targets = await q.ToListAsync();
                if (targets.Count == 0) return Done(false, mode == "zone" ? "No supervisors cover that zone." : "No supervisors in your organization.");
                bulkKey = Guid.NewGuid().ToString("N")[..12];
            }
            else
            {
                var s = await _db.Users.FirstOrDefaultAsync(u => u.Id == supervisorUserId && u.Role == "Supervisor" && u.OrganizationId == org);
                if (s == null) return Done(false, "Pick a supervisor.");
                targets = new() { s };
            }
            foreach (var s in targets)
                await GuardMessaging.SendToSupervisorAsync(_db, _logger, sender, Me, s, type, subject, body, digitalOBId, bulkKey);
            return Done(true, targets.Count == 1 ? $"{type} sent to supervisor {GuardMessaging.DisplayName(targets[0])}." : $"General notice sent to {targets.Count} supervisors.");
        }

        public async Task<IActionResult> OnPostSendAsync(string? mode, int? guardUserId, int? propertyId, int? zoneId, string? type, string? subject, string? body, int? digitalOBId, DateTime? attendanceDate)
        {
            var org = Org;
            type = GuardMessaging.Types.FirstOrDefault(t => t == type);
            subject = (subject ?? "").Trim(); body = (body ?? "").Trim();
            if (type == null) return Done(false, "Pick a message type.");
            if (subject.Length < 3 || subject.Length > 200) return Done(false, "Subject must be 3-200 characters.");
            if (body.Length < 5 || body.Length > 4000) return Done(false, "Message must be 5-4000 characters.");
            if (digitalOBId.HasValue && !await _db.DigitalOB.AnyAsync(o => o.Id == digitalOBId && o.Property != null && o.Property.OrganizationId == org))
                return Done(false, $"OB #{digitalOBId} was not found in your organization.");
            if (attendanceDate.HasValue && (attendanceDate.Value.Date > DateTime.UtcNow.AddHours(3).Date || attendanceDate.Value.Year < 2000))
                return Done(false, "Attendance date can't be in the future.");

            var sender = await GuardMessaging.CurrentUserAsync(_db, User);
            List<User> targets;
            string? bulkKey = null;
            if (mode == "property" || mode == "zone")
            {
                if (type != GuardMessaging.General)
                {
                    GuardMessaging.Audit(_db, Me, "Send guard message", $"Denied: bulk {type} (bulk is for General notice only)", "Failed");
                    await _db.SaveChangesAsync();
                    return Done(false, "Bulk sending (property/zone) is only allowed for General notices. Warnings and commendations go to one guard.");
                }
                List<int> propertyIds;
                if (mode == "property")
                {
                    var s = await _db.Properties.FirstOrDefaultAsync(x => x.Id == propertyId && x.OrganizationId == org);
                    if (s == null) return Done(false, "Pick a property.");
                    propertyIds = new() { s.Id };
                }
                else
                {
                    var z = await _db.Zones.FirstOrDefaultAsync(x => x.Id == zoneId && x.OrganizationId == org);
                    if (z == null) return Done(false, "Pick a zone.");
                    propertyIds = await _db.Properties.Where(s => s.OrganizationId == org && s.ZoneId == z.Id).Select(s => s.Id).ToListAsync();
                }
                targets = await _db.Users.Where(u => u.Role == "Guard" && u.OrganizationId == org && u.AssignedPropertyId != null && propertyIds.Contains(u.AssignedPropertyId.Value)).ToListAsync();
                if (targets.Count == 0) return Done(false, "No guards are assigned to that property/zone.");
                if (digitalOBId.HasValue || attendanceDate.HasValue) return Done(false, "Linked incident / attendance date apply to single-guard messages only.");
                bulkKey = Guid.NewGuid().ToString("N")[..12];
            }
            else
            {
                var g = await _db.Users.FirstOrDefaultAsync(u => u.Id == guardUserId && u.Role == "Guard" && u.OrganizationId == org);
                if (g == null) return Done(false, "Pick a guard.");
                targets = new() { g };
            }

            var noCc = 0;
            foreach (var g in targets)
            {
                var m = await GuardMessaging.SendAsync(_db, _logger, sender, Me, g, type, subject, body, digitalOBId, attendanceDate, bulkKey);
                if (m.CcNote != null) noCc++;
            }
            var msg = targets.Count == 1 ? $"{type} sent to {GuardIdentity.CanonicalId(targets[0])}." : $"General notice sent to {targets.Count} guards.";
            if (noCc > 0) msg += targets.Count == 1 ? " No supervisor copied (no covering supervisor for the guard's property)." : $" {noCc} had no supervisor to copy.";
            return Done(true, msg);
        }
    }
}
