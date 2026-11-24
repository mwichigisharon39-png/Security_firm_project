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
    public class OpsPatrolPropertyRow
    {
        public Property Property { get; set; } = null!;
        public int Checkpoints { get; set; }
        public int ActiveRoutes { get; set; }
    }

    public class OpsPatrolRouteRow
    {
        public PatrolRoute Route { get; set; } = null!;
        public Property Property { get; set; } = null!;
        public int Points { get; set; }
        public PatrolRound? LastRound { get; set; }
    }

    public class OpsPatrolSetupVm
    {
        public OpsScopeLookups Lookups { get; set; } = new();
        public int? PropertyId { get; set; }
        public int? RegionId { get; set; }
        public int? ZoneId { get; set; }
        /// <summary>"active", "off" or empty (all).</summary>
        public string? Show { get; set; }
        public List<OpsPatrolPropertyRow> Properties { get; set; } = new();
        public List<OpsPatrolRouteRow> Routes { get; set; } = new();
        public int ActiveRoutes { get; set; }
        public int ActiveCheckpoints { get; set; }
        public int PropertiesWithoutRoute { get; set; }
        public int ProblemsToday { get; set; }

        // Selected property (setup panel)
        public Property? Property { get; set; }
        public List<PatrolCheckpoint> PropertyCheckpoints { get; set; } = new();
        /// <summary>checkpointId to the security post linked to it.</summary>
        public Dictionary<int, List<PatrolPostLinks.RouteChip>> CheckpointRoutes { get; set; } = new();
        public Dictionary<int, SecurityPost> CheckpointPosts { get; set; } = new();
        public List<PatrolRoute> PropertyRoutes { get; set; } = new();
    }

    public class OpsPatrolHistoryVm
    {
        public OpsScopeLookups Lookups { get; set; } = new();
        public int? PropertyId { get; set; }
        public int? RegionId { get; set; }
        public int? ZoneId { get; set; }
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
        public Property? Property { get; set; }
        public User? GuardUser { get; set; }
        public List<PatrolCheckpoint> Points { get; set; } = new();
        public List<PatrolScan> Scans { get; set; } = new();
        public List<PatrolRound> SameDay { get; set; } = new();
    }

    public class OpsPatrolQrVm
    {
        public Property Property { get; set; } = null!;
        public List<(PatrolCheckpoint Cp, string Qr)> Items { get; set; } = new();
        public Dictionary<int, SecurityPost> CheckpointPosts { get; set; } = new();
    }

    /// <summary>
    /// Ops portal patrols: route and checkpoint setup per property (port of staff /Patrol/Routes: same rules,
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
                context.Result = Redirect("/Ops/Properties");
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

        private static IEnumerable<Property> FilterProperties(IEnumerable<Property> properties, int? propertyId, int? regionId, int? zoneId)
        {
            if (regionId is int r) properties = properties.Where(s => s.Zone?.RegionId == r);
            if (zoneId is int z) properties = properties.Where(s => s.ZoneId == z);
            if (propertyId is int id) properties = properties.Where(s => s.Id == id);
            return properties;
        }

        private async Task<Property?> OrgPropertyAsync(int propertyId)
        {
            var orgId = OrgId;
            return await _db.Properties.FirstOrDefaultAsync(s => s.Id == propertyId && s.OrganizationId == orgId);
        }

        private IActionResult BackToProperty(int propertyId, string msg, bool ok = true, string anchor = "")
        {
            TempData[ok ? "Success" : "Error"] = msg;
            return Redirect($"/Ops/Patrols?propertyId={propertyId}{anchor}");
        }

        // ---- Setup -----------------------------------------------------------------------

        [HttpGet("Patrols")]
        public async Task<IActionResult> Index(int? propertyId, int? regionId, int? zoneId, string? show)
        {
            var orgId = OrgId;
            var vm = new OpsPatrolSetupVm
            {
                PropertyId = propertyId, RegionId = regionId, ZoneId = zoneId, Show = show,
                Lookups = await OpsScopeLookups.LoadAsync(_db, orgId)
            };
            var properties = FilterProperties(vm.Lookups.Properties, propertyId, regionId, zoneId).ToList();
            var propertyIds = properties.Select(s => s.Id).ToList();

            var cpCounts = await _db.PatrolCheckpoints.AsNoTracking()
                .Where(c => c.OrganizationId == orgId && propertyIds.Contains(c.PropertyId) && c.IsActive)
                .GroupBy(c => c.PropertyId).Select(g => new { g.Key, N = g.Count() }).ToDictionaryAsync(x => x.Key, x => x.N);
            var routes = await _db.PatrolRoutes.AsNoTracking().Include(r => r.Checkpoints)
                .Where(r => r.OrganizationId == orgId && propertyIds.Contains(r.PropertyId))
                .OrderBy(r => r.Name).ToListAsync();

            vm.Properties = properties.Select(s => new OpsPatrolPropertyRow
            {
                Property = s,
                Checkpoints = cpCounts.GetValueOrDefault(s.Id),
                ActiveRoutes = routes.Count(r => r.PropertyId == s.Id && r.IsActive)
            }).ToList();
            vm.ActiveRoutes = routes.Count(r => r.IsActive);
            vm.ActiveCheckpoints = cpCounts.Values.Sum();
            vm.PropertiesWithoutRoute = vm.Properties.Count(s => s.ActiveRoutes == 0);

            var fromUtc = OpsSupport.TodayUtcStartEat();
            var toUtc = OpsSupport.TodayUtcEndEat();
            vm.ProblemsToday = await _db.PatrolRounds.AsNoTracking()
                .CountAsync(r => r.OrganizationId == orgId && propertyIds.Contains(r.PropertyId)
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
            var propertyById = properties.ToDictionary(s => s.Id);
            vm.Routes = shownList.Where(r => propertyById.ContainsKey(r.PropertyId)).Select(r => new OpsPatrolRouteRow
            {
                Route = r, Property = propertyById[r.PropertyId], Points = r.Checkpoints.Count, LastRound = lastRounds.GetValueOrDefault(r.Id)
            }).OrderBy(x => x.Property.Name).ThenBy(x => x.Route.Name).ToList();

            if (propertyId is int sid)
            {
                vm.Property = vm.Lookups.Properties.FirstOrDefault(s => s.Id == sid);
                if (vm.Property == null) return NotFound();
                vm.PropertyCheckpoints = await _db.PatrolCheckpoints.AsNoTracking()
                    .Where(c => c.OrganizationId == orgId && c.PropertyId == sid).OrderBy(c => c.SortOrder).ThenBy(c => c.Name).ToListAsync();
                vm.PropertyRoutes = routes.Where(r => r.PropertyId == sid).ToList();
                vm.CheckpointPosts = await PatrolPostLinks.PostsByCheckpointAsync(_db, vm.PropertyCheckpoints.Select(c => c.Id));
                vm.CheckpointRoutes = await PatrolPostLinks.RouteChipsAsync(_db, vm.PropertyCheckpoints.Select(c => c.Id));
            }
            return View(vm);
        }

        [HttpPost("Patrols/Checkpoints/Save")]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> SaveCheckpoint(int? id, int propertyId, string? name, string? description, int sortOrder,
            string? latitude, string? longitude, int radiusMeters = 30, bool isActive = false,
            int[]? routeIds = null)
        {
            var property = await OrgPropertyAsync(propertyId);
            if (property == null) return NotFound();
            name = (name ?? "").Trim();
            if (name.Length == 0) return BackToProperty(propertyId, "Checkpoint name is required.", false, "#checkpoints");
            // Only a posted company-admin map form may change the position. Name and QR saves leave it as it is.
            var canMap = User.IsInRole("Admin") && Request.HasFormContentType && Request.Form.ContainsKey("latitude");
            double? lat = double.TryParse(latitude, NumberStyles.Float, CultureInfo.InvariantCulture, out var la) ? la : null;
            double? lng = double.TryParse(longitude, NumberStyles.Float, CultureInfo.InvariantCulture, out var lo) ? lo : null;
            if (canMap && (lat.HasValue != lng.HasValue || (lat is double a && (a < -90 || a > 90)) || (lng is double b && (b < -180 || b > 180))))
                return BackToProperty(propertyId, "Enter both latitude and longitude (or leave both empty).", false, "#checkpoints");

            PatrolCheckpoint? cp;
            if (id.HasValue)
            {
                cp = await _db.PatrolCheckpoints.FirstOrDefaultAsync(c => c.Id == id && c.PropertyId == propertyId && c.OrganizationId == property.OrganizationId);
                if (cp == null) return NotFound();
            }
            else
            {
                cp = new PatrolCheckpoint { PropertyId = property.Id, OrganizationId = property.OrganizationId, Token = await PatrolService.UniqueTokenAsync(_db), IsActive = true };
                _db.PatrolCheckpoints.Add(cp);
            }
            cp.Name = EmergencyExitService.Trunc(name, 150);
            cp.Description = string.IsNullOrWhiteSpace(description) ? null : EmergencyExitService.Trunc(description.Trim(), 500);
            cp.SortOrder = sortOrder;
            if (canMap)
            {
                cp.Latitude = lat; cp.Longitude = lng;
                cp.RadiusMeters = Math.Clamp(radiusMeters, 5, 1000);
            }
            if (id.HasValue) cp.IsActive = isActive;
            await _db.SaveChangesAsync();
            var addedTo = await PatrolPostLinks.AddToRoutesAsync(_db, cp, routeIds);
            await _db.SaveChangesAsync();
            await Audit(id.HasValue ? "Patrol Checkpoint Updated" : "Patrol Checkpoint Added", $"{cp.Name} at {property.Name} (#{cp.Id}){(addedTo > 0 ? $"; added to {addedTo} route(s)" : "")}.");
            var routeNote = addedTo > 0 ? $" Added to {addedTo} route(s)." : (id.HasValue ? "" : " It is not on any route yet: add it to a route so it gets scanned.");
            return BackToProperty(propertyId, (id.HasValue ? $"Checkpoint \"{cp.Name}\" saved." : $"Checkpoint \"{cp.Name}\" added. Print its QR code from the QR sheet.") + routeNote, true, "#checkpoints");
        }

        [HttpPost("Patrols/Checkpoints/{id:int}/Delete")]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> DeleteCheckpoint(int id)
        {
            var orgId = OrgId;
            var cp = await _db.PatrolCheckpoints.FirstOrDefaultAsync(c => c.Id == id && c.OrganizationId == orgId);
            if (cp == null || await OrgPropertyAsync(cp.PropertyId) == null) return NotFound();
            if (cp.HasGps && !User.IsInRole("Admin"))
                return BackToProperty(cp.PropertyId, "Only a company admin can remove a mapped checkpoint.", false, "#checkpoints");
            if (await _db.PatrolScans.AnyAsync(s => s.PatrolCheckpointId == id))
            {
                cp.IsActive = false;
                await _db.SaveChangesAsync();
                await Audit("Patrol Checkpoint Switched Off", $"{cp.Name} (#{cp.Id}) has patrol history, so it was switched off instead of deleted.");
                return BackToProperty(cp.PropertyId, $"\"{cp.Name}\" has patrol history, so it was switched off instead of deleted.", true, "#checkpoints");
            }
            await PatrolPostLinks.DeletedAsync(_db, cp); // clears the legacy "located at" link (the post itself is left alone)
            _db.PatrolRouteCheckpoints.RemoveRange(_db.PatrolRouteCheckpoints.Where(l => l.PatrolCheckpointId == id));
            _db.PatrolCheckpoints.Remove(cp);
            await _db.SaveChangesAsync();
            await Audit("Patrol Checkpoint Deleted", $"{cp.Name} (#{cp.Id}).");
            return BackToProperty(cp.PropertyId, $"Checkpoint \"{cp.Name}\" deleted.", true, "#checkpoints");
        }

        [HttpPost("Patrols/Checkpoints/{id:int}/NewCode")]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> NewCode(int id)
        {
            var orgId = OrgId;
            var cp = await _db.PatrolCheckpoints.FirstOrDefaultAsync(c => c.Id == id && c.OrganizationId == orgId);
            if (cp == null || await OrgPropertyAsync(cp.PropertyId) == null) return NotFound();
            cp.Token = await PatrolService.UniqueTokenAsync(_db);
            await _db.SaveChangesAsync();
            await Audit("Patrol QR Replaced", $"{cp.Name} (#{cp.Id}) got a new QR code.");
            return BackToProperty(cp.PropertyId, $"New QR code for \"{cp.Name}\". Print and replace the old sticker; the old one no longer works.", true, "#checkpoints");
        }

        [HttpPost("Patrols/Routes/Save")]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> SaveRoute(int? id, int propertyId, string? name, string? shift, string? frequencyMode,
            int? intervalHours, string? anchorTime, string? fixedTimes, int allowedMinutes = 30, bool isActive = false, int[]? cpIds = null)
        {
            var property = await OrgPropertyAsync(propertyId);
            if (property == null) return NotFound();
            name = (name ?? "").Trim();
            if (name.Length == 0) return BackToProperty(propertyId, "Route name is required.", false, "#routes");
            var mode = frequencyMode == "Fixed" ? "Fixed" : "Interval";
            var times = PatrolService.ParseTimes(fixedTimes);
            if (mode == "Fixed" && times.Count == 0) return BackToProperty(propertyId, "Add at least one fixed time, e.g. 08:00, 12:00, 22:00.", false, "#routes");
            var validCps = await _db.PatrolCheckpoints.Where(c => c.PropertyId == propertyId && c.OrganizationId == property.OrganizationId).Select(c => c.Id).ToListAsync();
            var chosen = (cpIds ?? Array.Empty<int>()).Where(validCps.Contains).Distinct().ToList();
            if (chosen.Count == 0) return BackToProperty(propertyId, "Tick at least one checkpoint for the route.", false, "#routes");

            PatrolRoute? route;
            if (id.HasValue)
            {
                route = await _db.PatrolRoutes.Include(r => r.Checkpoints).FirstOrDefaultAsync(r => r.Id == id && r.PropertyId == propertyId && r.OrganizationId == property.OrganizationId);
                if (route == null) return NotFound();
                route.IsActive = isActive;
            }
            else
            {
                route = new PatrolRoute { PropertyId = property.Id, OrganizationId = property.OrganizationId, IsActive = true };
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
            var oldLinks = route.Checkpoints.ToList();
            _db.PatrolRouteCheckpoints.RemoveRange(oldLinks);
            route.Checkpoints.Clear();
            if (oldLinks.Count > 0) await _db.SaveChangesAsync();
            var i = 1;
            foreach (var x in ordered) route.Checkpoints.Add(new PatrolRouteCheckpoint { PatrolCheckpointId = x.Id, Order = i++ });
            await _db.SaveChangesAsync();
            await Audit(id.HasValue ? "Patrol Route Updated" : "Patrol Route Added",
                $"{route.Name} at {property.Name} (#{route.Id}): {PatrolService.ScheduleLabel(route)}; {ordered.Count} checkpoint(s).");
            return BackToProperty(propertyId, $"Route \"{route.Name}\" saved.", true, "#routes");
        }

        [HttpPost("Patrols/Routes/{id:int}/Delete")]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> DeleteRoute(int id)
        {
            var orgId = OrgId;
            var route = await _db.PatrolRoutes.FirstOrDefaultAsync(r => r.Id == id && r.OrganizationId == orgId);
            if (route == null || await OrgPropertyAsync(route.PropertyId) == null) return NotFound();
            if (await _db.PatrolRounds.AnyAsync(r => r.PatrolRouteId == id && r.Status == PatrolService.InProgress))
                return BackToProperty(route.PropertyId, "A patrol on this route is in progress. Close it first, or switch the route off.", false, "#routes");
            // History keeps the route name snapshot; only the link is cleared.
            await _db.PatrolRounds.Where(r => r.PatrolRouteId == id).ExecuteUpdateAsync(u => u.SetProperty(r => r.PatrolRouteId, (int?)null));
            _db.PatrolRouteCheckpoints.RemoveRange(_db.PatrolRouteCheckpoints.Where(l => l.PatrolRouteId == id));
            _db.PatrolRoutes.Remove(route);
            await _db.SaveChangesAsync();
            await Audit("Patrol Route Deleted", $"{route.Name} (#{route.Id}).");
            return BackToProperty(route.PropertyId, $"Route \"{route.Name}\" deleted. Its patrol history is kept.", true, "#routes");
        }

        [HttpGet("Patrols/QrSheet")]
        public async Task<IActionResult> QrSheet(int propertyId, int? cp)
        {
            var orgId = OrgId;
            var property = await _db.Properties.AsNoTracking().FirstOrDefaultAsync(s => s.Id == propertyId && s.OrganizationId == orgId);
            if (property == null) return NotFound();
            var vm = new OpsPatrolQrVm { Property = property };
            var q = _db.PatrolCheckpoints.AsNoTracking().Where(c => c.OrganizationId == orgId && c.PropertyId == propertyId && (cp == null ? c.IsActive : c.Id == cp));
            foreach (var c in await q.OrderBy(c => c.SortOrder).ThenBy(c => c.Name).ToListAsync())
                vm.Items.Add((c, PatrolService.QrDataUri(PatrolService.ScanUrl(Request, c.Token), 8)));
            vm.CheckpointPosts = await PatrolPostLinks.PostsByCheckpointAsync(_db, vm.Items.Select(i => i.Cp.Id));
            return View(vm);
        }

        // ---- History ---------------------------------------------------------------------

        [HttpGet("Patrols/History")]
        public async Task<IActionResult> History(int? propertyId, int? regionId, int? zoneId, int? routeId,
            string? guard, string? status, DateTime? from, DateTime? to)
        {
            ViewBag.OpsNav = "patrolhistory";
            var orgId = OrgId;
            var today = KenyaTime.Today();
            var vm = new OpsPatrolHistoryVm
            {
                PropertyId = propertyId, RegionId = regionId, ZoneId = zoneId, RouteId = routeId,
                Guard = string.IsNullOrWhiteSpace(guard) ? null : guard.Trim(), Status = string.IsNullOrWhiteSpace(status) ? null : status,
                From = (from ?? today.AddDays(-6)).Date, To = (to ?? today).Date,
                Lookups = await OpsScopeLookups.LoadAsync(_db, orgId)
            };
            if (vm.To < vm.From) (vm.From, vm.To) = (vm.To, vm.From);
            if ((vm.To - vm.From).TotalDays > 366) vm.From = vm.To.AddDays(-366);

            var propertyIds = FilterProperties(vm.Lookups.Properties, propertyId, regionId, zoneId).Select(s => s.Id).ToList();
            var fromUtc = PatrolService.FromEat(vm.From);
            var toUtc = PatrolService.FromEat(vm.To.AddDays(1));

            var range = _db.PatrolRounds.AsNoTracking()
                .Where(r => r.OrganizationId == orgId
                    && (r.StartedAt ?? r.ScheduledFor ?? r.FinishedAt) >= fromUtc
                    && (r.StartedAt ?? r.ScheduledFor ?? r.FinishedAt) < toUtc);

            vm.Guards = await range.Where(r => r.GuardId != "").Select(r => r.GuardId).Distinct().OrderBy(g => g).ToListAsync();
            vm.RouteOptions = await _db.PatrolRoutes.AsNoTracking().Where(r => r.OrganizationId == orgId && propertyIds.Contains(r.PropertyId))
                .OrderBy(r => r.Name).ToListAsync();

            var q = range.Where(r => propertyIds.Contains(r.PropertyId));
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

            var rows = await q
                .Include(r => r.Property).ThenInclude(s => s!.Zone).ThenInclude(z => z!.Region)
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
            var property = await _db.Properties.AsNoTracking().Include(s => s.Zone).ThenInclude(z => z!.Region)
                .FirstOrDefaultAsync(s => s.Id == r.PropertyId && s.OrganizationId == orgId);
            if (property == null) return NotFound();
            var vm = new OpsPatrolRoundVm
            {
                Round = r,
                Property = property,
                Points = await PatrolService.RoutePointsAsync(_db, r.PatrolRouteId, r.PropertyId),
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
                    .Where(x => x.OrganizationId == orgId && x.PropertyId == r.PropertyId && x.Id != r.Id
                        && (x.StartedAt ?? x.ScheduledFor ?? x.FinishedAt) >= dFrom && (x.StartedAt ?? x.ScheduledFor ?? x.FinishedAt) < dTo)
                    .OrderBy(x => x.StartedAt ?? x.ScheduledFor ?? x.FinishedAt).Take(50).ToListAsync();
            }
            return View(vm);
        }
    }
}
