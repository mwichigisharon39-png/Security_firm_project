using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.AspNetCore.Mvc.Rendering;
using Microsoft.EntityFrameworkCore;
using Security_firm_project.Data;
using Security_firm_project.Models;
using System.Security.Claims;

namespace Security_firm_project.Pages.Client
{
    [Authorize(Roles = "Client,Admin")]
    public class DashboardModel : PageModel
    {
        private readonly Security_firm_projectContext _context;

        public DashboardModel(Security_firm_projectContext context)
        {
            _context = context;
        }

        // ── Complaint form ──────────────────────────────────────────
        [BindProperty] public ClientComplaints ComplaintForm { get; set; } = default!;

        public SelectList SiteList { get; set; } = default!;

        // ── Assigned site (auto-picked) ─────────────────────────────
        public int?    AssignedSiteId   { get; set; }
        public string? AssignedSiteName { get; set; }

        // ── Display data ────────────────────────────────────────────
        public List<Site>             Sites            { get; set; } = new();
        public List<Attendance>       ActiveGuards     { get; set; } = new();
        public List<ClientComplaints> MyComplaints     { get; set; } = new();
        public List<SiteChangeRequest> MySiteChangeRequests { get; set; } = new();
        public bool SiteChangeAwaitingSelection => MySiteChangeRequests.Any(r => r.Status == "Approved");

        // ── Feedback ────────────────────────────────────────────────
        [TempData] public string  StatusMessage { get; set; } = string.Empty;
        [TempData] public bool    IsSuccess     { get; set; }

        public string ClientUserId => User.FindFirstValue(ClaimTypes.Name) ?? "Unknown";

        public async Task OnGetAsync()
        {
            await LoadDataAsync();
        }

        // POST: Submit complaint (main form OR alternate-site form)
        public async Task<IActionResult> OnPostComplaintAsync()
        {
            await LoadDataAsync();

            if (ComplaintForm == null)
            {
                IsSuccess = false;
                StatusMessage = "Invalid complaint submission.";
                return Page();
            }

            // Site change requests have their own page (/Client/SiteChange). Complaints are only for the client's own site(s).
            ComplaintForm.SiteChangeReason = null;
            if ((!ComplaintForm.SiteId.HasValue || ComplaintForm.SiteId <= 0) && AssignedSiteId.HasValue)
                ComplaintForm.SiteId = AssignedSiteId.Value;
            if (!ComplaintForm.SiteId.HasValue || !Sites.Any(s => s.Id == ComplaintForm.SiteId.Value))
            {
                IsSuccess = false;
                StatusMessage = "You can only file complaints for your own site(s).";
                return Page();
            }

            if (string.IsNullOrWhiteSpace(ComplaintForm.Subject) || string.IsNullOrWhiteSpace(ComplaintForm.Description))
            {
                IsSuccess = false;
                StatusMessage = "Subject and description are required.";
                return Page();
            }

            ComplaintForm.ClientUserId = ClientUserId;
            ComplaintForm.CreatedAt    = DateTime.UtcNow;
            ComplaintForm.Status       = "Open";

            _context.ClientComplaints.Add(ComplaintForm);
            await _context.SaveChangesAsync();

            IsSuccess     = true;
            StatusMessage = "Your complaint has been submitted and is under review.";
            return RedirectToPage();
        }

