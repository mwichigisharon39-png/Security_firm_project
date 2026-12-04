using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Security_firm_project.Data;
using Security_firm_project.Models;
using Security_firm_project.Services;

namespace Security_firm_project.Controllers
{
    /// <summary>
    /// NAN-47: ticked-only zone cover for supervisors.
    /// - ZoneProperties: the pre-ticked property list shown when a zone, cluster or region is picked (Ops and Admin pages).
    /// - AssignZone / RemoveZone: Ops gives or takes a zone, cluster or region from an existing supervisor.
    /// - NewProperty: the Ops prompt when a property arrives in a zone that supervisors hold (tick who gets it, or Nobody).
    /// </summary>
    [Authorize(Roles = "OpsAdmin,Admin,Office")]
    [Route("Ops/Coverage")]
    public class OpsCoverageController : Controller
    {
        private readonly Security_firm_projectContext _db;
        public OpsCoverageController(Security_firm_projectContext db) => _db = db;

        private int OrgId => OpsAccess.OrgId(User);
        private string Actor => OpsAccess.Actor(User);

        public override void OnActionExecuting(Microsoft.AspNetCore.Mvc.Filters.ActionExecutingContext context)
        {
            // Same layout values as the other Ops pages.
            ViewBag.OpsOrgName = OpsAccess.OrgName(User);
            ViewBag.OpsUserName = Actor;
            ViewBag.OpsRole = "Operations Admin";
            ViewBag.OpsNav = "supervisors";
            base.OnActionExecuting(context);
        }

        private static IActionResult Back(Controller c, string? returnUrl, string fallback) =>
            !string.IsNullOrEmpty(returnUrl) && c.Url.IsLocalUrl(returnUrl) ? c.LocalRedirect(returnUrl) : c.Redirect(fallback);

        private Task<User?> OrgSupervisorAsync(int id) =>
            _db.Users.FirstOrDefaultAsync(u => u.Id == id && u.Role == "Supervisor" && u.OrganizationId == OrgId && u.ReportsToUserId == null);

        /// <summary>Properties inside the chosen zones / regions (clusters included), for the tick list with its live count.</summary>
        [HttpGet("ZoneProperties")]
        public async Task<IActionResult> ZoneProperties([FromQuery] List<int>? zoneIds, [FromQuery] List<int>? regionIds, int? supervisorId)
        {
            var orgId = OrgId;
            if (orgId <= 0) return Json(Array.Empty<object>());
            if (supervisorId is int sid && await OrgSupervisorAsync(sid) == null) supervisorId = null;
            var list = await ZoneCoverage.PropertiesForTicksAsync(_db, orgId, zoneIds, regionIds, supervisorId);
            return Json(list.Select(t => new { id = t.Id, name = t.Name, group = t.Group, linked = t.AlreadyLinked }));
        }

        /// <summary>Ops gives an existing supervisor a zone, cluster or region; only the ticked properties are linked.</summary>
        [Authorize(Roles = "OpsAdmin")]
        [HttpPost("AssignZone")]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> AssignZone(int supervisorUserId, List<int>? zoneIds, List<int>? regionIds, List<int>? tickedPropertyIds, bool zoneTicksConfirmed = false, string? returnUrl = null)
        {
            const string fallback = "/Ops/Supervisors";
            var sup = await OrgSupervisorAsync(supervisorUserId);
            if (sup == null) { TempData["Error"] = "Supervisor not found."; return Back(this, returnUrl, fallback); }
            if ((zoneIds?.Count ?? 0) + (regionIds?.Count ?? 0) == 0) { TempData["Error"] = "Pick a zone, cluster or region."; return Back(this, returnUrl, fallback); }
            var (linked, offered) = await ZoneCoverage.ApplyTickedAsync(_db, sup, zoneIds, regionIds, zoneTicksConfirmed ? (tickedPropertyIds ?? new List<int>()) : null, Actor);
            var names = await _db.Zones.Where(z => zoneIds != null && zoneIds.Contains(z.Id) && z.OrganizationId == OrgId).Select(z => z.Name)
                .Concat(_db.Regions.Where(r => regionIds != null && regionIds.Contains(r.Id) && r.OrganizationId == OrgId).Select(r => r.Name + " region")).ToListAsync();
            SupervisorManagement.Audit(_db, sup, Actor, "Zone given to supervisor",
                $"{ZoneCoverage.Display(sup)} given {string.Join(", ", names)}: {linked} of {offered} properties ticked");
            await _db.SaveChangesAsync();
            TempData["Success"] = $"{ZoneCoverage.Display(sup)} now has {string.Join(", ", names)} ({linked} of {offered} properties ticked).";
            return Back(this, returnUrl, fallback);
        }

