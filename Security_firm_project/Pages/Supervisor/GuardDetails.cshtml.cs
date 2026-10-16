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
    /// <summary>
    /// Read-only guard details + next of kin for supervisors. Limited to guards in the supervisor's
    /// organization who are assigned to, or currently checked in at, one of the supervisor's sites.
    /// </summary>
    [Authorize(Roles = "Supervisor")]
    public class GuardDetailsModel : PageModel
    {
        private readonly Security_firm_projectContext _db;
        public GuardDetailsModel(Security_firm_projectContext db) { _db = db; }

        public User? Guard { get; set; }
        public GuardNextOfKin? NextOfKin { get; set; }

        private string Me => User.FindFirstValue(ClaimTypes.Name) ?? User.Identity?.Name ?? "";

        public async Task<IActionResult> OnGetAsync(string? guard)
        {
            var key = (guard ?? "").Trim().ToLower();
            var (sup, sites) = await IncidentAssignment.SupervisorScopeAsync(_db, Me);
            if (sup?.OrganizationId == null || key.Length == 0 || sites.Count == 0) return NotFound();

            var local = key.Contains('@') ? key.Split('@')[0] : key;
            var g = await _db.Users.FirstOrDefaultAsync(u => u.Role == "Guard" && u.OrganizationId == sup.OrganizationId &&
                ((u.Username != null && (u.Username.ToLower() == key || u.Username.ToLower() == local)) ||
                 (u.Email != null && u.Email.ToLower() == key)));
            if (g == null) return NotFound();

            var siteNames = sites.Select(s => s.Name.ToLower()).ToList();
            var siteIds = sites.Select(s => s.Id).ToList();
            var ids = new[] { g.Username?.ToLower(), g.Email?.ToLower(), GuardIdentity.CanonicalId(g)?.ToLower() }
                .Where(x => !string.IsNullOrEmpty(x)).Select(x => x!).ToList();
            var assignedHere = g.AssignedSite != null && siteNames.Contains(g.AssignedSite.Trim().ToLower());
            var onSiteHere = !assignedHere && await _db.Attendance.AnyAsync(a => a.SiteId != null && siteIds.Contains(a.SiteId.Value)
                                 && a.CheckOutTimestamp == null && ids.Contains(a.GuardId.ToLower()));
            if (!assignedHere && !onSiteHere) return NotFound();

            Guard = g;
            NextOfKin = await _db.GuardNextOfKin.FirstOrDefaultAsync(k => k.UserId == g.Id);
            return Page();
        }
    }
}