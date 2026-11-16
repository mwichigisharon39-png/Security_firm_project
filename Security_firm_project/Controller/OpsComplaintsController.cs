using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.EntityFrameworkCore;
using Security_firm_project.Data;
using Security_firm_project.Models;
using Security_firm_project.Services;

namespace Security_firm_project.Controllers
{
    /// <summary>One row of the combined Ops complaints inbox (client portal complaint or guard OB complaint).</summary>
    public class OpsComplaintRow
    {
        /// <summary>"client" (ClientComplaints) or "guard" (DigitalOB with EntryType = Complaint).</summary>
        public string Source { get; set; } = "client";
        public int Id { get; set; }
        public DateTime CreatedUtc { get; set; }
        public string Subject { get; set; } = "";
        public string Description { get; set; } = "";
        public string Status { get; set; } = "Open";
        public Site? Site { get; set; }
        public string? Reporter { get; set; }
        public string Href { get; set; } = "";
    }

    public class OpsComplaintsVm
    {
        public List<OpsComplaintRow> Rows { get; set; } = new();
        public OpsScopeLookups Lookups { get; set; } = new();
        public string? Source { get; set; }
        public string? Status { get; set; }
        public int? SiteId { get; set; }
        public int? PropertyId { get; set; }
        public int? RegionId { get; set; }
        public int? ZoneId { get; set; }
        public DateTime? From { get; set; }
        public DateTime? To { get; set; }
        public string? Q { get; set; }
        public int OpenClient { get; set; }
        public int OpenGuard { get; set; }
        public int InProgressClient { get; set; }
    }

    public class OpsComplaintDetailVm
    {
        public ClientComplaints Complaint { get; set; } = null!;
        public User? Client { get; set; }
        public List<AuditLog> History { get; set; } = new();
    }

    /// <summary>
    /// Ops portal complaint management: one inbox for client-portal complaints (ClientComplaints) and
    /// guard complaints (Digital OB entries with EntryType "Complaint"). Client complaints get a status
    /// workflow (Open, In progress, Resolved, Closed) with notes recorded in the audit log, because the
    /// ClientComplaints table has no notes or assignee columns. Guard complaints are handled on the
    /// existing Ops incident page. Everything is scoped to the caller's organisation via the complaint's site.
    /// </summary>
    [Authorize(Roles = "OpsAdmin,PropertyAdmin")]
    [Route("Ops")]
    public class OpsComplaintsController : Controller
    {
        public static readonly string[] ClientStatuses = { "Open", "In progress", "Resolved", "Closed" };
        public const string AuditCategory = "Complaint";

        private readonly Security_firm_projectContext _db;
        public OpsComplaintsController(Security_firm_projectContext db) { _db = db; }

        private int OrgId => OpsAccess.OrgId(User);
        private string Actor => OpsAccess.Actor(User);

        public override void OnActionExecuting(ActionExecutingContext context)
        {
            if (!OpsAccess.IsOpsAdmin(User))
            {
                context.Result = Redirect("/Ops/ComingSoon");
                return;
            }
            ViewBag.OpsOrgName = OpsAccess.OrgName(User);
            ViewBag.OpsUserName = Actor;
            ViewBag.OpsRole = "Operations Admin";
            ViewBag.OpsNav = "complaints";
            base.OnActionExecuting(context);
        }

        /// <summary>Audit-log Detail prefix that ties a history entry to one client complaint.</summary>
        public static string Tag(int id) => "[CC#" + id + "]";

        public static bool IsClosedStatus(string? s) =>
            string.Equals(s, "Resolved", StringComparison.OrdinalIgnoreCase) || string.Equals(s, "Closed", StringComparison.OrdinalIgnoreCase);

        private IQueryable<ClientComplaints> ClientQuery(int orgId) =>
            _db.ClientComplaints.Include(c => c.Site).ThenInclude(s => s!.Zone).ThenInclude(z => z!.Region)
                .Include(c => c.Site).ThenInclude(s => s!.Property)
                .Where(c => c.Site != null && c.Site.OrganizationId == orgId);

        private IQueryable<DigitalOB> GuardQuery(int orgId) =>
            _db.DigitalOB.Include(o => o.Site).ThenInclude(s => s!.Zone).ThenInclude(z => z!.Region)
                .Include(o => o.Site).ThenInclude(s => s!.Property)
                .Where(o => o.EntryType == "Complaint" && o.Site != null && o.Site.OrganizationId == orgId);