        /// <summary>Ops takes a zone (or region) away from a supervisor: the row and that area's property links go.</summary>
        [Authorize(Roles = "OpsAdmin")]
        [HttpPost("RemoveZone")]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> RemoveZone(int supervisorUserId, int? zoneId, int? regionId, string? returnUrl = null)
        {
            const string fallback = "/Ops/Supervisors";
            var sup = await OrgSupervisorAsync(supervisorUserId);
            if (sup == null) { TempData["Error"] = "Supervisor not found."; return Back(this, returnUrl, fallback); }
            int removed; string what;
            if (zoneId is int zid && await _db.Zones.AnyAsync(z => z.Id == zid && z.OrganizationId == OrgId))
            {
                removed = await ZoneCoverage.RemoveZoneAsync(_db, sup, zid, Actor);
                what = await _db.Zones.Where(z => z.Id == zid).Select(z => z.Name).FirstAsync();
            }
            else if (regionId is int rid && await _db.Regions.AnyAsync(r => r.Id == rid && r.OrganizationId == OrgId))
            {
                removed = await ZoneCoverage.RemoveRegionAsync(_db, sup, rid, Actor);
                what = (await _db.Regions.Where(r => r.Id == rid).Select(r => r.Name).FirstAsync()) + " region";
            }
            else { TempData["Error"] = "Zone or region not found."; return Back(this, returnUrl, fallback); }
            SupervisorManagement.Audit(_db, sup, Actor, "Zone taken from supervisor", $"{ZoneCoverage.Display(sup)} no longer has {what} ({removed} properties removed)");
            await _db.SaveChangesAsync();
            TempData["Success"] = $"{ZoneCoverage.Display(sup)} no longer has {what}; {removed} of its properties were removed from them.";
            return Back(this, returnUrl, fallback);
        }

        public sealed class NewPropertyVm
        {
            public Property Property { get; set; } = null!;
            public string ZoneName { get; set; } = "";
            /// <summary>Zone or region supervisors not linked yet (pre-ticked).</summary>
            public List<(User User, string Via)> Waiting { get; set; } = new();
            /// <summary>Supervisors already linked to the property.</summary>
            public List<(User User, string? Via)> Already { get; set; } = new();
        }

        /// <summary>The Ops prompt for a property that arrived in a zone with zone supervisors.</summary>
        [Authorize(Roles = "OpsAdmin")]
        [HttpGet("NewProperty/{id:int}")]
        public async Task<IActionResult> NewProperty(int id)
        {
            var p = await _db.Properties.Include(x => x.Zone).ThenInclude(z => z!.ParentZone).FirstOrDefaultAsync(x => x.Id == id && x.OrganizationId == OrgId);
            if (p == null) return NotFound();
            var vm = new NewPropertyVm { Property = p, ZoneName = p.Zone == null ? "" : (p.Zone.ParentZone != null ? $"{p.Zone.ParentZone.Name} › {p.Zone.Name}" : p.Zone.Name) };
            int? zoneId = p.ZoneId, parentId = p.Zone?.ParentZoneId;
            var heldZones = await _db.SupervisorZones.Where(x => zoneId != null && (x.ZoneId == zoneId || x.ZoneId == parentId))
                .Select(x => new { x.UserId, x.Zone.Name }).ToListAsync();
            foreach (var u in await ZoneCoverage.ZoneHoldersWithoutLinkAsync(_db, p))
            {
                var z = heldZones.FirstOrDefault(x => x.UserId == u.Id);
                vm.Waiting.Add((u, z != null ? $"holds {z.Name} zone" : "holds the region"));
            }
            vm.Already = (await ZoneCoverage.SupervisorsByPropertyAsync(_db, new[] { p.Id }))[p.Id];
            return View(vm);
        }

        /// <summary>Ops answers the prompt: the ticked zone supervisors are linked and alerted; "Nobody" links no one.</summary>
        [Authorize(Roles = "OpsAdmin")]
        [HttpPost("NewProperty/{id:int}")]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> NewPropertyPost(int id, List<int>? supervisorIds, bool nobody = false)
        {
            var p = await _db.Properties.FirstOrDefaultAsync(x => x.Id == id && x.OrganizationId == OrgId);
            if (p == null) return NotFound();
            var allowed = (await ZoneCoverage.ZoneHoldersWithoutLinkAsync(_db, p)).ToDictionary(u => u.Id);
            var chosen = nobody ? new List<User>() : (supervisorIds ?? new List<int>()).Distinct().Where(allowed.ContainsKey).Select(x => allowed[x]).ToList();
            foreach (var sup in chosen)
            {
                await SupervisorManagement.AllocateAsync(_db, sup, p, Actor);
                // Offer the supervisor "Give it to a site manager" (or keep it).
                _db.UserNotifications.Add(new UserNotification
                {
                    OrganizationId = p.OrganizationId, UserId = sup.Id, Type = ZoneCoverage.GivenType, CreatedAt = DateTime.UtcNow,
                    Link = ZoneCoverage.GiveLink(p.Id),
                    Message = EmergencyExitService.Trunc($"New property {p.Name} is now yours. Give it to a site manager, or keep it yourself.", 300)
                });
            }
            // The prompt is answered: clear it from the Ops bell.
            var link = ZoneCoverage.PromptLink(p.Id);
            foreach (var n in await _db.AdminNotifications.Where(n => n.Type == ZoneCoverage.PromptType && n.Link == link && n.ReadAt == null).ToListAsync())
            { n.ReadAt = DateTime.UtcNow; n.ReadBy = EmergencyExitService.Trunc(Actor, 120); }
            await OpsSupport.LogAuditAsync(_db, Actor, "Property", "New property zone supervisors chosen",
                chosen.Count == 0 ? $"{p.Name}: Nobody from the zone was given it" : $"{p.Name} given to {string.Join(", ", chosen.Select(ZoneCoverage.Display))}",
                organizationId: p.OrganizationId, propertyId: p.Id);
            await _db.SaveChangesAsync();
            TempData["Success"] = chosen.Count == 0 ? $"Nobody from the zone was given {p.Name}." : $"{p.Name} given to {string.Join(", ", chosen.Select(ZoneCoverage.Display))}. They have been told.";
            return Redirect("/Ops/Supervisors");
        }
    }
}
