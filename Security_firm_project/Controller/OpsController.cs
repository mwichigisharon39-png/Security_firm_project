using System.ComponentModel.DataAnnotations;
using System.Security.Claims;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Security_firm_project.Data;
using Security_firm_project.Models;
using Security_firm_project.Pages.Admin;
using Security_firm_project.Services;

namespace Security_firm_project.Controllers
{
    /// <summary>
    /// Unbranded Security Operations portal. Operational screens are OpsAdmin-only.
    /// PropertyAdmin is kept on the coming-soon placeholder until multi-property is built.
    /// </summary>
    [Authorize(Roles = "OpsAdmin,PropertyAdmin")]
    [Route("Ops")]
    public class OpsController : Controller
    {
        private readonly Security_firm_projectContext _db;
        private readonly IConfiguration _config;
        private readonly IPermissionService _permissions;
        private readonly IEmailSender _email;
        private readonly ILogger<OpsController> _logger;
        private readonly IUploadStorage _uploads;
        private static readonly PasswordHasher<User> Hasher = new();

        public OpsController(
            Security_firm_projectContext db,
            IConfiguration config,
            IPermissionService permissions,
            IEmailSender email,
            ILogger<OpsController> logger,
            IUploadStorage uploads)
        {
            _db = db;
            _config = config;
            _permissions = permissions;
            _email = email;
            _logger = logger;
            _uploads = uploads;
        }

        private int OrgId => OpsAccess.OrgId(User);
        private string Actor => OpsAccess.Actor(User);

        public override void OnActionExecuting(Microsoft.AspNetCore.Mvc.Filters.ActionExecutingContext context)
        {
            var action = context.ActionDescriptor.RouteValues["action"];
            if (OpsAccess.IsPropertyAdminOnly(User)
                && !string.Equals(action, nameof(ComingSoon), StringComparison.OrdinalIgnoreCase))
            {
                context.Result = Redirect("/Ops/Properties");
                return;
            }
            ViewBag.OpsOrgName = OpsAccess.OrgName(User);
            ViewBag.OpsUserName = Actor;
            ViewBag.OpsRole = User.IsInRole("PropertyAdmin") && !User.IsInRole("OpsAdmin")
                ? "Property Admin" : "Operations Admin";
            base.OnActionExecuting(context);
        }

        private void Nav(string key) => ViewBag.OpsNav = key;

        // ---- Property Admin placeholder ------------------------------------------------

        [HttpGet("ComingSoon")]
        public IActionResult ComingSoon() => Redirect("/Ops/Properties");

        // ---- 1. Dashboard --------------------------------------------------------------

        [Authorize(Roles = "OpsAdmin")]
        [HttpGet("Home")]
        public async Task<IActionResult> Home()
        {
            Nav("dashboard");
            var orgId = OrgId;
            if (orgId <= 0) return View("Home", new OpsDashboardVm());

            // NAN-11: temporary guards due back tomorrow or earlier -> one Ops alert (also done hourly by TemporaryGuardMonitor).
            try { await GuardAllocationService.SendDueRemindersAsync(_db, orgId); } catch { /* never block the dashboard */ }

            var shift = await ShiftResolver.ResolveForOrgAsync(_db, orgId);
            var today = KenyaTime.Today();
            var fromUtc = OpsSupport.TodayUtcStartEat();
            var toUtc = OpsSupport.TodayUtcEndEat();

            var board = await OpsSupport.LiveBoardAsync(_db, orgId, shift.Name, today);
            var openAtt = await _db.Attendance.AsNoTracking()
                .CountAsync(a => a.CheckOutTimestamp == null && a.Timestamp >= OnDuty.HardCutUtc() && (a.ExtendedUntilUtc ?? a.PlannedEndUtc ?? a.Timestamp.AddHours(OnDuty.FallbackShiftHours)) >= OnDuty.GraceCutUtc());
            var todayAtt = await _db.Attendance.AsNoTracking()
                .CountAsync(a => a.Timestamp >= fromUtc && a.Timestamp < toUtc);
            // NAN-26: count only this organisation's unresolved incidents (was every unresolved OB entry in the database).
            var openIncidents = await _db.DigitalOB.AsNoTracking()
                .CountAsync(o => o.EntryType == "Incident" && o.Status != "Resolved" && o.Property != null && o.Property.OrganizationId == orgId);
            var missedLate = await _db.PatrolRounds.AsNoTracking()
                .CountAsync(r => PatrolService.ProblemStatuses.Contains(r.Status)
                    && (r.StartedAt ?? r.ScheduledFor ?? r.FinishedAt) >= fromUtc
                    && (r.StartedAt ?? r.ScheduledFor ?? r.FinishedAt) < toUtc);

            var roundsToday = await _db.PatrolRounds.AsNoTracking()
                .Where(r => r.OrganizationId == orgId
                    && (r.StartedAt ?? r.ScheduledFor ?? r.FinishedAt) >= fromUtc
                    && (r.StartedAt ?? r.ScheduledFor ?? r.FinishedAt) < toUtc)
                .GroupBy(r => r.Status).Select(g => new { g.Key, N = g.Count() }).ToListAsync();

            var vm = new OpsDashboardVm
            {
                ShiftName = shift.Name,
                ShiftWindow = shift.Window,
                GuardsOnDuty = openAtt,
                PropertiesCovered = board.Count(s => s.Coverage == "covered"),
                PropertiesUncovered = board.Count(s => s.Coverage == "uncovered" || s.Coverage == "short"),
                PropertiesTotal = board.Count,
                OpenIncidents = openIncidents,
                MissedLateRounds = missedLate,
                PatrolRoundsToday = roundsToday.Sum(x => x.N),
                PatrolRoundsDoneToday = roundsToday.Where(x => x.Key == PatrolService.Completed || x.Key == PatrolService.Late).Sum(x => x.N),
                TodayAttendance = todayAtt,
                Board = board,
                Alerts = await OpsSupport.AlertsAsync(_db, orgId, fromUtc, toUtc),
                OpenComplaints = await OpsComplaintsController.OpenCountAsync(_db, orgId),
                UnsatisfactoryInspectionsWeek = await OpsInspectionsController.UnsatisfactoryThisWeekAsync(_db, orgId),
                PropertiesNotInspected7d = (await OpsInspectionsController.PropertiesNotInspectedAsync(_db, orgId, 7)).Count
            };
            vm.UserName = Actor;
            vm.OrgName = User.FindFirst("OrganizationName")?.Value ?? "";
            var propIds = board.Select(b => b.PropertyId).ToList();
            var openIds = propIds.Count == 0 ? new List<string>() : await _db.Attendance.AsNoTracking()
                .Where(a => a.CheckOutTimestamp == null && a.Timestamp >= OnDuty.HardCutUtc() && (a.ExtendedUntilUtc ?? a.PlannedEndUtc ?? a.Timestamp.AddHours(OnDuty.FallbackShiftHours)) >= OnDuty.GraceCutUtc() && a.PropertyId != null && propIds.Contains(a.PropertyId.Value))
                .Select(a => a.GuardId).ToListAsync();
            vm.PersonnelOnDuty = openIds.Where(id => !string.IsNullOrWhiteSpace(id)).Distinct(StringComparer.OrdinalIgnoreCase).Count();
            vm.PendingGuardRequests = await GuardRequirementReview.PendingCountAsync(_db, orgId)
                + await _db.GuardShiftRequests.AsNoTracking().CountAsync(r => r.OrganizationId == orgId && r.Status == GuardAllocationService.Requested);
            if (propIds.Count > 0)
            {
                var roster = await _db.ShiftAssignments.AsNoTracking().Include(a => a.GuardUser)
                    .Where(a => a.OrganizationId == orgId && a.Date == today && propIds.Contains(a.PropertyId))
                    .ToListAsync();
                var rosterUsers = roster.Where(a => a.GuardUser != null).GroupBy(a => a.GuardUserId).Select(g => g.First().GuardUser!).ToList();
                vm.RosteredToday = roster.Select(a => a.GuardUserId).Distinct().Count();
                vm.RosteredOnDuty = rosterUsers.Count(u => openIds.Any(id => OpsSupport.MatchesGuard(OpsSupport.GuardKeys(u), id)));
                vm.ShowDeployment = vm.RosteredToday > 0;
                vm.OpenCriticalIncidents = await _db.DigitalOB.CountAsync(o => propIds.Contains(o.PropertyId) && o.EntryType == "Incident" && o.Status != "Resolved" && (o.Priority == "High" || o.Priority == "Critical"));
            }
            // NAN-36: Emergency console, Operational health, Properties and Recent activity panels were removed from Views/Ops/Home.cshtml; their dedicated data loads went with them. RoleDashBuilder.OpsAsync and the classic header fallback still use the loads above.
            // NAN-26: dark navy role dashboard header (company logo, stat cards, insights, tables).
            try { vm.Dash = await RoleDashBuilder.OpsAsync(_db, orgId, Actor, board, vm.PersonnelOnDuty, vm.RosteredToday); }
            catch { vm.Dash = null; /* fall back to the classic header */ }
            return View(vm);
        }

        // ---- 2. Live properties -------------------------------------------------------------

        [Authorize(Roles = "OpsAdmin")]
        [HttpGet("Live")]
        public async Task<IActionResult> Properties(int? regionId, int? zoneId)
        {
            Nav("live");
            var orgId = OrgId;
            var shift = await ShiftResolver.ResolveForOrgAsync(_db, orgId);
            var today = KenyaTime.Today();
            var regions = await _db.Regions.AsNoTracking().Where(r => r.OrganizationId == orgId && r.IsActive).OrderBy(r => r.Name).ToListAsync();
            var zones = await _db.Zones.AsNoTracking().Where(z => z.OrganizationId == orgId).OrderBy(z => z.Name).ToListAsync();
            var board = await OpsSupport.LiveBoardAsync(_db, orgId, shift.Name, today, regionId, zoneId);
            ViewBag.Regions = regions;
            ViewBag.Zones = zones;
            ViewBag.RegionId = regionId;
            ViewBag.ZoneId = zoneId;
            ViewBag.ShiftName = shift.Name;
            ViewBag.ShiftWindow = shift.Window;
            return View(board);
        }

        // ---- 3. Roster -----------------------------------------------------------------

        [Authorize(Roles = "OpsAdmin")]
        [HttpGet("Roster")]
        public async Task<IActionResult> Roster(int? regionId, int? zoneId, int? propertyId, string? shiftName, DateTime? date, DateTime? from, DateTime? to)
        {
            Nav("roster");
            var vm = await LoadRosterAsync(regionId, zoneId, propertyId, shiftName, date, from, to);
            return View(vm);
        }

        [Authorize(Roles = "OpsAdmin")]
        [HttpPost("Roster/Assign")]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> RosterAssign(int propertyId, string shiftName, DateTime date, int[]? guardUserIds, bool asCover, string? notes, DateTime? from, DateTime? to)
        {
            var (ok, msg, _) = await ShiftRoster.AssignAsync(_db, User, _config, propertyId, date, shiftName,
                guardUserIds ?? Array.Empty<int>(), asCover, notes);
            TempData[ok ? "Success" : "Error"] = msg;
            return RedirectToAction(nameof(Roster), new { propertyId, shiftName, from = from?.ToString("yyyy-MM-dd"), to = to?.ToString("yyyy-MM-dd") });
        }

        [Authorize(Roles = "OpsAdmin")]
        [HttpPost("Roster/Remove")]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> RosterRemove(int id, int? propertyId, string? shiftName, DateTime? from, DateTime? to)
        {
            var (ok, msg) = await ShiftRoster.RemoveAsync(_db, User, id);
            TempData[ok ? "Success" : "Error"] = msg;
            return RedirectToAction(nameof(Roster), new { propertyId, shiftName, from = from?.ToString("yyyy-MM-dd"), to = to?.ToString("yyyy-MM-dd") });
        }

