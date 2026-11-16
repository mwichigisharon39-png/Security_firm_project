using System.Globalization;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.EntityFrameworkCore;
using Security_firm_project.Data;
using Security_firm_project.Models;
using Security_firm_project.Services;

namespace Security_firm_project.Controllers
{
    public class OpsPatrolSiteRow
    {
        public Site Site { get; set; } = null!;
        public int Checkpoints { get; set; }
        public int ActiveRoutes { get; set; }
    }

    public class OpsPatrolRouteRow
    {
        public PatrolRoute Route { get; set; } = null!;
        public Site Site { get; set; } = null!;
        public int Points { get; set; }
        public PatrolRound? LastRound { get; set; }
    }

    public class OpsPatrolSetupVm
    {
        public OpsScopeLookups Lookups { get; set; } = new();
        public int? PropertyId { get; set; }
        public int? RegionId { get; set; }
        public int? ZoneId { get; set; }
        public int? SiteId { get; set; }
        /// <summary>"active", "off" or empty (all).</summary>
        public string? Show { get; set; }
        public List<OpsPatrolSiteRow> Sites { get; set; } = new();
        public List<OpsPatrolRouteRow> Routes { get; set; } = new();
        public int ActiveRoutes { get; set; }
        public int ActiveCheckpoints { get; set; }
        public int SitesWithoutRoute { get; set; }
        public int ProblemsToday { get; set; }

        // Selected site (setup panel)
        public Site? Site { get; set; }
        public List<PatrolCheckpoint> SiteCheckpoints { get; set; } = new();
        public List<PatrolRoute> SiteRoutes { get; set; } = new();
    }

    public class OpsPatrolHistoryVm
    {
        public OpsScopeLookups Lookups { get; set; } = new();
        public int? PropertyId { get; set; }
        public int? RegionId { get; set; }
        public int? ZoneId { get; set; }
        public int? SiteId { get; set; }
        public int? RouteId { get; set; }
        public string? Guard { get; set; }
        public string? Status { get; set; }
        public DateTime From { get; set; }
        public DateTime To { get; set; }
        public List<string> Guards { get; set; } = new();
        public List<PatrolRoute> RouteOptions { get; set; } = new();
        public List<PatrolRound> Rounds { get; set; } = new();
        public int Total { get; set; }
        public int Completed { get; set; }
        public int Late { get; set; }
        public int Missed { get; set; }
        public int Incomplete { get; set; }
        public int Open { get; set; }
        public bool Truncated { get; set; }
        public const int MaxRows = 500;
    }

    public class OpsPatrolRoundVm
    {
        public PatrolRound Round { get; set; } = null!;
        public Site? Site { get; set; }
        public User? GuardUser { get; set; }
        public List<PatrolCheckpoint> Points { get; set; } = new();
        public List<PatrolScan> Scans { get; set; } = new();
        public List<PatrolRound> SameDay { get; set; } = new();
    }

    public class OpsPatrolQrVm
    {
        public Site Site { get; set; } = null!;
        public List<(PatrolCheckpoint Cp, string Qr)> Items { get; set; } = new();
    }

    /// <summary>
    /// Ops portal patrols: route and checkpoint setup per site (port of staff /Patrol/Routes: same rules,
    /// QR tokens, schedule fields and delete/switch-off behaviour), patrol history with filters, and a
    /// drill-down into one round. Uses the existing patrol tables only. Org-scoped throughout.
    /// The "today" board stays in OpsController at /Ops/Patrols/Today.
    /// </summary>
    [Authorize(Roles = "OpsAdmin,PropertyAdmin")]
    [Route("Ops")]
    public class OpsPatrolsController : Controller
    {
        private readonly Security_firm_projectContext _db;
        public OpsPatrolsController(Security_firm_projectContext db) { _db = db; }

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
            ViewBag.OpsNav = "patrols";
            base.OnActionExecuting(context);
        }

        private Task Audit(string action, string detail, string status = "Success") =>
            OpsSupport.LogAuditAsync(_db, Actor, "Patrol", action, detail, status);

        private static IEnumerable<Site> FilterSites(IEnumerable<Site> sites, int? propertyId, int? regionId, int? zoneId, int? siteId)
        {
            if (propertyId is int p) sites = sites.Where(s => s.PropertyId == p);
            if (regionId is int r) sites = sites.Where(s => s.Zone?.RegionId == r);
            if (zoneId is int z) sites = sites.Where(s => s.ZoneId == z);
            if (siteId is int id) sites = sites.Where(s => s.Id == id);
            return sites;
        }

