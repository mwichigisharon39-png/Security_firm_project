using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Security_firm_project.Data;
using Security_firm_project.Models;
using Security_firm_project.Services;

namespace Security_firm_project.Controllers
{
    /// <summary>Ops: move a site manager to another supervisor (only supervisors who cover the manager's properties).</summary>
    [Authorize(Roles = "OpsAdmin")]
    [Route("Ops/SiteManagers")]
    public class OpsSiteManagersController : Controller
    {
        private readonly Security_firm_projectContext _db;
        public OpsSiteManagersController(Security_firm_projectContext db) => _db = db;

        [HttpPost("{id:int}/Move")]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Move(int id, int targetSupervisorId)
        {
            const string back = "/Ops/Users?tab=supervisors";
            var orgId = OpsAccess.OrgId(User);
            var m = await _db.Users.IgnoreQueryFilters().FirstOrDefaultAsync(u => u.Id == id && u.OrganizationId == orgId);
            var info = m == null ? null : await SiteManagers.LoadAsync(_db, m.Id);
            if (m == null || info == null || info.Removed) { TempData["Error"] = "Site manager not found."; return Redirect(back); }
            var target = await _db.Users.IgnoreQueryFilters().FirstOrDefaultAsync(u => u.Id == targetSupervisorId && u.OrganizationId == orgId
                && u.Role == "Supervisor" && !u.IsDisabled);
            if (target == null || target.Id == m.Id || await SiteManagers.IsSiteManagerAsync(_db, target.Id))
            { TempData["Error"] = "Pick an active supervisor."; return Redirect(back); }
            var covered = (await SiteManagers.SupervisorPropertiesAsync(_db, target)).ToDictionary(p => p.Id, p => p.Name);
            var current = await SiteManagers.LinkedPropertyIdsAsync(_db, m.Id);
            var keep = current.Where(covered.ContainsKey).ToList();
            if (keep.Count == 0) { TempData["Error"] = $"{SiteManagers.Display(target)} does not cover any of this site manager's properties."; return Redirect(back); }
            var oldSupId = m.ReportsToUserId;
            var oldSup = oldSupId is int os ? await _db.Users.IgnoreQueryFilters().FirstOrDefaultAsync(u => u.Id == os) : null;
            var (_, removed) = await SiteManagers.SetPropertiesAsync(_db, m, keep);
            var removedNames = await _db.Properties.IgnoreQueryFilters().Where(p => removed.Contains(p.Id)).Select(p => p.Name).ToListAsync();
            m.ReportsToUserId = target.Id;
            // Actions the new supervisor cannot do are dropped.
            var offered = await SiteManagers.OfferedActionsAsync(_db, target.Id);
            await SiteManagers.SetActionsAsync(_db, m.Id, info.Keys, offered);
            var actor = OpsAccess.Actor(User);
            SiteManagers.Audit(_db, m, actor, "Site manager moved",
                $"Site manager {SiteManagers.Display(m)} moved from {(oldSup == null ? "no supervisor" : SiteManagers.Display(oldSup))} to {SiteManagers.Display(target)}"
                + (removedNames.Count > 0 ? $"; removed {string.Join(", ", removedNames)} (not covered by the new supervisor)" : ""));
            _db.UserNotifications.Add(new UserNotification
            {
                OrganizationId = orgId, UserId = target.Id, Type = SiteManagers.AlertType, Link = "/Supervisor/Managers",
                Message = $"Operations moved site manager {SiteManagers.Display(m)} to you."
            });
            if (oldSup != null && oldSup.Id != target.Id)
                _db.UserNotifications.Add(new UserNotification
                {
                    OrganizationId = orgId, UserId = oldSup.Id, Type = SiteManagers.AlertType, Link = "/Supervisor/Managers",
                    Message = $"Operations moved your site manager {SiteManagers.Display(m)} to {SiteManagers.Display(target)}."
                });
            await _db.SaveChangesAsync();
            TempData["Success"] = $"{SiteManagers.Display(m)} now reports to {SiteManagers.Display(target)}."
                + (removedNames.Count > 0 ? $" Removed: {string.Join(", ", removedNames)}." : "");
            return Redirect(back);
        }
    }
}