        /// <summary>
        /// Live roster is today up to 90 days ahead (ShiftRoster window). Older assignments are not listed here;
        /// they belong on Reports (Roster history). A property filter is optional â€” the default view lists
        /// every property that has a row in the window, grouped by property.
        /// </summary>
        private async Task<OpsRosterVm> LoadRosterAsync(int? regionId, int? zoneId, int? propertyId, string? shiftName, DateTime? date, DateTime? from, DateTime? to)
        {
            var orgId = OrgId;
            var todayEat = KenyaTime.Today().Date;
            // Same window as every other roster screen and ShiftRoster.AssignAsync: today to +90 days (older rows are on Reports).
            var horizonEnd = ShiftRoster.WindowEnd();
            var horizonStart = ShiftRoster.WindowStart();
            DateTime fromDay, toDay;
            if (from.HasValue || to.HasValue)
            {
                fromDay = (from ?? to ?? horizonStart).Date;
                toDay = (to ?? from ?? horizonEnd).Date;
            }
            else if (date.HasValue)
            {
                fromDay = toDay = date.Value.Date;
            }
            else
            {
                fromDay = horizonStart;
                toDay = horizonEnd;
            }
            if (fromDay < horizonStart) fromDay = horizonStart;
            if (toDay > horizonEnd) toDay = horizonEnd;
            if (toDay < fromDay) toDay = fromDay;
            var assignDay = (date ?? todayEat).Date;
            if (assignDay < todayEat) assignDay = todayEat;
            if (assignDay > horizonEnd) assignDay = horizonEnd;

            var allProperties = await _db.Properties.AsNoTracking().Include(s => s.Zone).Where(s => s.OrganizationId == orgId).OrderBy(s => s.Name).ToListAsync();
            var visible = allProperties.AsEnumerable();
            if (regionId is int rid)
                visible = visible.Where(s => (s.Zone?.RegionId ?? 0) == rid);
            if (zoneId is int zid)
                visible = visible.Where(s => s.ZoneId == zid);
            if (propertyId is int sid)
                visible = visible.Where(s => s.Id == sid);
            var visibleList = visible.ToList();
            var visibleIds = visibleList.Select(s => s.Id).ToList();

            var vm = new OpsRosterVm
            {
                RegionId = regionId,
                ZoneId = zoneId,
                PropertyId = propertyId,
                Date = assignDay,
                From = fromDay,
                To = toDay,
                HorizonStart = horizonStart,
                HorizonEnd = horizonEnd,
                MinRestHours = ShiftRoster.MinRestHours(_config),
                Regions = await _db.Regions.AsNoTracking().Where(r => r.OrganizationId == orgId && r.IsActive).OrderBy(r => r.Name).ToListAsync(),
                Zones = await _db.Zones.AsNoTracking().Where(z => z.OrganizationId == orgId).OrderBy(z => z.Name).ToListAsync(),
                Properties = allProperties,
                Slots = await ShiftRoster.SlotsForDateAsync(_db, orgId, assignDay, propertyId)
            };
            vm.ShiftName = string.IsNullOrWhiteSpace(shiftName) ? "" : shiftName.Trim();
            if (!string.IsNullOrWhiteSpace(vm.ShiftName) && ShiftRoster.FindSlot(vm.Slots, vm.ShiftName) == null)
                vm.ShiftName = "";

            var q = _db.ShiftAssignments.AsNoTracking()
                .Include(a => a.GuardUser).Include(a => a.Property)
                .Where(a => a.OrganizationId == orgId && a.Date >= fromDay && a.Date <= toDay && visibleIds.Contains(a.PropertyId));
            if (!string.IsNullOrWhiteSpace(vm.ShiftName))
            {
                var sn = vm.ShiftName.ToLower();
                q = q.Where(a => a.ShiftName.ToLower() == sn);
            }
            var rows = await q.OrderBy(a => a.Property != null ? a.Property.Name : "").ThenBy(a => a.Date).ThenBy(a => a.StartTime).ThenBy(a => a.GuardUser != null ? a.GuardUser.Username : "").ToListAsync();
            vm.Rows = rows;
            var byProperty = rows.GroupBy(a => a.PropertyId).ToDictionary(g => g.Key, g => g.ToList());
            foreach (var p in visibleList)
            {
                if (!byProperty.TryGetValue(p.Id, out var list) || list.Count == 0)
                {
                    if (propertyId is int only && only == p.Id)
                        vm.Groups.Add(new OpsRosterPropertyGroup { PropertyId = p.Id, PropertyName = p.Name, Rows = new() });
                    continue;
                }
                vm.Groups.Add(new OpsRosterPropertyGroup { PropertyId = p.Id, PropertyName = p.Name, Rows = list });
            }

            if (propertyId is int pid && vm.Properties.Any(s => s.Id == pid))
            {
                var property = vm.Properties.First(s => s.Id == pid);
                vm.ZoneId ??= property.ZoneId;
                vm.RegionId ??= property.Zone?.RegionId;
                var assignShift = !string.IsNullOrWhiteSpace(vm.ShiftName) ? vm.ShiftName : (vm.Slots.FirstOrDefault()?.Name ?? "Day");
                vm.ShiftName = assignShift;
                var slot = ShiftRoster.FindSlot(vm.Slots, assignShift);
                if (slot != null)
                    vm.Candidates = await ShiftRoster.CandidatesAsync(_db, orgId, property, assignDay, slot, vm.MinRestHours);
            }
            return vm;
        }

        // ---- 4. Guards -----------------------------------------------------------------

        /// <summary>NAN-34: the old Guards page is now Shifts &amp; deployment &gt; Allocations. Old links (with the property filter) land there.</summary>
        [Authorize(Roles = "OpsAdmin")]
        [HttpGet("Guards")]
        public IActionResult Guards(string? q, string? propertyId, string? property)
            => Redirect(AllocationsUrl(string.IsNullOrWhiteSpace(propertyId) ? property : propertyId));

        private static string AllocationsUrl(string? propertyId)
            => string.IsNullOrWhiteSpace(propertyId) ? "/Ops/Allocations" : "/Ops/Allocations?propertyId=" + Uri.EscapeDataString(propertyId.Trim());

        /// <summary>Allocate one or many guards to a property (propertyId 0 = remove the allocation). Ops admin: any property of the company.</summary>
        [Authorize(Roles = "OpsAdmin")]
        [HttpPost("Guards/Allocate")]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> AllocateGuards(int[]? guardUserIds, int propertyId, string? q, string? filter)
        {
            var orgId = OrgId;
            IActionResult Back() => Redirect(AllocationsUrl(filter));
            var wanted = (guardUserIds ?? Array.Empty<int>()).Distinct().ToList();
            if (wanted.Count == 0) { TempData["Error"] = "Choose at least one guard."; return Back(); }
            Property? property = null;
            if (propertyId > 0)
            {
                property = await _db.Properties.FirstOrDefaultAsync(p => p.Id == propertyId && p.OrganizationId == orgId);
                if (property == null) { TempData["Error"] = "Choose a property in your organisation."; return Back(); }
            }
            var guards = await _db.Users.Where(u => u.Role == "Guard" && u.OrganizationId == orgId && wanted.Contains(u.Id)).ToListAsync();
            int changed = 0;
            foreach (var g in guards)
                if (PropertyAllocation.Apply(_db, g, property, Actor)) changed++;
            if (changed > 0) await _db.SaveChangesAsync();
            var skipped = wanted.Count - guards.Count;
            TempData["Success"] = (property != null
                ? $"{changed} guard(s) allocated to {property.Name}."
                : $"{changed} guard(s) are now unallocated.")
                + (guards.Count - changed > 0 ? $" {guards.Count - changed} already there." : "")
                + (skipped > 0 ? $" {skipped} not found in your organisation." : "");
            return Back();
        }

        [Authorize(Roles = "OpsAdmin")]
        [HttpGet("Guards/Create")]
        public IActionResult CreateGuard()
        {
            return Redirect("/Ops/Users/Create?role=Guard");
        }

        [Authorize(Roles = "OpsAdmin")]
        [HttpPost("Guards/Create")]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> CreateGuard(OpsCreateGuardInput input)
        {
            Nav("guards");
            var orgId = OrgId;
            var gname = (input.GuardName ?? "").Trim();
            var wid = input.WorkId?.Trim();
            var phoneNorm = NormalizeGuardPhone(input.Phone);
            var mail = OptionalEmail(input.Email);

            if (gname.Length == 0 || !Regex.IsMatch(gname, "^[A-Za-z0-9_-]+$"))
                ModelState.AddModelError("", "Guard name is required and may only contain letters, numbers, '-' or '_' (no spaces or dots).");
            var widErr = await ValidateWorkIdAsync(wid, null);
            if (widErr != null) ModelState.AddModelError("", widErr);
            if (phoneNorm == null)
                ModelState.AddModelError("", "A valid phone number is required. Use digits (optional +); a leading letter O is corrected to 0.");
            else if (await PhoneNumbers.TakenAsync(_db, phoneNorm))
                ModelState.AddModelError("", PhoneNumbers.TakenMessage);
            if (mail != null && mail.StartsWith("invalid:", StringComparison.Ordinal))
                ModelState.AddModelError("", "Enter a valid email address, or leave Email empty.");
            var guardPassword = PasswordPolicy.IsSharedDefault(input.Password) ? null : input.Password;
            if (!string.IsNullOrWhiteSpace(guardPassword))
            {
                var pwError = PasswordPolicy.Validate(guardPassword);
                if (pwError != null) ModelState.AddModelError("", pwError);
            }
            if (!ModelState.IsValid)
            {
                await PopulateGuardLookupsAsync();
                return View(input);
            }

            var uName = gname + "." + wid;
            var email = mail != null && !mail.StartsWith("invalid:") ? mail : null;
            var existing = await _db.Users.IgnoreQueryFilters().FirstOrDefaultAsync(u =>
                (u.Username != null && u.Username.ToLower() == uName.ToLower()) ||
                (email != null && u.Email != null && u.Email.ToLower() == email));
            if (existing != null)
            {
                ModelState.AddModelError("", "A user with this username or email already exists.");
                await PopulateGuardLookupsAsync();
                return View(input);
            }

            string? assignedProperty = null;
            int? assignedPropertyId = null;
            var regionName = "";
            if (input.PropertyId.HasValue && input.PropertyId.Value > 0)
            {
                var property = await _db.Properties.Include(s => s.Zone).ThenInclude(z => z!.Region)
                    .FirstOrDefaultAsync(s => s.Id == input.PropertyId.Value && s.OrganizationId == orgId);
                if (property == null || !_db.IsInCurrentTenant(property))
                {
                    ModelState.AddModelError("", "Selected property does not exist.");
                    await PopulateGuardLookupsAsync();
                    return View(input);
                }
                assignedProperty = property.Name;
                assignedPropertyId = property.Id;
                regionName = property.Zone?.Region?.Name ?? "";
            }

            var pwd = !string.IsNullOrWhiteSpace(guardPassword) ? guardPassword : phoneNorm!;
            var newUser = new User
            {
                Username = uName,
                PhoneNumber = phoneNorm,
                Email = email,
                PasswordHash = Hasher.HashPassword(null!, pwd),
                Role = "Guard",
                AssignedProperty = assignedProperty,
                AssignedPropertyId = assignedPropertyId,
                Region = string.IsNullOrWhiteSpace(regionName) ? null : regionName,
                WorkId = wid,
                OrganizationId = orgId,
                MustChangePassword = false
            };
            _db.Users.Add(newUser);
            await _db.SaveChangesAsync();
            RememberGuard(newUser, phoneNorm!, assignedProperty ?? string.Empty, regionName);
            var propertyNote = assignedProperty != null
                ? $"created for property {assignedProperty}"
                : "created with no property assigned yet";
            await OpsSupport.LogAuditAsync(_db, Actor, "Administration", "Guard Created",
                $"Guard {uName} {propertyNote}");
            var assignLater = assignedProperty == null
                ? " No property or property has been assigned yet; you can assign one later."
                : "";
            TempData["Success"] = "Guard '" + uName + "' created. Login: username '" + uName + "' and phone '" + phoneNorm + "'." + assignLater + " Assign their first shift on the Roster.";
            return RedirectToAction(nameof(Guards));
        }

        private async Task PopulateGuardLookupsAsync()
        {
            var orgId = OrgId;
            ViewBag.AvailableRegions = await _db.Regions.Where(r => r.OrganizationId == orgId && r.IsActive).OrderBy(r => r.Name).ToListAsync();
            ViewBag.AvailableZones = await _db.Zones.Where(z => z.OrganizationId == orgId).OrderBy(z => z.Name).ToListAsync();
            ViewBag.AvailableProperties = await _db.Properties.Include(s => s.Zone).Where(s => s.OrganizationId == orgId).OrderBy(s => s.Name).ToListAsync();
        }