        private async Task LoadDataAsync()
        {
            // ── Resolve client user first ─────────────────────────────
            var cId    = ClientUserId.ToLower();
            var cEmail = cId.Contains("@") ? cId : cId + "@security.com";

            var clientUser = await _context.Users.FirstOrDefaultAsync(u =>
                u.Role == "Client" && (
                    (u.Username != null && u.Username.ToLower() == cId) ||
                    (u.Email    != null && u.Email.ToLower()    == cId) ||
                    (u.Email    != null && u.Email.ToLower()    == cEmail)
                )
            );

            string? assignedSiteName = clientUser?.AssignedSite;

            // Fallback to in-memory store if not in DB
            if (string.IsNullOrWhiteSpace(assignedSiteName))
            {
                if (Security_firm_project.Controllers.AccountController.Users.TryGetValue(ClientUserId, out var memUser) && !string.IsNullOrWhiteSpace(memUser.AssignedSite))
                {
                    assignedSiteName = memUser.AssignedSite;
                }
                else if (Security_firm_project.Controllers.AccountController.Users.TryGetValue(cEmail, out var memUser2) && !string.IsNullOrWhiteSpace(memUser2.AssignedSite))
                {
                    assignedSiteName = memUser2.AssignedSite;
                }
                else if (Security_firm_project.Services.AccountData.Users.TryGetValue(ClientUserId, out var dataUser) && !string.IsNullOrWhiteSpace(dataUser.AssignedSite))
                {
                    assignedSiteName = dataUser.AssignedSite;
                }
                else if (Security_firm_project.Services.AccountData.Users.TryGetValue(cEmail, out var dataUser2) && !string.IsNullOrWhiteSpace(dataUser2.AssignedSite))
                {
                    assignedSiteName = dataUser2.AssignedSite;
                }
            }

            // Show ONLY this client's sites (by ClientUserId and/or AssignedSite name).
            // Never dump Site.ToListAsync() for every client.
            var clientPk = clientUser?.Id ?? -1;
            var allTenantSites = await _context.Site.ToListAsync();
            Sites = allTenantSites.Where(s =>
                    (clientPk > 0 && s.ClientUserId == clientPk) ||
                    (!string.IsNullOrWhiteSpace(assignedSiteName) &&
                     string.Equals(s.Name, assignedSiteName, StringComparison.OrdinalIgnoreCase))
                ).ToList();

            // If nothing linked yet but AssignedSite is set, still show that one site from tenant list.
            if (!Sites.Any() && !string.IsNullOrWhiteSpace(assignedSiteName))
            {
                var match = allTenantSites.FirstOrDefault(s =>
                    string.Equals(s.Name, assignedSiteName, StringComparison.OrdinalIgnoreCase));
                if (match != null) Sites = new List<Site> { match };
            }

            if (!string.IsNullOrWhiteSpace(assignedSiteName))
            {
                var matchedSite = Sites.FirstOrDefault(s =>
                    string.Equals(s.Name, assignedSiteName, StringComparison.OrdinalIgnoreCase));

                if (matchedSite != null)
                {
                    AssignedSiteId   = matchedSite.Id;
                    AssignedSiteName = matchedSite.Name;

                    // Backfill ClientUserId so future queries scope correctly.
                    if (clientPk > 0 && matchedSite.ClientUserId != clientPk)
                    {
                        matchedSite.ClientUserId = clientPk;
                        try { await _context.SaveChangesAsync(); } catch { }
                    }
                }
            }

            // Site picker for optional site-change: still limited to this client's sites.
            SiteList = new SelectList(Sites, "Id", "Name", AssignedSiteId);

            var siteIds = Sites.Select(s => s.Id).ToList();

            ActiveGuards = await _context.Attendance
                .Include(a => a.Site)
                .Where(a => a.Timestamp.Date == DateTime.Today && a.IsWithinGeofence
                            && a.SiteId.HasValue && siteIds.Contains(a.SiteId.Value))
                .OrderByDescending(a => a.Timestamp)
                .Take(20)
                .ToListAsync();

            MyComplaints = await _context.ClientComplaints
                .Include(c => c.Site)
                .Where(c => c.ClientUserId == ClientUserId)
                .OrderByDescending(c => c.CreatedAt)
                .ToListAsync();
            // Only complaints for the client's own site(s) (or with no site).
            MyComplaints = MyComplaints.Where(c => c.SiteId == null || siteIds.Contains(c.SiteId.Value)).ToList();

            MySiteChangeRequests = await _context.SiteChangeRequests
                .Include(r => r.FromSite).Include(r => r.ToSite)
                .Where(r => r.ClientUserId == ClientUserId)
                .OrderByDescending(r => r.CreatedAt)
                .Take(10)
                .ToListAsync();
        }
    }
}
