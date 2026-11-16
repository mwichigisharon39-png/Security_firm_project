using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;
using Security_firm_project.Data;
using Security_firm_project.Services;
using Security_firm_project.Models;

namespace Security_firm_project.Pages.Admin
{
    /// <summary>
    /// Single admin Complaints view, split by source:
    /// Guard complaints = Digital OB entries with EntryType "Complaint" (logged by guards/supervisors);
    /// Client complaints = ClientComplaints rows submitted from the client portal.
    /// </summary>
    [Authorize(Roles = "Admin,Office")]
[HasPermission(PermissionKeys.ObView)]
    public class ComplaintsModel : PageModel
    {
        private readonly Security_firm_projectContext _db;
        public ComplaintsModel(Security_firm_projectContext db) { _db = db; }

        public static readonly string[] GuardStatuses = { "Open", "Assigned", "Resolved" };
        public static readonly string[] ClientStatuses = { "Open", "Resolved", "Closed" };

        /// <summary>guard or client.</summary>
        [BindProperty(SupportsGet = true)] public string Tab { get; set; } = "guard";
        /// <summary>Empty = all statuses; "Unresolved" = anything not Resolved/Closed.</summary>
        [BindProperty(SupportsGet = true)] public string? Status { get; set; }
        [BindProperty(SupportsGet = true)] public int? SiteId { get; set; }

        public List<DigitalOB> GuardComplaints { get; set; } = new();
        public List<ClientComplaints> ClientComplaints { get; set; } = new();
        public int GuardTotal { get; set; }
        public int GuardOpen { get; set; }
        public int ClientTotal { get; set; }
        public int ClientOpen { get; set; }
        public List<Site> Sites { get; set; } = new();
        public List<Zone> Zones { get; set; } = new();
        public List<Region> Regions { get; set; } = new();

        public async Task OnGetAsync()
        {
            Tab = Tab == "client" ? "client" : "guard";
            var org = _db.TenantOrganizationId;
            Sites = await _db.Site.Include(s => s.Zone).OrderBy(s => s.Name).ToListAsync();
            Zones = await _db.Zones.OrderBy(z => z.Name).ToListAsync();
            Regions = await _db.Regions.Where(r => r.IsActive).OrderBy(r => r.Name).ToListAsync();

            // DigitalOB is tenant-filtered via its Site; ClientComplaints has no filter, so scope by site org.
            var guard = _db.DigitalOB.Include(o => o.Site).Where(o => o.EntryType == "Complaint");
            var client = _db.ClientComplaints.Include(c => c.Site).Where(c => org == null || (c.Site != null && c.Site.OrganizationId == org));

            GuardTotal = await guard.CountAsync();
            GuardOpen = await guard.CountAsync(o => o.Status != "Resolved");
            ClientTotal = await client.CountAsync();
            ClientOpen = await client.CountAsync(c => c.Status != "Resolved" && c.Status != "Closed");

            if (Tab == "guard")
            {
                if (SiteId is int s) guard = guard.Where(o => o.SiteId == s);
                if (Status == "Unresolved") guard = guard.Where(o => o.Status != "Resolved");
                else if (!string.IsNullOrEmpty(Status)) guard = guard.Where(o => o.Status == Status);
                GuardComplaints = await guard.OrderByDescending(o => o.Timestamp).Take(300).ToListAsync();
            }
            else
            {
                if (SiteId is int s) client = client.Where(c => c.SiteId == s);
                if (Status == "Unresolved") client = client.Where(c => c.Status != "Resolved" && c.Status != "Closed");
                else if (!string.IsNullOrEmpty(Status)) client = client.Where(c => c.Status == Status);
                ClientComplaints = await client.OrderByDescending(c => c.CreatedAt).Take(300).ToListAsync();
            }
        }
    }
}