        // ---- 5. Supervisors ------------------------------------------------------------

        [Authorize(Roles = "OpsAdmin")]
        [HttpGet("Supervisors")]
        public async Task<IActionResult> Supervisors(string? q, string? propertyId)
        {
            Nav("supervisors");
            var orgId = OrgId;
            var supers = await _db.Users.AsNoTracking()
                .Include(u => u.SupervisorRegions).ThenInclude(sr => sr.Region)
                .Include(u => u.SupervisorZones).ThenInclude(sz => sz.Zone)
                .Where(u => u.Role == "Supervisor" && u.OrganizationId == orgId)
                .OrderBy(u => u.Username ?? u.Email)
                .ToListAsync();
            var allProps = await _db.Properties.AsNoTracking().Include(s => s.Zone)
                .Where(s => s.OrganizationId == orgId).OrderBy(s => s.Name).ToListAsync();
            var supIds = supers.Select(s => s.Id).ToList();
            var kinIds = (await _db.GuardNextOfKin.AsNoTracking().Where(k => supIds.Contains(k.UserId)).Select(k => k.UserId).ToListAsync()).ToHashSet();
            var supLinks = await SupervisorManagement.LinksAsync(_db, orgId);
            var rows = supers.Select(s =>
            {
                // NAN-47: one list of every property this supervisor is linked to (all supervisors equal, ticked-only cover).
                // A property they got from a zone or region they hold carries a "via <zone>" label.
                var myLinks = supLinks.Where(l => l.SupervisorUserId == s.Id).Select(l => l.PropertyId).ToHashSet();
                var heldZones = s.SupervisorZones.Where(sz => sz.Zone != null).GroupBy(sz => sz.ZoneId).ToDictionary(g => g.Key, g => g.First().Zone.Name);
                var heldRegions = s.SupervisorRegions.Where(sr => sr.Region != null).GroupBy(sr => sr.RegionId).ToDictionary(g => g.Key, g => g.First().Region.Name);
                var linked = allProps.Where(x => x.SupervisorUserId == s.Id || myLinks.Contains(x.Id))
                    .Select(x => (Id: x.Id, Name: x.Name, Zone: x.Zone?.Name,
                        Via: x.ZoneId is int zid ? ZoneCoverage.ViaLabel(zid, x.Zone?.ParentZoneId, x.Zone?.RegionId, heldZones, heldRegions) : null))
                    .ToList();
                return new OpsSupervisorRow
                {
                    User = s,
                    Regions = s.SupervisorRegions.Select(sr => sr.Region?.Name ?? "(unnamed region)").Where(n => n.Length > 0).Distinct().OrderBy(n => n).ToList(),
                    Zones = s.SupervisorZones.Select(sz => sz.Zone?.Name ?? "(unnamed zone)").Where(n => n.Length > 0).Distinct().OrderBy(n => n).ToList(),
                    HeldZones = heldZones.Select(kv => (kv.Key, kv.Value)).OrderBy(x => x.Value).ToList(),
                    HeldRegions = heldRegions.Select(kv => (kv.Key, kv.Value)).OrderBy(x => x.Value).ToList(),
                    Properties = linked.Select(m => m.Name).OrderBy(n => n).ToList(),
                    Linked = linked, CoveredIds = linked.Select(x => x.Id).ToHashSet(), HasKin = kinIds.Contains(s.Id)
                };
            }).ToList();
            // Property filter: "0" = supervisors who cover nothing, an id = supervisors linked to that property.
            if (propertyId == "0") rows = rows.Where(r => r.CoveredIds.Count == 0).ToList();
            else if (int.TryParse(propertyId, out var filterPid) && filterPid > 0) rows = rows.Where(r => r.CoveredIds.Contains(filterPid)).ToList();
            if (!string.IsNullOrWhiteSpace(q))
            {
                var term = q.Trim().ToLower();
                rows = rows.Where(r =>
                    (r.User.Username ?? "").ToLower().Contains(term) || (r.User.Email ?? "").ToLower().Contains(term) ||
                    (r.User.PhoneNumber ?? "").Contains(term) ||
                    r.Linked.Any(m => m.Name.ToLower().Contains(term))).ToList();
            }
            // NAN-47: zones, clusters and regions for "Give a zone", and new properties waiting for Ops to pick zone supervisors.
            ViewBag.GiveZones = OpsPropertiesController.ZoneOptions(await _db.Zones.AsNoTracking().Include(z => z.ParentZone).Where(z => z.OrganizationId == orgId).ToListAsync())
                .Select(z => (z.Id, OpsPropertiesController.ZoneLabel(z) + (z.ParentZoneId != null ? " (cluster)" : ""))).ToList();
            ViewBag.GiveRegions = await _db.Regions.AsNoTracking().Where(r => r.OrganizationId == orgId && r.IsActive).OrderBy(r => r.Name).Select(r => new ValueTuple<int, string>(r.Id, r.Name)).ToListAsync();
            ViewBag.WaitingPrompts = await _db.AdminNotifications.AsNoTracking()
                .Where(n => n.OrganizationId == orgId && n.Type == ZoneCoverage.PromptType && n.ReadAt == null)
                .OrderByDescending(n => n.CreatedAt).Select(n => new ValueTuple<string, string>(n.Message, n.Link ?? "")).ToListAsync();
            ViewBag.Query = q;
            ViewBag.PropertyFilter = propertyId;
            ViewBag.Properties = allProps.Select(p => (p.Id, p.Name)).ToList();
            return View(rows);
        }

        private Task<User?> FindOrgSupervisorAsync(int id) =>
            _db.Users.FirstOrDefaultAsync(u => u.Id == id && u.Role == "Supervisor" && u.OrganizationId == OrgId);

        private IActionResult SupBack(string? returnUrl) =>
            !string.IsNullOrEmpty(returnUrl) && Url.IsLocalUrl(returnUrl) ? LocalRedirect(returnUrl) : RedirectToAction(nameof(Supervisors));

        private static string Joined(IEnumerable<string> msgs) { var s = string.Join(" ", msgs); return s.Length > 700 ? s[..700] + "â€¦" : s; }

        /// <summary>Allocate one or many supervisors to one or many properties: every supervisor is added as an equal supervisor (nobody is replaced).</summary>
        [Authorize(Roles = "OpsAdmin")]
        [HttpPost("Supervisors/Allocate")]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> AllocateSupervisors(int[]? supervisorUserIds, int[]? propertyIds, string? returnUrl)
        {
            var orgId = OrgId;
            var supIds = (supervisorUserIds ?? Array.Empty<int>()).Distinct().ToList();
            var propIds = (propertyIds ?? Array.Empty<int>()).Where(i => i > 0).Distinct().ToList();
            if (supIds.Count == 0) { TempData["Error"] = "Choose at least one supervisor."; return SupBack(returnUrl); }
            if (propIds.Count == 0) { TempData["Error"] = "Choose at least one property."; return SupBack(returnUrl); }
            var sups = await _db.Users.Where(u => u.Role == "Supervisor" && u.OrganizationId == orgId && supIds.Contains(u.Id)).ToListAsync();
            var props = await _db.Properties.Where(p => p.OrganizationId == orgId && propIds.Contains(p.Id)).ToListAsync();
            if (sups.Count == 0 || props.Count == 0) { TempData["Error"] = "Supervisor or property not found in your organisation."; return SupBack(returnUrl); }
            var ok = new List<string>(); var bad = new List<string>();
            foreach (var s in sups)
                foreach (var p in props)
                {
                    var r = await SupervisorManagement.AllocateAsync(_db, s, p, Actor);
                    var label = sups.Count > 1 ? (s.Username ?? s.Email) + " â†’ " + r.Message : r.Message;
                    (r.Ok ? ok : bad).Add(label);
                }
            await _db.SaveChangesAsync();
            if (ok.Count > 0) TempData["Success"] = Joined(ok);
            if (bad.Count > 0) TempData["Error"] = Joined(bad);
            return SupBack(returnUrl);
        }

        /// <summary>Remove a supervisor's link to one property.</summary>
        [Authorize(Roles = "OpsAdmin")]
        [HttpPost("Supervisors/Remove")]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> RemoveSupervisor(int supervisorUserId, int propertyId, string? returnUrl)
        {
            var sup = await FindOrgSupervisorAsync(supervisorUserId);
            var prop = await _db.Properties.FirstOrDefaultAsync(p => p.Id == propertyId && p.OrganizationId == OrgId);
            if (sup == null || prop == null) { TempData["Error"] = "Supervisor or property not found in your organisation."; return SupBack(returnUrl); }
            var r = SupervisorManagement.Remove(_db, sup, prop, Actor);
            if (r.Ok) await _db.SaveChangesAsync();
            TempData[r.Ok ? "Success" : "Error"] = r.Message;
            return SupBack(returnUrl);
        }

        /// <summary>Bulk remove: the selected supervisors from one property.</summary>
        [Authorize(Roles = "OpsAdmin")]
        [HttpPost("Supervisors/RemoveMany")]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> RemoveSupervisors(int[]? supervisorUserIds, int[]? propertyIds, string? returnUrl)
        {
            var orgId = OrgId;
            var supIds = (supervisorUserIds ?? Array.Empty<int>()).Distinct().ToList();
            var propId = (propertyIds ?? Array.Empty<int>()).FirstOrDefault(i => i > 0);
            if (supIds.Count == 0 || propId == 0) { TempData["Error"] = "Choose supervisors and a property."; return SupBack(returnUrl); }
            var prop = await _db.Properties.FirstOrDefaultAsync(p => p.Id == propId && p.OrganizationId == orgId);
            var sups = await _db.Users.Where(u => u.Role == "Supervisor" && u.OrganizationId == orgId && supIds.Contains(u.Id)).ToListAsync();
            if (prop == null || sups.Count == 0) { TempData["Error"] = "Supervisor or property not found in your organisation."; return SupBack(returnUrl); }
            int removed = 0;
            foreach (var s in sups) if (SupervisorManagement.Remove(_db, s, prop, Actor).Ok) removed++;
            if (removed > 0) await _db.SaveChangesAsync();
            TempData[removed > 0 ? "Success" : "Error"] = removed > 0 ? $"{removed} supervisor(s) removed from {prop.Name}." : $"None of the selected supervisors were directly in charge of {prop.Name}.";
            return SupBack(returnUrl);
        }

        private void FillSupUrls(SupervisorEditVm vm, string? returnUrl)
        {
            var id = vm.User.Id;
            vm.ReturnUrl = !string.IsNullOrEmpty(returnUrl) && Url.IsLocalUrl(returnUrl) ? returnUrl : "/Ops/Supervisors";
            vm.EditUrl = $"/Ops/Supervisors/{id}/Edit";
            vm.ResetUrl = $"/Ops/Supervisors/{id}/ResetPassword";
            vm.RemoveUrl = "/Ops/Supervisors/Remove";
        }

        [Authorize(Roles = "OpsAdmin")]
        [HttpGet("Supervisors/{id:int}/Edit")]
        public async Task<IActionResult> SupervisorEdit(int id, string? returnUrl, bool partial = false)
        {
            Nav("supervisors");
            var sup = await FindOrgSupervisorAsync(id);
            if (sup == null) return NotFound();
            var vm = await SupervisorManagement.BuildEditVmAsync(_db, sup, OrgId);
            FillSupUrls(vm, returnUrl);
            Response.Headers["Cache-Control"] = "no-store";
            return partial ? PartialView("~/Views/Shared/_SupervisorEditForm.cshtml", vm) : View("SupervisorEdit", vm);
        }

