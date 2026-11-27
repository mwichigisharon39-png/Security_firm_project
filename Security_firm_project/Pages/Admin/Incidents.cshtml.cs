using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;
using Security_firm_project.Data;
using Security_firm_project.Models;
using Security_firm_project.Services;

namespace Security_firm_project.Pages.Admin
{
    /// <summary>
    /// Single admin incidents list (replaces the admin Digital OB views and the admin Verify list).
    /// Tabs: Open, Awaiting verification, Resolved. All actions live on /Incidents/Detail.
    /// Only EntryType "Incident"; OB complaints are on /Admin/Complaints.
    /// </summary>
    [Authorize(Roles = "Admin,Office")]
[HasPermission(PermissionKeys.ObView)]
    public class IncidentsModel : PageModel
    {
        private readonly Security_firm_projectContext _db;
        private readonly IEmailSender _email;
        private readonly ILogger<IncidentsModel> _logger;
        public IncidentsModel(Security_firm_projectContext db, IEmailSender email, ILogger<IncidentsModel> logger)
        { _db = db; _email = email; _logger = logger; }

        [BindProperty(SupportsGet = true)] public string Tab { get; set; } = "open";
        [BindProperty(SupportsGet = true)] public string? Q { get; set; }
        [BindProperty(SupportsGet = true)] public string? Priority { get; set; }
        [BindProperty(SupportsGet = true)] public string? Guard { get; set; }
        [BindProperty(SupportsGet = true)] public int? PropertyId { get; set; }
        [BindProperty(SupportsGet = true)] public string? Category { get; set; }
        [BindProperty(SupportsGet = true)] public DateTime? From { get; set; }
        [BindProperty(SupportsGet = true)] public DateTime? To { get; set; }

        [TempData] public string StatusMessage { get; set; } = string.Empty;

        public List<DigitalOB> Items { get; set; } = new();
        public int OpenCount { get; set; }
        public int UrgentOpenCount { get; set; }
        public int AwaitingCount { get; set; }
        public int OverdueCount { get; set; }
        public int ResolvedCount { get; set; }
        public List<Property> Properties { get; set; } = new();
        public List<Zone> Zones { get; set; } = new();
        public List<Region> Regions { get; set; } = new();
        public List<string> Categories { get; set; } = new();
        public List<string> PriorityOptions { get; set; } = new();
        public bool MoreFiltersUsed => !string.IsNullOrEmpty(Guard) || PropertyId != null;
        public bool AnyFilterUsed => !string.IsNullOrEmpty(Q) || !string.IsNullOrEmpty(Priority) || !string.IsNullOrEmpty(Category) || From != null || To != null || MoreFiltersUsed;
        public const int MaxRows = 300;

        private static int Rank(string? p) => p?.ToLower() switch { "critical" => 0, "high" => 1, "medium" => 2, _ => 3 };