        private async Task<Site?> OrgSiteAsync(int siteId)
        {
            var orgId = OrgId;
            return await _db.Site.FirstOrDefaultAsync(s => s.Id == siteId && s.OrganizationId == orgId);
        }

        private IActionResult BackToSite(int siteId, string msg, bool ok = true, string anchor = "")
        {
            TempData[ok ? "Success" : "Error"] = msg;
            return Redirect($"/Ops/Patrols?siteId={siteId}{anchor}");
        }

        // ---- Setup -----------------------------------------------------------------------

        [HttpGet("Patrols")]
        public async Task<IActionResult> Index(int? propertyId, int? regionId, int? zoneId, int? siteId, string? show)
        {
            var orgId = OrgId;
            var vm = new OpsPatrolSetupVm
            {
                PropertyId = propertyId, RegionId = regionId, ZoneId = zoneId, SiteId = siteId, Show = show,
                Lookups = await OpsScopeLookups.LoadAsync(_db, orgId)
            };
            var sites = FilterSites(vm.Lookups.Sites, propertyId, regionId, zoneId, siteId).ToList();
            var siteIds = sites.Select(s => s.Id).ToList();

            var cpCounts = await _db.PatrolCheckpoints.AsNoTracking()
                .Where(c => c.OrganizationId == orgId && siteIds.Contains(c.SiteId) && c.IsActive)
                .GroupBy(c => c.SiteId).Select(g => new { g.Key, N = g.Count() }).ToDictionaryAsync(x => x.Key, x => x.N);
            var routes = await _db.PatrolRoutes.AsNoTracking().Include(r => r.Checkpoints)
                .Where(r => r.OrganizationId == orgId && siteIds.Contains(r.SiteId))
                .OrderBy(r => r.Name).ToListAsync();

            vm.Sites = sites.Select(s => new OpsPatrolSiteRow
            {
                Site = s,
                Checkpoints = cpCounts.GetValueOrDefault(s.Id),
                ActiveRoutes = routes.Count(r => r.SiteId == s.Id && r.IsActive)
            }).ToList();
            vm.ActiveRoutes = routes.Count(r => r.IsActive);
            vm.ActiveCheckpoints = cpCounts.Values.Sum();
            vm.SitesWithoutRoute = vm.Sites.Count(s => s.ActiveRoutes == 0);

            var fromUtc = OpsSupport.TodayUtcStartEat();
            var toUtc = OpsSupport.TodayUtcEndEat();
            vm.ProblemsToday = await _db.PatrolRounds.AsNoTracking()
                .CountAsync(r => r.OrganizationId == orgId && siteIds.Contains(r.SiteId)
                    && PatrolService.ProblemStatuses.Contains(r.Status)
                    && (r.StartedAt ?? r.ScheduledFor ?? r.FinishedAt) >= fromUtc
                    && (r.StartedAt ?? r.ScheduledFor ?? r.FinishedAt) < toUtc);

            IEnumerable<PatrolRoute> shown = routes;
            if (show == "active") shown = shown.Where(r => r.IsActive);
            else if (show == "off") shown = shown.Where(r => !r.IsActive);
            var shownList = shown.ToList();
            var routeIds = shownList.Select(r => r.Id).ToList();
            var lastIds = await _db.PatrolRounds.AsNoTracking()
                .Where(r => r.OrganizationId == orgId && r.PatrolRouteId != null && routeIds.Contains(r.PatrolRouteId.Value))
                .GroupBy(r => r.PatrolRouteId!.Value).Select(g => g.Max(r => r.Id)).ToListAsync();
            var lastRounds = await _db.PatrolRounds.AsNoTracking().Where(r => lastIds.Contains(r.Id))
                .ToDictionaryAsync(r => r.PatrolRouteId!.Value, r => r);
            var siteById = sites.ToDictionary(s => s.Id);
            vm.Routes = shownList.Where(r => siteById.ContainsKey(r.SiteId)).Select(r => new OpsPatrolRouteRow
            {
                Route = r, Site = siteById[r.SiteId], Points = r.Checkpoints.Count, LastRound = lastRounds.GetValueOrDefault(r.Id)
            }).OrderBy(x => x.Site.Name).ThenBy(x => x.Route.Name).ToList();

            if (siteId is int sid)
            {
                vm.Site = vm.Lookups.Sites.FirstOrDefault(s => s.Id == sid);
                if (vm.Site == null) return NotFound();
                vm.SiteCheckpoints = await _db.PatrolCheckpoints.AsNoTracking()
                    .Where(c => c.OrganizationId == orgId && c.SiteId == sid).OrderBy(c => c.SortOrder).ThenBy(c => c.Name).ToListAsync();
                vm.SiteRoutes = routes.Where(r => r.SiteId == sid).ToList();
            }
            return View(vm);
        }