        [Authorize(Roles = "OpsAdmin")]
        [HttpPost("Supervisors/{id:int}/Edit")]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> SupervisorEdit(int id, string? phone, string? email, [Microsoft.AspNetCore.Mvc.Bind(Prefix = "nok")] NextOfKinInput? nok, string? returnUrl)
        {
            Nav("supervisors");
            var sup = await FindOrgSupervisorAsync(id);
            if (sup == null) return NotFound();
            var (errors, changed) = await SupervisorManagement.UpdateContactAsync(_db, sup, phone, email);
            string? nokSummary = null;
            if (errors.Count == 0)
            {
                var (nokErrors, summary) = await SupervisorManagement.SaveNextOfKinAsync(_db, sup, nok ?? new NextOfKinInput(), Actor);
                errors.AddRange(nokErrors);
                nokSummary = summary;
            }
            if (errors.Count > 0)
            {
                _db.ChangeTracker.Clear();
                var fresh = await FindOrgSupervisorAsync(id);
                var vm = await SupervisorManagement.BuildEditVmAsync(_db, fresh!, OrgId);
                vm.Phone = phone; vm.Email = email; vm.Errors = errors;
                if (nok != null) { nok.NationalIdNumber = null; vm.Nok = nok; }
                FillSupUrls(vm, returnUrl);
                return View("SupervisorEdit", vm);
            }
            if (changed.Count > 0)
                SupervisorManagement.Audit(_db, sup, Actor, "Supervisor Details Updated", $"{sup.Username ?? sup.Email}: {string.Join(", ", changed)} updated (values not logged)");
            await _db.SaveChangesAsync();
            var did = changed.Concat(nokSummary != null ? new[] { nokSummary } : Array.Empty<string>()).ToList();
            TempData["Success"] = did.Count == 0 ? "No changes to save." : $"Saved for {sup.Username ?? sup.Email}: {string.Join(", ", did)}.";
            return SupBack(returnUrl);
        }

        [Authorize(Roles = "OpsAdmin")]
        [HttpPost("Supervisors/{id:int}/ResetPassword")]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> SupervisorResetPassword(int id, string? returnUrl)
        {
            var sup = await FindOrgSupervisorAsync(id);
            if (sup == null) return NotFound();
            var temp = SupervisorManagement.ResetPassword(sup);
            SupervisorManagement.Audit(_db, sup, Actor, "Supervisor Password Reset", $"Temporary password issued for supervisor {sup.Username ?? sup.Email}; must change at next sign-in");
            await _db.SaveChangesAsync();
            TempData["TempPasswordFor"] = sup.Username ?? sup.Email;
            TempData["TempPassword"] = temp;
            return SupBack(returnUrl);
        }

        // ---- 6. Patrols ----------------------------------------------------------------

        [Authorize(Roles = "OpsAdmin")]
        [HttpGet("Patrols/Today")]
        public async Task<IActionResult> Patrols(int? regionId, int? zoneId, int? propertyId, string? status)
        {
            Nav("patrols");
            var orgId = OrgId;
            var fromUtc = OpsSupport.TodayUtcStartEat();
            var toUtc = OpsSupport.TodayUtcEndEat();
            var properties = await OpsSupport.OrgPropertiesAsync(_db, orgId);
            IEnumerable<Property> filtered = properties;
            if (regionId == 0) filtered = filtered.Where(s => s.ZoneId == null || s.Zone?.RegionId == null);
            else if (regionId is int rid) filtered = filtered.Where(s => s.Zone?.RegionId == rid);
            if (zoneId == 0) filtered = filtered.Where(s => s.ZoneId == null);
            else if (zoneId is int zid) filtered = filtered.Where(s => s.ZoneId == zid);
            if (propertyId is int sid) filtered = filtered.Where(s => s.Id == sid);
            var propertyIds = filtered.Select(s => s.Id).ToList();

            var rounds = await _db.PatrolRounds.AsNoTracking()
                .Include(r => r.Property)
                .Include(r => r.Scans)
                .Where(r => propertyIds.Contains(r.PropertyId)
                    && (r.StartedAt ?? r.ScheduledFor ?? r.FinishedAt) >= fromUtc
                    && (r.StartedAt ?? r.ScheduledFor ?? r.FinishedAt) < toUtc)
                .OrderByDescending(r => r.StartedAt ?? r.ScheduledFor ?? r.FinishedAt)
                .ToListAsync();
            if (!string.IsNullOrWhiteSpace(status))
                rounds = rounds.Where(r => r.Status == status).ToList();

            ViewBag.Regions = await _db.Regions.AsNoTracking().Where(r => r.OrganizationId == orgId).OrderBy(r => r.Name).ToListAsync();
            ViewBag.Zones = await _db.Zones.AsNoTracking().Where(z => z.OrganizationId == orgId).OrderBy(z => z.Name).ToListAsync();
            ViewBag.Properties = properties;
            ViewBag.RegionId = regionId;
            ViewBag.ZoneId = zoneId;
            ViewBag.PropertyId = propertyId;
            ViewBag.Status = status;
            ViewBag.Today = KenyaTime.Today();
            ViewBag.MissedLate = rounds.Count(r => PatrolService.ProblemStatuses.Contains(r.Status));
            ViewBag.InProgress = rounds.Count(r => r.Status == PatrolService.InProgress);
            ViewBag.Completed = rounds.Count(r => r.Status == PatrolService.Completed || r.Status == "Late");
            return View(rounds);
        }

        // ---- 7. Incidents / OB ---------------------------------------------------------

        [Authorize(Roles = "OpsAdmin")]
        [HttpGet("Incidents")]
        public async Task<IActionResult> Incidents(string? q, string? status, string? priority, string? category, int? propertyId, DateTime? from, DateTime? to)
        {
            Nav("incidents");
            var orgId = OrgId;
            var query = ObPropertyLocation.WithPlace(_db.DigitalOB.AsNoTracking())
                .Where(o => o.Property != null && o.Property.OrganizationId == orgId);
            if (!string.IsNullOrWhiteSpace(status)) query = query.Where(o => o.Status == status);
            if (!string.IsNullOrWhiteSpace(priority)) query = query.Where(o => o.Priority == priority);
            if (!string.IsNullOrWhiteSpace(category)) query = query.Where(o => o.IncidentType == category);
            if (propertyId is int sid) query = query.Where(o => o.PropertyId == sid);
            if (from is DateTime f) query = query.Where(o => o.Timestamp >= f.Date.AddHours(-3));
            if (to is DateTime t) query = query.Where(o => o.Timestamp < t.Date.AddDays(1).AddHours(-3));
            if (!string.IsNullOrWhiteSpace(q))
            {
                var s = q.Trim();
                query = query.Where(o => (o.Description != null && o.Description.Contains(s)) || o.GuardId.Contains(s) || o.IncidentType.Contains(s)
                    || (o.Property != null && o.Property.Name.Contains(s)));
            }
            var items = await query.OrderByDescending(o => o.Timestamp).Take(300).ToListAsync();
            ViewBag.Q = q; ViewBag.Status = status; ViewBag.Priority = priority; ViewBag.Category = category;
            ViewBag.PropertyId = propertyId; ViewBag.From = from; ViewBag.To = to;
            ViewBag.Properties = await _db.Properties.AsNoTracking().Where(s => s.OrganizationId == orgId).OrderBy(s => s.Name).ToListAsync();
            ViewBag.Categories = await _db.DigitalOB.AsNoTracking().Select(o => o.IncidentType).Distinct().OrderBy(x => x).ToListAsync();
            ViewBag.OpenCount = items.Count(o => o.Status != "Resolved");
            return View(items);
        }

        [Authorize(Roles = "OpsAdmin")]
        [HttpGet("Incidents/{id:int}")]
        public async Task<IActionResult> IncidentDetail(int id)
        {
            Nav("incidents");
            var entry = await FindObAsync(id);
            if (entry == null) return NotFound();
            ViewBag.Timeline = await _db.IncidentUpdates.AsNoTracking()
                .Where(u => u.DigitalOBId == id)
                .OrderBy(u => u.CreatedAt)
                .ToListAsync();
            ViewBag.Supervisors = await _db.Users.AsNoTracking()
                .Where(u => u.Role == "Supervisor" && u.OrganizationId == OrgId)
                .OrderBy(u => u.Username ?? u.Email)
                .Select(u => u.Username ?? u.Email ?? RefLabels.NoName)
                .ToListAsync();
            return View(entry);
        }

        [Authorize(Roles = "OpsAdmin")]
        [HttpPost("Incidents/{id:int}/Assign")]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> IncidentAssign(int id, string? assignedSupervisor)
        {
            var entry = await FindObAsync(id);
            if (entry == null) return NotFound();
            if (string.Equals(entry.Status, "Resolved", StringComparison.OrdinalIgnoreCase))
            {
                TempData["Error"] = "This incident is already resolved. Reopen it before changing assignment.";
                return RedirectToAction(nameof(IncidentDetail), new { id });
            }
            entry.AssignedSupervisor = string.IsNullOrWhiteSpace(assignedSupervisor) ? null : assignedSupervisor.Trim();
            entry.Status = (entry.AssignedSupervisor != null || (entry.AssignedGuardId != null && entry.GuardStatus != "Resolved")) ? "Assigned" : "Open";
            entry.LastAdminActionAt = DateTime.UtcNow;
            await CriticalIncidents.AddTimelineAsync(_db, entry, Actor, "Admin", "Update",
                entry.AssignedSupervisor != null ? $"Assigned to supervisor {entry.AssignedSupervisor}." : "Supervisor assignment cleared.");
            AuditTrail.Add(_db, "Incident", AuditTrail.ObAction(entry.EntryType, "updated"), Actor, $"{RefLabels.Ob(entry)} assignment saved", "Success", entry.Property?.OrganizationId, entry.PropertyId);
            await _db.SaveChangesAsync();
            TempData["Success"] = entry.Status == "Assigned" ? "Incident assigned." : "Assignment cleared.";
            return RedirectToAction(nameof(IncidentDetail), new { id });
        }

        [Authorize(Roles = "OpsAdmin")]
        [HttpPost("Incidents/{id:int}/Resolve")]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> IncidentResolve(int id, string? resolutionNotes, IFormFile? resolutionPhoto)
        {
            var entry = await FindObAsync(id);
            if (entry == null) return NotFound();
            if (string.Equals(entry.Status, "Resolved", StringComparison.OrdinalIgnoreCase))
            {
                TempData["Error"] = "This incident was already resolved.";
                return RedirectToAction(nameof(IncidentDetail), new { id });
            }
            if (!CriticalIncidents.CanResolve(User, entry))
            {
                TempData["Error"] = CriticalIncidents.OnlyAdminResolves;
                return RedirectToAction(nameof(IncidentDetail), new { id });
            }
            var notes = string.IsNullOrWhiteSpace(resolutionNotes) ? entry.ResolutionNotes : resolutionNotes.Trim();
            if (string.IsNullOrWhiteSpace(notes))
            {
                TempData["Error"] = "Add a resolution note to resolve this incident.";
                return RedirectToAction(nameof(IncidentDetail), new { id });
            }
            var now = DateTime.UtcNow;
            var (photo, photoErr) = await IncidentVerification.SavePhotoAsync(_uploads, resolutionPhoto, now, "Resolved by " + CheckInPhoto.Pretty(CriticalIncidents.NameOf(User)));
            if (photoErr != null)
            {
                TempData["Error"] = photoErr;
                return RedirectToAction(nameof(IncidentDetail), new { id });
            }
            var by = EmergencyExitService.Trunc(Actor, 120);
            entry.ResolutionNotes = notes;
            entry.Status = "Resolved";
            entry.ResolvedAt = now;
            entry.GuardStatus = "Resolved";
            entry.GuardResolvedAt = now;
            IncidentVerification.MarkResolved(entry, by, now, photo);
            entry.LastAdminActionAt = now;
            await _db.SaveChangesAsync();
            try
            {
                await CriticalIncidents.AddTimelineAsync(_db, entry, Actor, "Admin", "Resolved", notes, photo);
                AuditTrail.Add(_db, "Incident", AuditTrail.ObAction(entry.EntryType, "resolved"), Actor, $"{RefLabels.Ob(entry)} resolved: {notes}", "Success", entry.Property?.OrganizationId, entry.PropertyId);
                await _db.SaveChangesAsync();
            }
            catch (Exception ex) { _logger.LogWarning(ex, "Resolve timeline failed for OB #{Id}; status was already saved as Resolved", id); }
            try { await IncidentVerification.OnResolvedAsync(_db, _email, _logger, entry, Actor); }
            catch (Exception ex) { _logger.LogWarning(ex, "OnResolved hook failed for OB #{Id}", id); }
            TempData["Success"] = "Incident resolved.";
            return RedirectToAction(nameof(IncidentDetail), new { id });
        }