        /// <summary>Open (unresolved) complaints for the dashboard tile: client not Resolved/Closed + guard not Resolved.</summary>
        public static async Task<int> OpenCountAsync(Security_firm_projectContext db, int orgId)
        {
            var client = await db.ClientComplaints.AsNoTracking()
                .CountAsync(c => c.Site != null && c.Site.OrganizationId == orgId && c.Status != "Resolved" && c.Status != "Closed");
            var guard = await db.DigitalOB.AsNoTracking()
                .CountAsync(o => o.EntryType == "Complaint" && o.Site != null && o.Site.OrganizationId == orgId && o.Status != "Resolved");
            return client + guard;
        }

        // ---- inbox ---------------------------------------------------------------------

        [HttpGet("Complaints")]
        public async Task<IActionResult> Index(string? source, string? status, int? siteId, int? propertyId, int? regionId, int? zoneId,
            DateTime? from, DateTime? to, string? q)
        {
            var orgId = OrgId;
            var vm = new OpsComplaintsVm
            {
                Source = source, Status = status, SiteId = siteId, PropertyId = propertyId, RegionId = regionId, ZoneId = zoneId,
                From = from, To = to, Q = q,
                Lookups = await OpsScopeLookups.LoadAsync(_db, orgId)
            };

            var client = ClientQuery(orgId).AsNoTracking();
            var guard = GuardQuery(orgId).AsNoTracking();

            vm.OpenClient = await client.CountAsync(c => c.Status != "Resolved" && c.Status != "Closed");
            vm.InProgressClient = await client.CountAsync(c => c.Status == "In progress");
            vm.OpenGuard = await guard.CountAsync(o => o.Status != "Resolved");

            if (siteId is int s) { client = client.Where(c => c.SiteId == s); guard = guard.Where(o => o.SiteId == s); }
            if (propertyId is int p) { client = client.Where(c => c.Site!.PropertyId == p); guard = guard.Where(o => o.Site!.PropertyId == p); }
            if (zoneId is int z) { client = client.Where(c => c.Site!.ZoneId == z); guard = guard.Where(o => o.Site!.ZoneId == z); }
            if (regionId is int r) { client = client.Where(c => c.Site!.Zone != null && c.Site.Zone.RegionId == r); guard = guard.Where(o => o.Site!.Zone != null && o.Site.Zone.RegionId == r); }
            if (from is DateTime f)
            {
                var fu = PatrolService.FromEat(f.Date);
                client = client.Where(c => c.CreatedAt >= fu); guard = guard.Where(o => o.Timestamp >= fu);
            }
            if (to is DateTime t)
            {
                var tu = PatrolService.FromEat(t.Date.AddDays(1));
                client = client.Where(c => c.CreatedAt < tu); guard = guard.Where(o => o.Timestamp < tu);
            }
            if (!string.IsNullOrWhiteSpace(q))
            {
                var term = q.Trim();
                client = client.Where(c => c.Subject.Contains(term) || c.Description.Contains(term) || c.ClientUserId.Contains(term) || (c.Site != null && c.Site.Name.Contains(term)));
                guard = guard.Where(o => o.Description.Contains(term) || o.GuardId.Contains(term) || o.IncidentType.Contains(term) || (o.Site != null && o.Site.Name.Contains(term)));
            }
            if (status == "Unresolved")
            {
                client = client.Where(c => c.Status != "Resolved" && c.Status != "Closed");
                guard = guard.Where(o => o.Status != "Resolved");
            }
            else if (!string.IsNullOrEmpty(status))
            {
                client = client.Where(c => c.Status == status);
                guard = guard.Where(o => o.Status == status);
            }

            var rows = new List<OpsComplaintRow>();
            if (source != "guard")
            {
                foreach (var c in await client.OrderByDescending(c => c.CreatedAt).Take(300).ToListAsync())
                    rows.Add(new OpsComplaintRow
                    {
                        Source = "client", Id = c.Id, CreatedUtc = c.CreatedAt, Subject = c.Subject, Description = c.Description,
                        Status = c.Status, Site = c.Site, Reporter = c.ClientUserId, Href = "/Ops/Complaints/" + c.Id
                    });
            }
            if (source != "client")
            {
                foreach (var o in await guard.OrderByDescending(o => o.Timestamp).Take(300).ToListAsync())
                    rows.Add(new OpsComplaintRow
                    {
                        Source = "guard", Id = o.Id, CreatedUtc = o.Timestamp, Subject = o.IncidentType, Description = o.Description,
                        Status = o.Status, Site = o.Site, Reporter = o.GuardId, Href = "/Ops/Incidents/" + o.Id
                    });
            }
            vm.Rows = rows.OrderByDescending(x => x.CreatedUtc).Take(300).ToList();
            return View(vm);
        }

