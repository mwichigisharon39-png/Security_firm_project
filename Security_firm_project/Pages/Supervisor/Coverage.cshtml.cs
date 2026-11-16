using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;
using Security_firm_project.Data;
using Security_firm_project.Models;
using Security_firm_project.Services;
using System.Security.Claims;

namespace Security_firm_project.Pages.Supervisor
{
    /// <summary>
    /// Shift cover: per site, guards required this shift (Site.Day/NightGuardsRequired) vs guards on site now
    /// (open check-in at the site). When short, a supervisor (or admin) assigns another guard of the same site
    /// (User.AssignedSite) who is not checked in anywhere. No schema change: the cover is recorded as a
    /// Digital OB entry (Category "Guard Cover"), audited, and the cover / missing guard / admins are notified.
    /// </summary>
    [Authorize(Roles = "Supervisor,Admin")]
    public class CoverageModel : PageModel
    {
        public const string Category = "Guard Cover";
        private readonly Security_firm_projectContext _db;
        public CoverageModel(Security_firm_projectContext db) => _db = db;

        public sealed class GuardRow { public User User = null!; public string Id = ""; public string Name = ""; public Attendance? Open; }
        public sealed class SiteRow
        {
            public Site Site = null!; public int Required; public List<GuardRow> OnSite = new();
            public List<GuardRow> NotOnSite = new(); public List<GuardRow> Candidates = new(); public List<DigitalOB> Covers = new();
            public int Missing => Math.Max(0, Required - OnSite.Count);
        }

        public List<SiteRow> Rows { get; set; } = new();
        public ShiftResolver.CurrentShift? Shift { get; set; }
        [TempData] public string? StatusMessage { get; set; }
        [TempData] public bool IsSuccess { get; set; }

        public async Task OnGetAsync() => await LoadAsync(null);

                public async Task<IActionResult> OnPostAssignAsync(int siteId, int coverUserId, int? missingUserId, string? note, bool confirmCover)
        {
            if (!await SupervisorScope.CanSeeSiteAsync(_db, User, siteId)) return Forbid();
            // Reuse shared Guard Cover Digital OB + audit + notify; never changes AssignedSite.
            var (ok, msg) = await GuardCoverAssignment.AssignAsync(_db, User, siteId, coverUserId, missingUserId, note,
                allowCrossSite: false, confirmed: confirmCover);
            IsSuccess = ok;
            StatusMessage = msg;
            return RedirectToPage();
        }

        private async Task LoadAsync(int? onlySiteId)
        {
            var orgId = await ShiftResolver.ResolveOrgIdAsync(_db, User);
            Shift = await ShiftResolver.ResolveForOrgAsync(_db, orgId);
            var night = Shift.Name.Contains("night", StringComparison.OrdinalIgnoreCase);

            var sites = await (await SupervisorScope.ApplyAsync(_db, User, _db.Site.Where(s => s.OrganizationId == orgId)))
                .Where(s => onlySiteId == null || s.Id == onlySiteId).OrderBy(s => s.Name).ToListAsync();
            if (sites.Count == 0) return;
            var siteIds = sites.Select(s => s.Id).ToList();
            var names = sites.Select(s => s.Name.Trim().ToLower()).ToList();

            // Include every org guard so rostered cross-site covers appear in expected/missing math.
            var guards = await _db.Users.Where(u => u.Role == "Guard" && u.OrganizationId == orgId).ToListAsync();
            var open = await _db.Attendance.Where(a => a.CheckOutTimestamp == null).ToListAsync();
            var shiftStartUtc = DateTime.UtcNow.AddHours(-16);
            var covers = await _db.DigitalOB.Where(o => o.IncidentType == Category && siteIds.Contains(o.SiteId)
                && o.Timestamp >= shiftStartUtc && o.Shift == Shift.Name).OrderByDescending(o => o.Timestamp).ToListAsync();
            var coveringIds = covers.Select(c => c.GuardId.ToLower()).ToHashSet();

            GuardRow ToRow(User g)
            {
                var keys = EmergencyExitService.GuardKeys(g);
                return new GuardRow { User = g, Id = GuardIdentity.CanonicalId(g), Name = g.Username ?? g.Email ?? GuardIdentity.CanonicalId(g),
                    Open = open.Where(a => keys.Contains(a.GuardId.ToLower())).OrderByDescending(a => a.Timestamp).FirstOrDefault() };
            }
            var all = guards.Select(ToRow).ToList();

            foreach (var s in sites)
            {
                var expected = await ShiftRoster.ExpectedGuardsAsync(_db, s, KenyaTime.Today(), Shift?.Name ?? (night ? "Night" : "Day"));
                var expectedIds = expected.Select(e => e.Id).ToHashSet();
                var mine = expectedIds.Count > 0
                    ? all.Where(g => expectedIds.Contains(g.User.Id)).ToList()
                    : all.Where(g => string.Equals((g.User.AssignedSite ?? "").Trim(), s.Name.Trim(), StringComparison.OrdinalIgnoreCase)).ToList();
                var row = new SiteRow { Site = s, Required = night ? s.NightGuardsRequired : s.DayGuardsRequired };
                // On site = anyone with an open check-in at this site (includes covers from this site).
                var onSiteIds = open.Where(a => a.SiteId == s.Id).Select(a => a.GuardId.ToLower()).ToHashSet();
                row.OnSite = all.Where(g => g.Open?.SiteId == s.Id).ToList();
                foreach (var gid in onSiteIds.Where(id => row.OnSite.All(r => !EmergencyExitService.GuardKeys(r.User).Contains(id))))
                    row.OnSite.Add(new GuardRow { Id = gid, Name = gid, User = new User { Role = "Guard" } });
                row.NotOnSite = mine.Where(g => g.Open?.SiteId != s.Id).ToList();
                row.Candidates = mine.Where(g => g.Open == null && !coveringIds.Contains(g.Id.ToLower())).ToList();
                row.Covers = covers.Where(c => c.SiteId == s.Id).ToList();
                Rows.Add(row);
            }
        }
    }
}