        [Authorize(Roles = "OpsAdmin")]
        [HttpPost("Incidents/{id:int}/Reopen")]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> IncidentReopen(int id, string? note)
        {
            var entry = await FindObAsync(id);
            if (entry == null) return NotFound();
            if (!string.Equals(entry.Status, "Resolved", StringComparison.OrdinalIgnoreCase))
            {
                TempData["Error"] = "This incident is not resolved.";
                return RedirectToAction(nameof(IncidentDetail), new { id });
            }
            var newStatus = (!string.IsNullOrWhiteSpace(entry.AssignedSupervisor) || !string.IsNullOrWhiteSpace(entry.AssignedAdmin) || !string.IsNullOrWhiteSpace(entry.AssignedGuardId))
                ? "Assigned" : "Open";
            entry.Status = newStatus;
            entry.ResolvedAt = null;
            entry.ResolvedBy = null;
            entry.VerificationStatus = IncidentVerification.Reopened;
            entry.ReopenCount += 1;
            entry.LastAdminActionAt = DateTime.UtcNow;
            await CriticalIncidents.AddTimelineAsync(_db, entry, Actor, "Admin", "Reopened", note);
            AuditTrail.Add(_db, "Incident", AuditTrail.ObAction(entry.EntryType, "updated"), Actor, $"{RefLabels.Ob(entry)} reopened", "Success", entry.Property?.OrganizationId, entry.PropertyId);
            await _db.SaveChangesAsync();
            TempData["Success"] = "Incident reopened.";
            return RedirectToAction(nameof(IncidentDetail), new { id });
        }

        private Task<DigitalOB?> FindObAsync(int id) =>
            ObPropertyLocation.WithPlace(_db.DigitalOB).FirstOrDefaultAsync(d => d.Id == id && d.Property != null && d.Property.OrganizationId == OrgId);

        // ---- 8. Attendance -------------------------------------------------------------

        [Authorize(Roles = "OpsAdmin")]
        [HttpGet("Attendance")]
        public async Task<IActionResult> Attendance(int? propertyId, bool assisted = false)
        {
            Nav("attendance");
            var orgId = OrgId;
            // Live board: only open check-ins, any start date. History (all / late / missed) lives on Reports > Attendance.
            var q = _db.Attendance.AsNoTracking().Include(a => a.Property)
                .Where(a => a.CheckOutTimestamp == null && a.Property != null && a.Property.OrganizationId == orgId);
            if (propertyId is int sid) q = q.Where(a => a.PropertyId == sid);
            if (assisted) q = q.Where(a => a.AssistedByUserId != null);
            var rows = await q.OrderBy(a => a.Property!.Name).ThenBy(a => a.Timestamp).Take(500).ToListAsync();
            // Assisted check-ins and check-outs in the last 7 days (site manager or supervisor helped on their own phone).
            var since = DateTime.UtcNow.AddDays(-7);
            var rq = _db.Attendance.AsNoTracking().Include(a => a.Property)
                .Where(a => a.Property != null && a.Property.OrganizationId == orgId && a.Timestamp >= since && (a.AssistedByUserId != null || a.CheckOutAssistedByUserId != null));
            if (propertyId is int sid2) rq = rq.Where(a => a.PropertyId == sid2);
            var recentAssisted = await rq.OrderByDescending(a => a.Timestamp).Take(100).ToListAsync();
            ViewBag.RecentAssisted = recentAssisted;
            ViewBag.Assist = await AssistedCheckIn.MarksAsync(_db, rows.Concat(recentAssisted));
            ViewBag.AssistedOnly = assisted;
            ViewBag.PropertyId = propertyId;
            ViewBag.SubmittedHandoverIds = await AttendanceSignOut.SubmittedOutgoingIdsAsync(_db, rows.Select(a => a.Id));
            ViewBag.UnacceptedIncomingIds = await AttendanceSignOut.UnacceptedIncomingIdsAsync(_db, rows.Select(a => a.Id));
            ViewBag.Properties = await _db.Properties.AsNoTracking().Where(s => s.OrganizationId == orgId).OrderBy(s => s.Name).ToListAsync();
            // NAN-43: open check-ins past the on-duty rule (OnDuty) are stale (forgotten sign-outs): still listed so Ops can close them, but not counted as on duty.
            ViewBag.OnShift = rows.Count(a => OnDuty.IsOpen(a));
            ViewBag.Org = await ShiftExtension.OrgAsync(_db, orgId);
            return View(rows);
        }

        /// <summary>Operations admin signs out a guard who forgot to sign out. Time is now, marked as staff.</summary>
        [Authorize(Roles = "OpsAdmin")]
        [HttpPost("Attendance/SignOut")]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> SignOutGuard(int id, string? reason)
        {
            var orgId = OrgId;
            var att = await _db.Attendance.Include(a => a.Property)
                .FirstOrDefaultAsync(a => a.Id == id && a.Property != null && a.Property.OrganizationId == orgId);
            if (att == null)
            {
                TempData["Error"] = "That check-in is not in your organisation.";
                return RedirectToAction(nameof(Attendance));
            }
            var (ok, msg) = await AttendanceSignOut.CloseForgottenAsync(_db, _logger, att, Actor, reason);
            TempData[ok ? "Success" : "Error"] = msg;
            return RedirectToAction(nameof(Attendance));
        }

        // ---- 9. Clients & properties --------------------------------------------------------

        /// <summary>NAN-33: Clients is now the Clients tab on the Properties item.</summary>
        [Authorize(Roles = "OpsAdmin")]
        [HttpGet("Clients")]
        public IActionResult ClientsRedirect() => Redirect("/Ops/Properties/Clients");

        [Authorize(Roles = "OpsAdmin")]
        [HttpGet("Properties/Clients")]
        public async Task<IActionResult> Clients()
        {
            Nav("clients");
            var orgId = OrgId;
            var clients = await _db.Users.AsNoTracking()
                .Where(u => u.Role == "Client" && u.OrganizationId == orgId)
                .OrderBy(u => u.Email ?? u.Username)
                .ToListAsync();
            var properties = await _db.Properties.AsNoTracking()
                .Include(s => s.Zone)!.ThenInclude(z => z!.Region)
                .Where(s => s.OrganizationId == orgId)
                .OrderBy(s => s.Name)
                .ToListAsync();
            var rows = new List<OpsClientRow>();
            foreach (var c in clients)
            {
                var keys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                if (!string.IsNullOrWhiteSpace(c.Username)) keys.Add(c.Username.Trim());
                if (!string.IsNullOrWhiteSpace(c.Email)) keys.Add(c.Email.Trim());
                keys.Add(c.Id.ToString());
                var theirs = properties.Where(s =>
                    s.ClientUserId == c.Id ||
                    (!string.IsNullOrWhiteSpace(c.AssignedProperty) && string.Equals(s.Name, c.AssignedProperty, StringComparison.OrdinalIgnoreCase))
                ).ToList();
                rows.Add(new OpsClientRow { User = c, Properties = theirs });
            }
            var linkedIds = rows.SelectMany(r => r.Properties.Select(s => s.Id)).ToHashSet();
            ViewBag.UnlinkedProperties = properties.Where(s => !linkedIds.Contains(s.Id)).ToList();
            return View(rows);
        }

        // ---- 10. Reports ---------------------------------------------------------------

        /// <summary>Ops presets: SavedReport rows in this org, owned by the current user, ReportType prefixed "ops:".</summary>
        private IQueryable<SavedReport> MyOpsPresets()
        {
            var orgId = OrgId;
            var me = Actor;
            return _db.SavedReports.Where(s => s.OrganizationId == orgId && s.CreatedBy == me && s.ReportType.StartsWith(OpsReportRunner.PresetPrefix));
        }

        [Authorize(Roles = "OpsAdmin")]
        [HttpGet("Reports")]
        public async Task<IActionResult> Reports(string? type, DateTime? from, DateTime? to, int? propertyId, int? zoneId, int? regionId, string? guard, string? status, string? kind, int? days, string? view, int? saved)
        {
            Nav("reports");
            string? presetName = null;
            if (saved is int sid)
            {
                var preset = await MyOpsPresets().AsNoTracking().FirstOrDefaultAsync(s => s.Id == sid);
                if (preset == null)
                {
                    TempData["Error"] = "Saved report not found.";
                    return RedirectToAction(nameof(Reports));
                }
                presetName = preset.Name;
                type = preset.ReportType.Substring(OpsReportRunner.PresetPrefix.Length);
                OpsReportRunner.OpsFilters f;
                try { f = System.Text.Json.JsonSerializer.Deserialize<OpsReportRunner.OpsFilters>(preset.FiltersJson) ?? new(); }
                catch { f = new(); }
                from = f.From; to = f.To; propertyId = f.PropertyId; zoneId = f.ZoneId; regionId = f.RegionId;
                guard = f.Guard; status = f.Status; kind = f.Kind; days = f.Days; view = f.View ?? view;
            }
            var result = await OpsReportRunner.RunAsync(_db, type, from, to, propertyId, zoneId, regionId, guard, status, kind, days, view, _config);
            ViewBag.Defs = OpsReportRunner.Defs;
            ViewBag.Presets = await MyOpsPresets().AsNoTracking().OrderBy(s => s.Name).ToListAsync();
            ViewBag.PresetName = presetName;
            ViewBag.PresetId = presetName != null ? saved : null;
            return View(result);
        }

        [Authorize(Roles = "OpsAdmin")]
        [HttpGet("Reports/Csv")]
        public async Task<IActionResult> ReportsCsv(string? type, DateTime? from, DateTime? to, int? propertyId, int? zoneId, int? regionId, string? guard, string? status, string? kind, int? days, string? view)
        {
            var result = await OpsReportRunner.RunAsync(_db, type, from, to, propertyId, zoneId, regionId, guard, status, kind, days, view, _config);
            var csv = OpsReportRunner.ToCsv(result);
            var name = $"ops-{result.Type}-{KenyaTime.Today():yyyyMMdd}.csv";
            return File(System.Text.Encoding.UTF8.GetBytes(csv), "text/csv; charset=utf-8", name);
        }

        /// <summary>NAN7: same rows and filters as Reports/Csv, as a PDF.</summary>
        [Authorize(Roles = "OpsAdmin")]
        [HttpGet("Reports/Pdf")]
        public async Task<IActionResult> ReportsPdf(string? type, DateTime? from, DateTime? to, int? propertyId, int? zoneId, int? regionId, string? guard, string? status, string? kind, int? days, string? view)
        {
            var result = await OpsReportRunner.RunAsync(_db, type, from, to, propertyId, zoneId, regionId, guard, status, kind, days, view, _config);
            return ReportPdf.FromCsvText(OpsReportRunner.ToCsv(result), $"ops-{result.Type}-{KenyaTime.Today():yyyyMMdd}.csv",
                await ReportPdf.OrgNameAsync(_db, User), result.Def.Title, ReportPdf.Range(result.From, result.To));
        }