        [HttpPost("Patrols/Checkpoints/Save")]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> SaveCheckpoint(int? id, int siteId, string? name, string? description, int sortOrder,
            string? latitude, string? longitude, int radiusMeters = 30, bool isActive = false)
        {
            var site = await OrgSiteAsync(siteId);
            if (site == null) return NotFound();
            name = (name ?? "").Trim();
            if (name.Length == 0) return BackToSite(siteId, "Checkpoint name is required.", false, "#checkpoints");
            double? lat = double.TryParse(latitude, NumberStyles.Float, CultureInfo.InvariantCulture, out var la) ? la : null;
            double? lng = double.TryParse(longitude, NumberStyles.Float, CultureInfo.InvariantCulture, out var lo) ? lo : null;
            if (lat.HasValue != lng.HasValue || (lat is double a && (a < -90 || a > 90)) || (lng is double b && (b < -180 || b > 180)))
                return BackToSite(siteId, "Enter both latitude and longitude (or leave both empty).", false, "#checkpoints");

            PatrolCheckpoint? cp;
            if (id.HasValue)
            {
                cp = await _db.PatrolCheckpoints.FirstOrDefaultAsync(c => c.Id == id && c.SiteId == siteId && c.OrganizationId == site.OrganizationId);
                if (cp == null) return NotFound();
            }
            else
            {
                cp = new PatrolCheckpoint { SiteId = site.Id, OrganizationId = site.OrganizationId ?? OrgId, Token = await PatrolService.UniqueTokenAsync(_db), IsActive = true };
                _db.PatrolCheckpoints.Add(cp);
            }
            cp.Name = EmergencyExitService.Trunc(name, 150);
            cp.Description = string.IsNullOrWhiteSpace(description) ? null : EmergencyExitService.Trunc(description.Trim(), 500);
            cp.SortOrder = sortOrder;
            cp.Latitude = lat; cp.Longitude = lng;
            cp.RadiusMeters = Math.Clamp(radiusMeters, 5, 1000);
            if (id.HasValue) cp.IsActive = isActive;
            await _db.SaveChangesAsync();
            await Audit(id.HasValue ? "Patrol Checkpoint Updated" : "Patrol Checkpoint Added", $"{cp.Name} at {site.Name} (#{cp.Id}).");
            return BackToSite(siteId, id.HasValue ? $"Checkpoint \"{cp.Name}\" saved." : $"Checkpoint \"{cp.Name}\" added. Print its QR code from the QR sheet.", true, "#checkpoints");
        }

        [HttpPost("Patrols/Checkpoints/{id:int}/Delete")]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> DeleteCheckpoint(int id)
        {
            var orgId = OrgId;
            var cp = await _db.PatrolCheckpoints.FirstOrDefaultAsync(c => c.Id == id && c.OrganizationId == orgId);
            if (cp == null || await OrgSiteAsync(cp.SiteId) == null) return NotFound();
            if (await _db.PatrolScans.AnyAsync(s => s.PatrolCheckpointId == id))
            {
                cp.IsActive = false;
                await _db.SaveChangesAsync();
                await Audit("Patrol Checkpoint Switched Off", $"{cp.Name} (#{cp.Id}) has patrol history, so it was switched off instead of deleted.");
                return BackToSite(cp.SiteId, $"\"{cp.Name}\" has patrol history, so it was switched off instead of deleted.", true, "#checkpoints");
            }
            _db.PatrolRouteCheckpoints.RemoveRange(_db.PatrolRouteCheckpoints.Where(l => l.PatrolCheckpointId == id));
            _db.PatrolCheckpoints.Remove(cp);
            await _db.SaveChangesAsync();
            await Audit("Patrol Checkpoint Deleted", $"{cp.Name} (#{cp.Id}).");
            return BackToSite(cp.SiteId, $"Checkpoint \"{cp.Name}\" deleted.", true, "#checkpoints");
        }