        // ---- client complaint detail + workflow ----------------------------------------

        private Task<ClientComplaints?> FindAsync(int id) => ClientQuery(OrgId).FirstOrDefaultAsync(c => c.Id == id);

        [HttpGet("Complaints/{id:int}")]
        public async Task<IActionResult> Detail(int id)
        {
            var c = await FindAsync(id);
            if (c == null) return NotFound();
            var orgId = OrgId;
            var key = (c.ClientUserId ?? "").Trim().ToLower();
            var client = string.IsNullOrEmpty(key) ? null : await _db.Users.AsNoTracking()
                .FirstOrDefaultAsync(u => u.OrganizationId == orgId && u.Role == "Client"
                    && ((u.Username != null && u.Username.ToLower() == key) || (u.Email != null && u.Email.ToLower() == key)));
            if (client == null && c.Site != null && c.Site.ClientUserId > 0)
                client = await _db.Users.AsNoTracking().FirstOrDefaultAsync(u => u.Id == c.Site.ClientUserId && u.OrganizationId == orgId);
            var tag = Tag(id);
            var history = await _db.AuditLogs.AsNoTracking()
                .Where(a => a.Category == AuditCategory && a.Detail.StartsWith(tag))
                .OrderBy(a => a.Timestamp).ToListAsync();
            return View(new OpsComplaintDetailVm { Complaint = c, Client = client, History = history });
        }

        /// <summary>Guard complaints live in the Digital OB; send them to the Ops incident page (org-checked).</summary>
        [HttpGet("Complaints/Guard/{id:int}")]
        public async Task<IActionResult> Guard(int id)
        {
            var ok = await GuardQuery(OrgId).AnyAsync(o => o.Id == id);
            if (!ok) return NotFound();
            return Redirect("/Ops/Incidents/" + id);
        }

        [HttpPost("Complaints/{id:int}/Status")]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> SetStatus(int id, string? status, string? note)
        {
            var c = await FindAsync(id);
            if (c == null) return NotFound();
            var target = ClientStatuses.FirstOrDefault(s => string.Equals(s, status?.Trim(), StringComparison.OrdinalIgnoreCase));
            if (target == null)
            {
                TempData["Error"] = "Pick a valid status: Open, In progress, Resolved or Closed.";
                return RedirectToAction(nameof(Detail), new { id });
            }
            if (string.Equals(c.Status, target, StringComparison.OrdinalIgnoreCase))
            {
                TempData["Error"] = $"Complaint #{id} is already {target}.";
                return RedirectToAction(nameof(Detail), new { id });
            }
            var cleanNote = string.IsNullOrWhiteSpace(note) ? null : note.Trim();
            if (cleanNote != null && cleanNote.Length > 1000) cleanNote = cleanNote[..1000];
            if (target == "Resolved" && cleanNote == null)
            {
                TempData["Error"] = "Add a resolution note to mark the complaint resolved.";
                return RedirectToAction(nameof(Detail), new { id });
            }
            var old = c.Status;
            c.Status = target;
            await _db.SaveChangesAsync();
            await OpsSupport.LogAuditAsync(_db, Actor, AuditCategory, "Client Complaint Status Changed",
                $"{Tag(id)} {old} -> {target} at {c.Site?.Name ?? "site"} (\"{c.Subject}\")" + (cleanNote == null ? "" : ". Note: " + cleanNote));
            TempData["Success"] = $"Complaint #{id} moved from {old} to {target}.";
            return RedirectToAction(nameof(Detail), new { id });
        }

        [HttpPost("Complaints/{id:int}/Note")]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> AddNote(int id, string? note)
        {
            var c = await FindAsync(id);
            if (c == null) return NotFound();
            if (string.IsNullOrWhiteSpace(note))
            {
                TempData["Error"] = "Write a note first.";
                return RedirectToAction(nameof(Detail), new { id });
            }
            var clean = note.Trim();
            if (clean.Length > 1000) clean = clean[..1000];
            await OpsSupport.LogAuditAsync(_db, Actor, AuditCategory, "Client Complaint Note Added", $"{Tag(id)} ({c.Status}) Note: {clean}");
            TempData["Success"] = $"Note added to complaint #{id}.";
            return RedirectToAction(nameof(Detail), new { id });
        }
    }
}