        [Authorize(Roles = "OpsAdmin")]
        [HttpPost("Reports/Save")]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> ReportsSave(string? name, string? type, DateTime? from, DateTime? to, int? propertyId, int? zoneId, int? regionId, string? guard, string? status, string? kind, int? days, string? view)
        {
            var orgId = OrgId;
            if (string.IsNullOrWhiteSpace(type) || !OpsReportRunner.Defs.ContainsKey(type)) type = "incidents";
            var back = new { type, from = from?.ToString("yyyy-MM-dd"), to = to?.ToString("yyyy-MM-dd"), propertyId, zoneId, regionId, guard, status, kind, days, view };
            var clean = (name ?? "").Trim();
            if (clean.Length == 0 || clean.Length > 120)
            {
                TempData["Error"] = "Enter a report name (1-120 characters).";
                return RedirectToAction(nameof(Reports), back);
            }
            if (orgId <= 0)
            {
                TempData["Error"] = "Your account has no organisation; cannot save.";
                return RedirectToAction(nameof(Reports), back);
            }
            // Validate ids belong to this org (tenant filters apply) so a preset cannot carry another org's ids.
            if (propertyId is int s0 && !await _db.Properties.AnyAsync(x => x.Id == s0 && x.OrganizationId == orgId)) propertyId = null;
            if (zoneId is int z0 && !await _db.Zones.AnyAsync(x => x.Id == z0 && x.OrganizationId == orgId)) zoneId = null;
            if (regionId is int r0 && !await _db.Regions.AnyAsync(x => x.Id == r0 && x.OrganizationId == orgId)) regionId = null;

            var filters = System.Text.Json.JsonSerializer.Serialize(new OpsReportRunner.OpsFilters
            {
                From = from, To = to, PropertyId = propertyId, ZoneId = zoneId, RegionId = regionId,
                Guard = string.IsNullOrWhiteSpace(guard) ? null : guard.Trim(), Status = string.IsNullOrWhiteSpace(status) ? null : status,
                Kind = string.IsNullOrWhiteSpace(kind) ? null : kind, Days = days, View = string.IsNullOrWhiteSpace(view) ? null : view.Trim()
            });
            var sameName = await _db.SavedReports.FirstOrDefaultAsync(x => x.OrganizationId == orgId && x.Name == clean);
            var me = Actor;
            if (sameName != null && (sameName.CreatedBy != me || !sameName.ReportType.StartsWith(OpsReportRunner.PresetPrefix)))
            {
                TempData["Error"] = $"A saved report named \"{clean}\" already exists in your organisation. Choose another name.";
                return RedirectToAction(nameof(Reports), back);
            }
            var preset = sameName;
            if (preset == null)
            {
                preset = new SavedReport { OrganizationId = orgId, Name = clean, CreatedBy = me, CreatedAt = DateTime.UtcNow };
                _db.SavedReports.Add(preset);
            }
            preset.ReportType = OpsReportRunner.PresetPrefix + type;
            preset.FiltersJson = filters;
            preset.Columns = string.Join(",", OpsReportRunner.Defs[type].Cols.Where(c => c.Default).Select(c => c.Key));
            await _db.SaveChangesAsync();
            await OpsSupport.LogAuditAsync(_db, me, "Reports", "Save Ops report preset", $"{clean} ({OpsReportRunner.Defs[type].Title})");
            TempData["Success"] = $"Saved report \"{clean}\".";
            return RedirectToAction(nameof(Reports), new { saved = preset.Id });
        }

        [Authorize(Roles = "OpsAdmin")]
        [HttpPost("Reports/Presets/{id:int}/Delete")]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> ReportsDeletePreset(int id)
        {
            var preset = await MyOpsPresets().FirstOrDefaultAsync(s => s.Id == id);
            if (preset == null)
            {
                TempData["Error"] = "Saved report not found.";
                return RedirectToAction(nameof(Reports));
            }
            _db.SavedReports.Remove(preset);
            await _db.SaveChangesAsync();
            await OpsSupport.LogAuditAsync(_db, Actor, "Reports", "Delete Ops report preset", preset.Name, "Warning");
            TempData["Success"] = $"Deleted \"{preset.Name}\".";
            return RedirectToAction(nameof(Reports));
        }

        // ---- Logs ----------------------------------------------------------------------

        [Authorize(Roles = "OpsAdmin")]
        [HttpGet("SecurityLog")]
        public async Task<IActionResult> SecurityLog(DateTime? from, DateTime? to, string? q, int page = 1)
        {
            Nav("securitylog");
            var vm = await AuditTrail.LoadAsync(_db, true, OrgId, null, "Security log", "/Ops/SecurityLog", from, to, q, page);
            return View("LogList", vm);
        }

        [Authorize(Roles = "OpsAdmin")]
        [HttpGet("ActivityLog")]
        public async Task<IActionResult> ActivityLog(DateTime? from, DateTime? to, string? q, int page = 1)
        {
            Nav("activitylog");
            var vm = await AuditTrail.LoadAsync(_db, false, OrgId, null, "Activity log", "/Ops/ActivityLog", from, to, q, page);
            return View("LogList", vm);
        }

        // ---- 11. Settings --------------------------------------------------------------

        [Authorize(Roles = "OpsAdmin")]
        [HttpGet("Settings")]
        public async Task<IActionResult> Settings()
        {
            Nav("settings");
            var org = await _db.Organizations.AsNoTracking().FirstOrDefaultAsync(o => o.Id == OrgId);
            ViewBag.RegionCount = await _db.Regions.CountAsync(r => r.OrganizationId == OrgId);
            ViewBag.ZoneCount = await _db.Zones.CountAsync(z => z.OrganizationId == OrgId);
            ViewBag.PropertyCount = await _db.Properties.CountAsync(s => s.OrganizationId == OrgId);
            // NAN-37: "Use property admins" switch, the links that turning it off would remove, and the last removal that can be restored.
            ViewBag.PaLinks = await PropertyAdminSetting.LinksAsync(_db, OrgId);
            ViewBag.PaUndo = await PropertyAdminSetting.PendingUndoAsync(_db, OrgId);
            return View(org);
        }

        /// <summary>
        /// Guard photos: how many past days of check-in photos clients may see on Compare photos (0 = today only).
        /// The photo cleaner keeps check-in photos at least this long for the company.
        /// </summary>
        [Authorize(Roles = "OpsAdmin")]
        [HttpPost("Settings/ClientPhotoHistory")]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> SetClientPhotoHistory(int? clientPhotoHistoryDays)
        {
            var org = await _db.Organizations.FirstOrDefaultAsync(o => o.Id == OrgId);
            if (org == null) return NotFound();
            if (clientPhotoHistoryDays is not int days || days < 0 || days > 3650)
            {
                TempData["Error"] = "Enter a number of days from 0 to 3650 (0 = today only).";
                return Redirect("/Ops/Settings#guard-photos");
            }
            var before = org.ClientPhotoHistoryDays;
            if (before == days)
            {
                TempData["Success"] = "No change.";
                return Redirect("/Ops/Settings#guard-photos");
            }
            org.ClientPhotoHistoryDays = days;
            AuditTrail.Add(_db, "Administration", "Client Photo History Changed", Actor,
                $"Days of check-in photos clients can see changed from {before} to {days} ({org.Name}).", "Success", org.Id, null);
            await _db.SaveChangesAsync();
            TempData["Success"] = days == 0 ? "Clients now see today's check-in photos only."
                : $"Clients can now see check-in photos from today and the past {days} day{(days == 1 ? "" : "s")}.";
            return Redirect("/Ops/Settings#guard-photos");
        }

        /// <summary>
        /// NAN-43: long shifts. MaxShiftHours (1-36, the system limit is 36) caps how far a shift can be extended;
        /// RestAfterLongShiftHours is the rest after a long shift before the next one (a warning in pickers, not a block).
        /// </summary>
        [Authorize(Roles = "OpsAdmin")]
        [HttpPost("Settings/LongShifts")]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> SetLongShifts(int? maxShiftHours, int? restAfterLongShiftHours)
        {
            var org = await _db.Organizations.FirstOrDefaultAsync(o => o.Id == OrgId);
            if (org == null) return NotFound();
            if (maxShiftHours is not int max || max < 1 || max > OnDuty.HardCapHours)
            {
                TempData["Error"] = $"Maximum shift length must be from 1 to {OnDuty.HardCapHours} hours.";
                return Redirect("/Ops/Settings#long-shifts");
            }
            if (restAfterLongShiftHours is not int rest || rest < 0 || rest > 72)
            {
                TempData["Error"] = "Rest after a long shift must be from 0 to 72 hours.";
                return Redirect("/Ops/Settings#long-shifts");
            }
            var (bMax, bRest) = (org.MaxShiftHours, org.RestAfterLongShiftHours);
            if (bMax == max && bRest == rest)
            {
                TempData["Success"] = "No change.";
                return Redirect("/Ops/Settings#long-shifts");
            }
            org.MaxShiftHours = max;
            org.RestAfterLongShiftHours = rest;
            AuditTrail.Add(_db, "Administration", "Long Shift Settings Changed", Actor,
                $"Maximum shift length {bMax}h -> {max}h; rest after a long shift {bRest}h -> {rest}h ({org.Name}).", "Success", org.Id, null);
            await _db.SaveChangesAsync();
            TempData["Success"] = $"Saved: shifts can be extended up to {max} hours from check-in; guards should rest {rest} hours after a long shift.";
            return Redirect("/Ops/Settings#long-shifts");
        }

        /// <summary>
        /// NAN-37: switch "Use property admins". Off removes every property admin link of this company after recording the exact rows
        /// in the audit log (needs confirmRemove when there are links). On can restore the links from the latest removal record.
        /// </summary>
        [Authorize(Roles = "OpsAdmin")]
        [HttpPost("Settings/PropertyAdmins")]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> SetUsePropertyAdmins(bool usePropertyAdmins, bool confirmRemove = false, bool restoreLinks = false)
        {
            var org = await _db.Organizations.FirstOrDefaultAsync(o => o.Id == OrgId);
            if (org == null) return NotFound();
            if (usePropertyAdmins == org.UsePropertyAdmins)
            {
                TempData["Success"] = usePropertyAdmins ? "Property admins are already on." : "Property admins are already off.";
                return Redirect("/Ops/Settings#property-admins");
            }
            if (!usePropertyAdmins)
            {
                var links = await PropertyAdminSetting.LinksAsync(_db, org.Id);
                if (links.Count > 0 && !confirmRemove)
                {
                    TempData["Error"] = "Nothing changed. Tick the box to confirm removing the property admin links listed below.";
                    return Redirect("/Ops/Settings#property-admins");
                }
                var removed = await PropertyAdminSetting.TurnOffAsync(_db, org, Actor);
                TempData["Success"] = removed.Count == 0
                    ? "Property admins are off. You manage every property with your own login."
                    : $"Property admins are off. {removed.Count} property admin link(s) removed and recorded so they can be restored: "
                      + string.Join(", ", removed.Select(l => l.User + " at " + l.Property)) + ".";
            }
            else
            {
                var (restored, skipped) = await PropertyAdminSetting.TurnOnAsync(_db, org, Actor, restoreLinks);
                TempData["Success"] = "Property admins are on."
                    + (restored.Count > 0 ? $" {restored.Count} link(s) restored: " + string.Join(", ", restored.Select(l => l.User + " at " + l.Property)) + "." : "")
                    + (skipped.Count > 0 ? $" {skipped.Count} could not be restored (user or property no longer in this company)." : "");
            }
            return Redirect("/Ops/Settings#property-admins");
        }

        /// <summary>
        /// Named contact persons shown to the client on the Contact page. The main person (name, phone, email) is required.
        /// The second person is optional; if any of their fields is filled, all three are required.
        /// </summary>
        [Authorize(Roles = "OpsAdmin")]
        [HttpPost("Settings/ContactPersons")]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> SetClientContactPersons(
            string? contactPersonName, string? contactPersonPhone, string? contactPersonEmail,
            string? secondaryContactPersonName, string? secondaryContactPersonPhone, string? secondaryContactPersonEmail)
        {
            const string back = "/Ops/Settings#client-contacts";
            var org = await _db.Organizations.FirstOrDefaultAsync(o => o.Id == OrgId);
            if (org == null) return NotFound();

            var err = TryReadContactPersons(
                contactPersonName, contactPersonPhone, contactPersonEmail,
                secondaryContactPersonName, secondaryContactPersonPhone, secondaryContactPersonEmail,
                out var mainName, out var mainPhone, out var mainEmail,
                out var secondName, out var secondPhone, out var secondEmail);
            if (err != null)
            {
                TempData["Error"] = err;
                return Redirect(back);
            }

            var unchanged = org.ContactPersonName == mainName && org.ContactPersonPhone == mainPhone && org.ContactPersonEmail == mainEmail
                && org.SecondaryContactPersonName == secondName && org.SecondaryContactPersonPhone == secondPhone && org.SecondaryContactPersonEmail == secondEmail;
            if (unchanged)
            {
                TempData["Success"] = "No change.";
                return Redirect(back);
            }

            var hadMain = !string.IsNullOrEmpty(org.ContactPersonName);
            var hadSecond = !string.IsNullOrEmpty(org.SecondaryContactPersonName);
            org.ContactPersonName = mainName;
            org.ContactPersonPhone = mainPhone;
            org.ContactPersonEmail = mainEmail;
            org.SecondaryContactPersonName = secondName;
            org.SecondaryContactPersonPhone = secondPhone;
            org.SecondaryContactPersonEmail = secondEmail;
            var nowMain = mainName != null;
            var nowSecond = secondName != null;
            AuditTrail.Add(_db, "Administration", "Contact Persons Updated", Actor,
                $"Contact persons for clients updated ({org.Name}): main {(hadMain ? (nowMain ? "updated" : "cleared") : "set")}; second {(hadSecond ? (nowSecond ? "updated" : "cleared") : (nowSecond ? "set" : "left empty"))}.",
                "Success", org.Id, null);
            await _db.SaveChangesAsync();
            TempData["Success"] = nowSecond
                ? "Saved: the client can see both contact persons on the Contact page."
                : "Saved: the client can see the contact person on the Contact page.";
            return Redirect(back);
        }