        [HttpPost("Patrols/Checkpoints/{id:int}/NewCode")]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> NewCode(int id)
        {
            var orgId = OrgId;
            var cp = await _db.PatrolCheckpoints.FirstOrDefaultAsync(c => c.Id == id && c.OrganizationId == orgId);
            if (cp == null || await OrgSiteAsync(cp.SiteId) == null) return NotFound();
            cp.Token = await PatrolService.UniqueTokenAsync(_db);
            await _db.SaveChangesAsync();
            await Audit("Patrol QR Replaced", $"{cp.Name} (#{cp.Id}) got a new QR code.");
            return BackToSite(cp.SiteId, $"New QR code for \"{cp.Name}\". Print and replace the old sticker; the old one no longer works.", true, "#checkpoints");
        }

        [HttpPost("Patrols/Routes/Save")]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> SaveRoute(int? id, int siteId, string? name, string? shift, string? frequencyMode,
            int? intervalHours, string? anchorTime, string? fixedTimes, int allowedMinutes = 30, bool isActive = false, int[]? cpIds = null)
        {
            var site = await OrgSiteAsync(siteId);
            if (site == null) return NotFound();
            name = (name ?? "").Trim();
            if (name.Length == 0) return BackToSite(siteId, "Route name is required.", false, "#routes");
            var mode = frequencyMode == "Fixed" ? "Fixed" : "Interval";
            var times = PatrolService.ParseTimes(fixedTimes);
            if (mode == "Fixed" && times.Count == 0) return BackToSite(siteId, "Add at least one fixed time, e.g. 08:00, 12:00, 22:00.", false, "#routes");
            var validCps = await _db.PatrolCheckpoints.Where(c => c.SiteId == siteId && c.OrganizationId == site.OrganizationId).Select(c => c.Id).ToListAsync();
            var chosen = (cpIds ?? Array.Empty<int>()).Where(validCps.Contains).Distinct().ToList();
            if (chosen.Count == 0) return BackToSite(siteId, "Tick at least one checkpoint for the route.", false, "#routes");

            PatrolRoute? route;
            if (id.HasValue)
            {
                route = await _db.PatrolRoutes.Include(r => r.Checkpoints).FirstOrDefaultAsync(r => r.Id == id && r.SiteId == siteId && r.OrganizationId == site.OrganizationId);
                if (route == null) return NotFound();
                route.IsActive = isActive;
            }
            else
            {
                route = new PatrolRoute { SiteId = site.Id, OrganizationId = site.OrganizationId ?? OrgId, IsActive = true };
                _db.PatrolRoutes.Add(route);
            }
            route.Name = EmergencyExitService.Trunc(name, 150);
            route.Shift = shift is "Day" or "Night" ? shift : "Any";
            route.FrequencyMode = mode;
            route.IntervalHours = Math.Clamp(intervalHours ?? 2, 1, 24);
            route.AnchorTime = TimeSpan.TryParse(anchorTime, out var at) && at >= TimeSpan.Zero && at < TimeSpan.FromDays(1) ? new TimeSpan(at.Hours, at.Minutes, 0) : TimeSpan.Zero;
            route.FixedTimes = times.Count == 0 ? null : string.Join(",", times.Select(t => t.ToString(@"hh\:mm")));
            route.AllowedMinutes = Math.Clamp(allowedMinutes, 5, 600);

            var defaults = await _db.PatrolCheckpoints.Where(c => chosen.Contains(c.Id)).ToDictionaryAsync(c => c.Id, c => c.SortOrder);
            var ordered = chosen.Select(cid => (Id: cid, Ord: int.TryParse(Request.Form[$"order_{cid}"], out var o) ? o : defaults.GetValueOrDefault(cid)))
                .OrderBy(x => x.Ord).ThenBy(x => x.Id).ToList();
            _db.PatrolRouteCheckpoints.RemoveRange(route.Checkpoints);
            var i = 1;
            foreach (var x in ordered) route.Checkpoints.Add(new PatrolRouteCheckpoint { PatrolCheckpointId = x.Id, Order = i++ });
            await _db.SaveChangesAsync();
            await Audit(id.HasValue ? "Patrol Route Updated" : "Patrol Route Added",
                $"{route.Name} at {site.Name} (#{route.Id}): {PatrolService.ScheduleLabel(route)}; {ordered.Count} checkpoint(s).");
            return BackToSite(siteId, $"Route \"{route.Name}\" saved.", true, "#routes");
        }