        public async Task OnGetAsync()
        {
            Tab = Tab is "awaiting" or "resolved" ? Tab : "open";
            var v = IncidentVerification.GetViewer(_db, User, HttpContext);
            await IncidentVerification.CheckOverdueAsync(_db, _email, _logger, v.OrgId);
            var orgId = v.OrgId;

            var all = ObPropertyLocation.WithPlace(_db.DigitalOB)
                .Where(o => o.Property != null && o.Property.OrganizationId == orgId && o.EntryType == "Incident");

            var now = DateTime.UtcNow;
            OpenCount = await all.CountAsync(o => o.Status != "Resolved");
            UrgentOpenCount = await all.CountAsync(o => o.Status != "Resolved" && (o.Priority == "Critical" || o.Priority == "High"));
            AwaitingCount = await all.CountAsync(o => o.Status == "Resolved" && o.VerificationStatus == IncidentVerification.Pending);
            OverdueCount = await all.CountAsync(o => o.Status == "Resolved" && o.VerificationStatus == IncidentVerification.Pending && o.FollowUpDueAt != null && o.FollowUpDueAt < now);
            ResolvedCount = await all.CountAsync(o => o.Status == "Resolved" && (o.VerificationStatus == null || o.VerificationStatus != IncidentVerification.Pending));

            Properties = await _db.Properties.Include(s => s.Zone).Where(s => s.OrganizationId == orgId).OrderBy(s => s.Name).ToListAsync();
            Zones = await _db.Zones.Where(z => z.OrganizationId == orgId).OrderBy(z => z.Name).ToListAsync();
            Regions = await _db.Regions.Where(r => r.OrganizationId == orgId && r.IsActive).OrderBy(r => r.Name).ToListAsync();
            Categories = await all.Select(o => o.IncidentType).Distinct().OrderBy(x => x).ToListAsync();
            PriorityOptions = (await all.Where(o => o.Priority != null && o.Priority != "").Select(o => o.Priority).Distinct().ToListAsync())
                .OrderBy(Rank).ThenBy(p => p).ToList();
            if (From is DateTime fd && To is DateTime td && fd.Date > td.Date) { From = td; To = fd; }

            var q = Tab switch
            {
                "awaiting" => all.Where(o => o.Status == "Resolved" && o.VerificationStatus == IncidentVerification.Pending),
                "resolved" => all.Where(o => o.Status == "Resolved" && (o.VerificationStatus == null || o.VerificationStatus != IncidentVerification.Pending)),
                _ => all.Where(o => o.Status != "Resolved")
            };
            if (!string.IsNullOrWhiteSpace(Q))
            {
                var term = Q.Trim().ToLower();
                q = q.Where(o => o.GuardId.ToLower().Contains(term) || o.IncidentType.ToLower().Contains(term)
                              || (o.Description != null && o.Description.ToLower().Contains(term)) || (o.Property != null && o.Property.Name.ToLower().Contains(term)));
            }
            if (!string.IsNullOrEmpty(Priority)) q = q.Where(o => o.Priority == Priority);
            if (!string.IsNullOrWhiteSpace(Guard)) { var g = Guard.Trim().ToLower(); q = q.Where(o => o.GuardId.ToLower().Contains(g)); }
            if (PropertyId is int sid) q = q.Where(o => o.PropertyId == sid);
            if (!string.IsNullOrEmpty(Category)) q = q.Where(o => o.IncidentType == Category);
            // Dates are EAT calendar days; Timestamp is UTC.
            if (From is DateTime f) { var fu = f.Date.AddHours(-3); q = q.Where(o => o.Timestamp >= fu); }
            if (To is DateTime t) { var tu = t.Date.AddDays(1).AddHours(-3); q = q.Where(o => o.Timestamp < tu); }

            var list = await q.OrderByDescending(o => o.Timestamp).Take(MaxRows).ToListAsync();
            Items = Tab switch
            {
                "open" => list.OrderBy(o => Rank(o.Priority)).ThenBy(o => o.Timestamp).ToList(),
                "awaiting" => list.OrderByDescending(IncidentVerification.IsOverdue).ThenBy(o => o.FollowUpDueAt ?? DateTime.MaxValue).ToList(),
                _ => list.OrderByDescending(o => IncidentSections.ResolvedTime(o) ?? o.Timestamp).ToList()
            };
        }

        /// <summary>Query string of the current filters for the given tab.</summary>
        public string TabLink(string tab)
        {
            var p = new List<string> { "tab=" + tab };
            void Add(string k, string? val) { if (!string.IsNullOrEmpty(val)) p.Add(k + "=" + Uri.EscapeDataString(val)); }
            Add("q", Q); Add("priority", Priority); Add("guard", Guard); Add("propertyId", PropertyId?.ToString()); Add("category", Category);
            Add("from", From?.ToString("yyyy-MM-dd")); Add("to", To?.ToString("yyyy-MM-dd"));
            return "/Admin/Incidents?" + string.Join("&", p);
        }
    }
}