        private static string? TryReadContactPersons(
            string? name, string? phone, string? email,
            string? name2, string? phone2, string? email2,
            out string? mainName, out string? mainPhone, out string? mainEmail,
            out string? secondName, out string? secondPhone, out string? secondEmail)
        {
            mainName = mainPhone = mainEmail = secondName = secondPhone = secondEmail = null;
            var n = Clip(name, 150);
            var pRaw = Clip(phone, 40);
            var e = Clip(email, 256);
            if (n == null || pRaw == null || e == null)
                return "Enter the contact person's name, phone number and email.";
            var p = PhoneNumbers.Normalize(pRaw);
            if (p == null) return "Contact person phone: " + PhoneNumbers.InvalidMessage;
            if (!new EmailAddressAttribute().IsValid(e))
                return "Enter a valid email address for the contact person.";

            var n2 = Clip(name2, 150);
            var p2Raw = Clip(phone2, 40);
            var e2 = Clip(email2, 256);
            if (n2 != null || p2Raw != null || e2 != null)
            {
                if (n2 == null || p2Raw == null || e2 == null)
                    return "If you add another contact person, enter their name, phone number and email.";
                var p2 = PhoneNumbers.Normalize(p2Raw);
                if (p2 == null) return "Second contact person phone: " + PhoneNumbers.InvalidMessage;
                if (!new EmailAddressAttribute().IsValid(e2))
                    return "Enter a valid email address for the second contact person.";
                secondName = n2;
                secondPhone = p2;
                secondEmail = e2;
            }

            mainName = n;
            mainPhone = p;
            mainEmail = e;
            return null;
        }

        private static string? Clip(string? raw, int max)
        {
            if (string.IsNullOrWhiteSpace(raw)) return null;
            var s = raw.Trim();
            return s.Length <= max ? s : s[..max];
        }

        [Authorize(Roles = "OpsAdmin")]
        [HttpGet("Settings/Permissions")]
        public async Task<IActionResult> RolePermissions()
        {
            Nav("settings");
            var orgId = OrgId;
            await _permissions.EnsureDefaultsAsync(orgId);
            ViewBag.Grid = await _permissions.GetGridAsync(orgId);
            ViewBag.Catalog = PermissionKeys.Catalog;
            ViewBag.GridRoles = PermissionKeys.GridRoles;
            return View();
        }

        [Authorize(Roles = "OpsAdmin")]
        [HttpPost("Settings/Permissions")]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> RolePermissionsSave()
        {
            var orgId = OrgId;
            var grid = new Dictionary<string, IReadOnlyDictionary<string, bool>>(StringComparer.OrdinalIgnoreCase);
            foreach (var role in PermissionKeys.GridRoles)
            {
                var inner = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);
                foreach (var key in PermissionKeys.All)
                {
                    var field = "perm_" + role + "_" + key.Replace('.', '_');
                    var vals = Request.Form[field];
                    inner[key] = vals.Any(v => string.Equals(v, "true", StringComparison.OrdinalIgnoreCase));
                }
                grid[role] = inner;
            }
            await _permissions.SaveGridAsync(orgId, grid);
            await OpsSupport.LogAuditAsync(_db, Actor, AuditTrail.Security, "Role Permissions Updated", "Operations Admin saved the roles and permissions grid", organizationId: orgId);
            TempData["Success"] = "Permissions saved.";
            return RedirectToAction(nameof(RolePermissions));
        }

        [Authorize(Roles = "OpsAdmin")]
        [HttpGet("Settings/Regions")]
        public async Task<IActionResult> Regions()
        {
            Nav("settings");
            var orgId = OrgId;
            var regions = await _db.Regions.Where(r => r.OrganizationId == orgId)
                .OrderByDescending(r => r.IsActive).ThenBy(r => r.Name).ToListAsync();
            var zoneCounts = await _db.Zones.Where(z => z.OrganizationId == orgId && z.RegionId != null)
                .GroupBy(z => z.RegionId!.Value)
                .Select(g => new { Id = g.Key, Count = g.Count() })
                .ToDictionaryAsync(x => x.Id, x => x.Count);
            ViewBag.ZoneCounts = zoneCounts;
            return View(regions);
        }

        [Authorize(Roles = "OpsAdmin")]
        [HttpPost("Settings/Regions/Create")]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> CreateRegion(string name, string? description, bool isActive = false)
        {
            if (string.IsNullOrWhiteSpace(name))
            {
                TempData["Error"] = "Region name is required.";
                return RedirectToAction(nameof(Regions));
            }
            _db.Regions.Add(new Region
            {
                Name = name.Trim(),
                Description = description?.Trim(),
                OrganizationId = OrgId,
                IsActive = isActive,
                CreatedAt = DateTime.UtcNow
            });
            await _db.SaveChangesAsync();
            await OpsSupport.LogAuditAsync(_db, Actor, "Region", "Region Created", "New region: " + name.Trim());
            TempData["Success"] = $"Region '{name.Trim()}' created.";
            return RedirectToAction(nameof(Regions));
        }

        [Authorize(Roles = "OpsAdmin")]
        [HttpPost("Settings/Regions/Edit")]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> EditRegion(int regionId, string name, string? description, bool isActive = false)
        {
            if (string.IsNullOrWhiteSpace(name))
            {
                TempData["Error"] = "Region name cannot be empty.";
                return RedirectToAction(nameof(Regions));
            }
            var region = await _db.Regions.FirstOrDefaultAsync(r => r.Id == regionId);
            if (!_db.IsInCurrentTenant(region))
            {
                TempData["Error"] = "Region not found or does not belong to your organisation.";
                return RedirectToAction(nameof(Regions));
            }
            region!.Name = name.Trim();
            region.Description = description?.Trim();
            region.IsActive = isActive;
            await _db.SaveChangesAsync();
            await OpsSupport.LogAuditAsync(_db, Actor, "Region", "Region Updated", $"Region updated: {region.Name} (ID {regionId})");
            TempData["Success"] = $"Region '{region.Name}' updated.";
            return RedirectToAction(nameof(Regions));
        }

        [Authorize(Roles = "OpsAdmin")]
        [HttpPost("Settings/Regions/Delete")]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> DeleteRegion(int regionId)
        {
            var region = await _db.Regions.Include(r => r.Zones).FirstOrDefaultAsync(r => r.Id == regionId);
            if (!_db.IsInCurrentTenant(region))
            {
                TempData["Error"] = "Region not found or does not belong to your organisation.";
                return RedirectToAction(nameof(Regions));
            }
            var name = region!.Name;
            foreach (var z in region.Zones) z.RegionId = null;
            var links = await _db.SupervisorRegions.Where(sr => sr.RegionId == regionId).ToListAsync();
            _db.SupervisorRegions.RemoveRange(links);
            _db.Regions.Remove(region);
            await _db.SaveChangesAsync();
            await OpsSupport.LogAuditAsync(_db, Actor, "Region", "Region Deleted", $"Deleted region: {name} (ID {regionId})");
            TempData["Success"] = $"Region '{name}' deleted. Its zones are now Unassigned.";
            return RedirectToAction(nameof(Regions));
        }

        [Authorize(Roles = "OpsAdmin")]
        [HttpGet("Settings/Zones")]
        public async Task<IActionResult> Zones()
        {
            Nav("settings");
            var orgId = OrgId;
            var zones = OpsPropertiesController.ZoneOptions(await _db.Zones.Include(z => z.Region).Include(z => z.Properties).Include(z => z.ParentZone)
                .Where(z => z.OrganizationId == orgId).ToListAsync());   // NAN-41: each zone followed by its clusters
            ViewBag.Regions = await _db.Regions.Where(r => r.OrganizationId == orgId && r.IsActive).OrderBy(r => r.Name).ToListAsync();
            return View(zones);
        }

        /// <summary>NAN-41: checks a "Cluster of" choice: same organisation and region, one level only, not itself. Returns an error or null.</summary>
        private async Task<string?> CheckParentZoneAsync(int? parentZoneId, int? regionId, int? selfId)
        {
            if (parentZoneId is not > 0) return null;
            if (selfId == parentZoneId) return "A zone can't be a cluster of itself.";
            var parent = await _db.Zones.FirstOrDefaultAsync(z => z.Id == parentZoneId);
            if (parent == null || !_db.IsInCurrentTenant(parent) || parent.OrganizationId != OrgId) return "The zone chosen under 'Cluster of' was not found.";
            if (parent.ParentZoneId != null) return $"'{parent.Name}' is itself a cluster. A cluster can only sit inside a main zone.";
            if (parent.RegionId != regionId) return $"A cluster must be in the same region as '{parent.Name}'.";
            if (selfId is int sid && await _db.Zones.AnyAsync(z => z.ParentZoneId == sid)) return "This zone has clusters of its own, so it can't become a cluster.";
            return null;
        }

        /// <summary>NAN-41: with "Cluster of" chosen and no region picked, the cluster takes its parent's region.</summary>
        private async Task<int?> RegionForClusterAsync(int? regionId, int? parentZoneId)
        {
            if (regionId != null || parentZoneId is not > 0) return regionId;
            return await _db.Zones.Where(z => z.Id == parentZoneId && z.OrganizationId == OrgId).Select(z => z.RegionId).FirstOrDefaultAsync();
        }

        [Authorize(Roles = "OpsAdmin")]
        [HttpPost("Settings/Zones/Create")]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> CreateZone(string name, string? description, int? regionId, int? parentZoneId = null)
        {
            if (PlaceNames.Validate(name, "Zone name") is string zoneErr)
            {
                TempData["Error"] = zoneErr;
                return RedirectToAction(nameof(Zones));
            }
            int? rid = regionId is > 0 ? regionId : null;
            if (rid is int id)
            {
                var region = await _db.Regions.FirstOrDefaultAsync(r => r.Id == id);
                if (!_db.IsInCurrentTenant(region))
                {
                    TempData["Error"] = "Region not found.";
                    return RedirectToAction(nameof(Zones));
                }
            }
            int? pid = parentZoneId is > 0 ? parentZoneId : null;
            rid = await RegionForClusterAsync(rid, pid);
            if (await CheckParentZoneAsync(pid, rid, null) is string parentErr)
            {
                TempData["Error"] = parentErr;
                return RedirectToAction(nameof(Zones));
            }
            _db.Zones.Add(new Zone
            {
                Name = name.Trim(),
                Description = description?.Trim(),
                OrganizationId = OrgId,
                RegionId = rid,
                ParentZoneId = pid,
                CreatedAt = DateTime.UtcNow
            });
            await _db.SaveChangesAsync();
            await OpsSupport.LogAuditAsync(_db, Actor, "Zone", "Zone Created", "New zone: " + name.Trim());
            TempData["Success"] = $"Zone '{name.Trim()}' created.";
            return RedirectToAction(nameof(Zones));
        }