        [HttpPost("Patrols/Routes/{id:int}/Delete")]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> DeleteRoute(int id)
        {
            var orgId = OrgId;
            var route = await _db.PatrolRoutes.FirstOrDefaultAsync(r => r.Id == id && r.OrganizationId == orgId);
            if (route == null || await OrgSiteAsync(route.SiteId) == null) return NotFound();
            if (await _db.PatrolRounds.AnyAsync(r => r.PatrolRouteId == id && r.Status == PatrolService.InProgress))
                return BackToSite(route.SiteId, "A patrol on this route is in progress. Close it first, or switch the route off.", false, "#routes");
            // History keeps the route name snapshot; only the link is cleared.
            await _db.PatrolRounds.Where(r => r.PatrolRouteId == id).ExecuteUpdateAsync(u => u.SetProperty(r => r.PatrolRouteId, (int?)null));
            _db.PatrolRouteCheckpoints.RemoveRange(_db.PatrolRouteCheckpoints.Where(l => l.PatrolRouteId == id));
            _db.PatrolRoutes.Remove(route);
            await _db.SaveChangesAsync();
            await Audit("Patrol Route Deleted", $"{route.Name} (#{route.Id}).");
            return BackToSite(route.SiteId, $"Route \"{route.Name}\" deleted. Its patrol history is kept.", true, "#routes");
        }

        [HttpGet("Patrols/QrSheet")]
        public async Task<IActionResult> QrSheet(int siteId, int? cp)
        {
            var orgId = OrgId;
            var site = await _db.Site.AsNoTracking().FirstOrDefaultAsync(s => s.Id == siteId && s.OrganizationId == orgId);
            if (site == null) return NotFound();
            var vm = new OpsPatrolQrVm { Site = site };
            var q = _db.PatrolCheckpoints.AsNoTracking().Where(c => c.OrganizationId == orgId && c.SiteId == siteId && (cp == null ? c.IsActive : c.Id == cp));
            foreach (var c in await q.OrderBy(c => c.SortOrder).ThenBy(c => c.Name).ToListAsync())
                vm.Items.Add((c, PatrolService.QrDataUri(PatrolService.ScanUrl(Request, c.Token), 8)));
            return View(vm);
        }

        // ---- History ---------------------------------------------------------------------

        [HttpGet("Patrols/History")]
        public async Task<IActionResult> History(int? propertyId, int? regionId, int? zoneId, int? siteId, int? routeId,
            string? guard, string? status, DateTime? from, DateTime? to)
        {
            ViewBag.OpsNav = "patrolhistory";
            var orgId = OrgId;
            var today = KenyaTime.Today();
            var vm = new OpsPatrolHistoryVm
            {
                PropertyId = propertyId, RegionId = regionId, ZoneId = zoneId, SiteId = siteId, RouteId = routeId,
                Guard = string.IsNullOrWhiteSpace(guard) ? null : guard.Trim(), Status = string.IsNullOrWhiteSpace(status) ? null : status,
                From = (from ?? today.AddDays(-6)).Date, To = (to ?? today).Date,
                Lookups = await OpsScopeLookups.LoadAsync(_db, orgId)
            };
            if (vm.To < vm.From) (vm.From, vm.To) = (vm.To, vm.From);
            if ((vm.To - vm.From).TotalDays > 366) vm.From = vm.To.AddDays(-366);

            var siteIds = FilterSites(vm.Lookups.Sites, propertyId, regionId, zoneId, siteId).Select(s => s.Id).ToList();
            var fromUtc = PatrolService.FromEat(vm.From);
            var toUtc = PatrolService.FromEat(vm.To.AddDays(1));

            var range = _db.PatrolRounds.AsNoTracking()
                .Where(r => r.OrganizationId == orgId
                    && (r.StartedAt ?? r.ScheduledFor ?? r.FinishedAt) >= fromUtc
                    && (r.StartedAt ?? r.ScheduledFor ?? r.FinishedAt) < toUtc);

            vm.Guards = await range.Where(r => r.GuardId != "").Select(r => r.GuardId).Distinct().OrderBy(g => g).ToListAsync();
            vm.RouteOptions = await _db.PatrolRoutes.AsNoTracking().Where(r => r.OrganizationId == orgId && siteIds.Contains(r.SiteId))
                .OrderBy(r => r.Name).ToListAsync();

            var q = range.Where(r => siteIds.Contains(r.SiteId));
            if (routeId is int rid) q = q.Where(r => r.PatrolRouteId == rid);
            if (vm.Guard != null) q = q.Where(r => r.GuardId == vm.Guard);

            // Status counts are for the scope/guard/route filter, before the status filter.
            var counts = await q.GroupBy(r => r.Status).Select(g => new { g.Key, N = g.Count() }).ToDictionaryAsync(x => x.Key, x => x.N);
            vm.Total = counts.Values.Sum();
            vm.Completed = counts.GetValueOrDefault(PatrolService.Completed);
            vm.Late = counts.GetValueOrDefault(PatrolService.Late);
            vm.Missed = counts.GetValueOrDefault(PatrolService.Missed);
            vm.Incomplete = counts.GetValueOrDefault(PatrolService.Incomplete) + counts.GetValueOrDefault(PatrolService.Abandoned);
            vm.Open = counts.GetValueOrDefault(PatrolService.InProgress);

            switch (vm.Status)
            {
                case null: break;
                case "problems": q = q.Where(r => PatrolService.ProblemStatuses.Contains(r.Status)); break;
                case "Late":
                    // Late = finished every point after the allowed time, or any finished round past its due time.
                    q = q.Where(r => r.Status == PatrolService.Late || (r.FinishedAt != null && r.DueAt != null && r.FinishedAt > r.DueAt));
                    break;
                default:
                    var st = vm.Status;
                    q = q.Where(r => r.Status == st);
                    break;
            }

            var rows = await q.Include(r => r.Site).ThenInclude(s => s!.Property)
                .Include(r => r.Site).ThenInclude(s => s!.Zone).ThenInclude(z => z!.Region)
                .OrderByDescending(r => r.StartedAt ?? r.ScheduledFor ?? r.FinishedAt).ThenByDescending(r => r.Id)
                .Take(OpsPatrolHistoryVm.MaxRows + 1).ToListAsync();
            vm.Truncated = rows.Count > OpsPatrolHistoryVm.MaxRows;
            vm.Rounds = rows.Take(OpsPatrolHistoryVm.MaxRows).ToList();
            return View(vm);
        }

        [HttpGet("Patrols/Rounds/{id:int}")]
        public async Task<IActionResult> Round(int id)
        {
            ViewBag.OpsNav = "patrolhistory";
            var orgId = OrgId;
            var r = await _db.PatrolRounds.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id && x.OrganizationId == orgId);
            if (r == null) return NotFound();
            var site = await _db.Site.AsNoTracking().Include(s => s.Property).Include(s => s.Zone).ThenInclude(z => z!.Region)
                .FirstOrDefaultAsync(s => s.Id == r.SiteId && s.OrganizationId == orgId);
            if (site == null) return NotFound();
            var vm = new OpsPatrolRoundVm
            {
                Round = r,
                Site = site,
                Points = await PatrolService.RoutePointsAsync(_db, r.PatrolRouteId, r.SiteId),
                Scans = await _db.PatrolScans.AsNoTracking().Where(s => s.PatrolRoundId == id).OrderBy(s => s.ScannedAt).ToListAsync(),
                GuardUser = r.GuardUserId is int gid ? await _db.Users.AsNoTracking().FirstOrDefaultAsync(u => u.Id == gid && u.OrganizationId == orgId) : null
            };
            var when = r.StartedAt ?? r.ScheduledFor ?? r.FinishedAt;
            if (when.HasValue)
            {
                var dayEat = PatrolService.ToEat(when.Value).Date;
                var dFrom = PatrolService.FromEat(dayEat);
                var dTo = PatrolService.FromEat(dayEat.AddDays(1));
                vm.SameDay = await _db.PatrolRounds.AsNoTracking()
                    .Where(x => x.OrganizationId == orgId && x.SiteId == r.SiteId && x.Id != r.Id
                        && (x.StartedAt ?? x.ScheduledFor ?? x.FinishedAt) >= dFrom && (x.StartedAt ?? x.ScheduledFor ?? x.FinishedAt) < dTo)
                    .OrderBy(x => x.StartedAt ?? x.ScheduledFor ?? x.FinishedAt).Take(50).ToListAsync();
            }
            return View(vm);
        }
    }
}