        [Authorize(Roles = "OpsAdmin")]
        [HttpPost("Settings/Zones/Edit")]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> EditZone(int zoneId, string name, string? description, int? regionId, int? parentZoneId = null)
        {
            if (string.IsNullOrWhiteSpace(name))
            {
                TempData["Error"] = "Zone name cannot be empty.";
                return RedirectToAction(nameof(Zones));
            }
            var zone = await _db.Zones.FirstOrDefaultAsync(z => z.Id == zoneId);
            if (!_db.IsInCurrentTenant(zone))
            {
                TempData["Error"] = "Zone not found or does not belong to your organisation.";
                return RedirectToAction(nameof(Zones));
            }
            int? rid = regionId is > 0 ? regionId : null;
            if (rid is int id)
            {
                var region = await _db.Regions.FirstOrDefaultAsync(r => r.Id == id);
                if (!_db.IsInCurrentTenant(region))
                {
                    TempData["Error"] = "Region not found.";
                    return RedirectToAction(nameof(Zones));
                }
            }
            int? pid = parentZoneId is > 0 ? parentZoneId : null;
            rid = await RegionForClusterAsync(rid, pid);
            if (await CheckParentZoneAsync(pid, rid, zoneId) is string parentErr)
            {
                TempData["Error"] = parentErr;
                return RedirectToAction(nameof(Zones));
            }
            zone!.Name = name.Trim();
            zone.Description = description?.Trim();
            zone.RegionId = rid;
            zone.ParentZoneId = pid;
            // NAN-41: clusters stay in their zone's region.
            foreach (var child in await _db.Zones.Where(z => z.ParentZoneId == zoneId).ToListAsync()) child.RegionId = rid;
            await _db.SaveChangesAsync();
            await OpsSupport.LogAuditAsync(_db, Actor, "Zone", "Zone Updated", $"Zone updated: {zone.Name} (ID {zoneId})");
            TempData["Success"] = $"Zone '{zone.Name}' updated.";
            return RedirectToAction(nameof(Zones));
        }

        [Authorize(Roles = "OpsAdmin")]
        [HttpPost("Settings/Zones/Delete")]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> DeleteZone(int zoneId)
        {
            var zone = await _db.Zones.Include(z => z.Properties).FirstOrDefaultAsync(z => z.Id == zoneId);
            if (!_db.IsInCurrentTenant(zone))
            {
                TempData["Error"] = "Zone not found or does not belong to your organisation.";
                return RedirectToAction(nameof(Zones));
            }
            var name = zone!.Name;
            foreach (var s in zone.Properties) s.ZoneId = null;
            // NAN-41: the zone's clusters become main zones (the database does not cascade).
            foreach (var child in await _db.Zones.Where(z => z.ParentZoneId == zoneId).ToListAsync()) child.ParentZoneId = null;
            var links = await _db.SupervisorZones.Where(sz => sz.ZoneId == zoneId).ToListAsync();
            _db.SupervisorZones.RemoveRange(links);
            _db.Zones.Remove(zone);
            await _db.SaveChangesAsync();
            await OpsSupport.LogAuditAsync(_db, Actor, "Zone", "Zone Deleted", $"Deleted zone: {name} (ID {zoneId})");
            TempData["Success"] = $"Zone '{name}' deleted. Its properties are now Unassigned.";
            return RedirectToAction(nameof(Zones));
        }

        [Authorize(Roles = "OpsAdmin")]
        [HttpGet("Settings/Properties")]
        public async Task<IActionResult> SettingsProperties()
        {
            Nav("settings");
            var orgId = OrgId;
            var properties = await _db.Properties.Include(s => s.Zone)!.ThenInclude(z => z!.Region)
                .Where(s => s.OrganizationId == orgId)
                .OrderBy(s => s.Name).ToListAsync();
            ViewBag.Zones = await _db.Zones.Where(z => z.OrganizationId == orgId).OrderBy(z => z.Name).ToListAsync();
            ViewBag.Regions = await _db.Regions.Where(r => r.OrganizationId == orgId).OrderBy(r => r.Name).ToListAsync();
            return View(properties);
        }

        [Authorize(Roles = "OpsAdmin")]
        [HttpPost("Settings/Properties/Edit")]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> EditSettingsProperty(int propertyId, int? zoneId, int dayGuardsRequired, int nightGuardsRequired)
        {
            var property = await _db.Properties.FirstOrDefaultAsync(s => s.Id == propertyId);
            if (!_db.IsInCurrentTenant(property))
            {
                TempData["Error"] = "Property not found or does not belong to your organisation.";
                return RedirectToAction(nameof(SettingsProperties));
            }
            int? zid = zoneId is > 0 ? zoneId : null;
            if (zid is int id)
            {
                var zone = await _db.Zones.FirstOrDefaultAsync(z => z.Id == id);
                if (!_db.IsInCurrentTenant(zone))
                {
                    TempData["Error"] = "Zone not found.";
                    return RedirectToAction(nameof(SettingsProperties));
                }
            }
            property!.ZoneId = zid;
            property.DayGuardsRequired = GuardCoverage.Clamp(dayGuardsRequired);
            property.NightGuardsRequired = GuardCoverage.Clamp(nightGuardsRequired);
            await Security_firm_project.Services.GuardAllocationService.SyncDefaultsAsync(_db, property); // keep the shift requirement rows in step
            await _db.SaveChangesAsync();
            await OpsSupport.LogAuditAsync(_db, Actor, "Property", "Property Updated",
                $"Property {property.Name}: zone {(zid?.ToString() ?? "none")}, day {property.DayGuardsRequired}, night {property.NightGuardsRequired}");
            TempData["Success"] = $"Property '{property.Name}' updated.";
            return RedirectToAction(nameof(SettingsProperties));
        }

        // ---- helpers -------------------------------------------------------------------

        private static string? NormalizeGuardPhone(string? raw)
        {
            if (string.IsNullOrWhiteSpace(raw)) return null;
            var s = raw.Trim();
            if (s.Length > 0 && (s[0] == 'O' || s[0] == 'o'))
                s = "0" + s.Substring(1);
            var chars = new System.Text.StringBuilder();
            for (int i = 0; i < s.Length; i++)
            {
                char c = s[i];
                if (char.IsDigit(c)) chars.Append(c);
                else if (c == '+' && chars.Length == 0) chars.Append(c);
                else if (c == ' ' || c == '-' || c == '(' || c == ')') continue;
                else return null;
            }
            var normalized = chars.ToString();
            var digits = normalized.StartsWith("+") ? normalized.Substring(1) : normalized;
            if (digits.Length < 9 || digits.Length > 15) return null;
            return normalized;
        }

        private async Task<string?> ValidateWorkIdAsync(string? wid, int? excludeUserId)
        {
            if (string.IsNullOrWhiteSpace(wid)) return "Work ID is required.";
            wid = wid.Trim();
            if (wid.Length > 30) return "Work ID must be 30 characters or fewer.";
            if (!Regex.IsMatch(wid, "^[A-Za-z0-9_-]+$")) return "Work ID may only contain letters, numbers, '-' or '_'.";
            var taken = await _db.Users.AnyAsync(u => u.OrganizationId == OrgId && u.WorkId == wid && (excludeUserId == null || u.Id != excludeUserId));
            return taken ? "That work ID is already in use in this organisation." : null;
        }

        private static string? OptionalEmail(string? raw)
        {
            if (string.IsNullOrWhiteSpace(raw)) return null;
            raw = raw.Trim();
            return raw.Contains('@') ? raw : "invalid:" + raw;
        }

        private void RememberGuard(User user, string phone, string assignedProperty, string region)
        {
            var orgId = user.OrganizationId ?? OrgId;
            if (!string.IsNullOrEmpty(user.Username))
            {
                var key = user.Username.ToLower();
                AccountController.Users[key] = (string.Empty, "Guard", assignedProperty, region);
                AccountController.UserOrganizations[key] = orgId;
            }
            if (!string.IsNullOrEmpty(user.Email))
            {
                var key = user.Email.ToLower();
                AccountController.Users[key] = (string.Empty, "Guard", assignedProperty, region);
                AccountController.UserOrganizations[key] = orgId;
            }
            if (!string.IsNullOrEmpty(user.Username))
            {
                AccountData.Guards[user.Username.ToLower()] = new AccountData.GuardCredential
                {
                    Username = user.Username,
                    PhoneNumber = phone,
                    Email = user.Email ?? string.Empty,
                    AssignedProperty = assignedProperty,
                    Region = region
                };
            }
        }
    }

    public class OpsDashboardVm
    {
        /// <summary>NAN-26 role dashboard header; null falls back to the classic header.</summary>
        public RoleDashVm? Dash { get; set; }
        public string ShiftName { get; set; } = "";
        public string ShiftWindow { get; set; } = "";
        public int GuardsOnDuty { get; set; }
        public int PropertiesCovered { get; set; }
        public int PropertiesUncovered { get; set; }
        public int PropertiesTotal { get; set; }
        public int OpenIncidents { get; set; }
        public int MissedLateRounds { get; set; }
        /// <summary>All patrol rounds scheduled or started today (EAT), and how many of them finished every checkpoint (on time or late).</summary>
        public int PatrolRoundsToday { get; set; }
        public int PatrolRoundsDoneToday { get; set; }
        public int TodayAttendance { get; set; }
        public int OpenComplaints { get; set; }
        public int UnsatisfactoryInspectionsWeek { get; set; }
        public int PropertiesNotInspected7d { get; set; }
        public List<OpsSupport.PropertyLiveRow> Board { get; set; } = new();
        public List<OpsSupport.AlertItem> Alerts { get; set; } = new();
        public string UserName { get; set; } = "";
        public string OrgName { get; set; } = "";
        public int PersonnelOnDuty { get; set; }
        /// <summary>NAN-43: client guard-requirement requests + new extra-guard requests waiting for Ops.</summary>
        public int PendingGuardRequests { get; set; }
        public int RosteredToday { get; set; }
        public int RosteredOnDuty { get; set; }
        public bool ShowDeployment { get; set; }
        public int OpenCriticalIncidents { get; set; }
    }

    public class OpsRosterPropertyGroup
    {
        public int PropertyId { get; set; }
        public string PropertyName { get; set; } = "";
        public List<ShiftAssignment> Rows { get; set; } = new();
    }

    public class OpsRosterVm
    {
        public int? RegionId { get; set; }
        public int? ZoneId { get; set; }
        public int? PropertyId { get; set; }
        public string? ShiftName { get; set; }
        public DateTime Date { get; set; }
        public DateTime From { get; set; }
        public DateTime To { get; set; }
        public DateTime HorizonStart { get; set; }
        public DateTime HorizonEnd { get; set; }
        public int MinRestHours { get; set; }
        public List<Region> Regions { get; set; } = new();
        public List<Zone> Zones { get; set; } = new();
        public List<Property> Properties { get; set; } = new();
        public List<ShiftRoster.SlotInfo> Slots { get; set; } = new();
        public List<ShiftRoster.GuardStatus> Candidates { get; set; } = new();
        public List<ShiftAssignment> Rows { get; set; } = new();
        public List<OpsRosterPropertyGroup> Groups { get; set; } = new();
    }

    public class OpsGuardRow
    {
        public User User { get; set; } = null!;
        public bool OnDuty { get; set; }
        public int? DutyProperty { get; set; }
        public string? DutyPropertyName { get; set; }
        public DateTime? LastCheckInUtc { get; set; }
    }

    public class OpsCreateGuardInput
    {
        public string? GuardName { get; set; }
        public string? WorkId { get; set; }
        public string? Phone { get; set; }
        public string? Email { get; set; }
        public string? Password { get; set; }
        public int? RegionId { get; set; }
        public int? ZoneId { get; set; }
        public int? PropertyId { get; set; }
    }

    public class OpsSupervisorRow
    {
        public User User { get; set; } = null!;
        public List<string> Regions { get; set; } = new();
        public List<string> Zones { get; set; } = new();
        public List<string> Properties { get; set; } = new();
        /// <summary>NAN-47: every property this supervisor is linked to (one list, all equal), with zone name and "via &lt;zone&gt;" label.</summary>
        public List<(int Id, string Name, string? Zone, string? Via)> Linked { get; set; } = new();
        /// <summary>Zones / clusters and regions the supervisor holds (id, name), for the remove buttons.</summary>
        public List<(int Id, string Name)> HeldZones { get; set; } = new();
        public List<(int Id, string Name)> HeldRegions { get; set; } = new();
        /// <summary>Every property covered (ticked-only: linked properties).</summary>
        public HashSet<int> CoveredIds { get; set; } = new();
        public bool HasKin { get; set; }
    }

    public class OpsClientRow
    {
        public User User { get; set; } = null!;
        public List<Property> Properties { get; set; } = new();
    }
}
