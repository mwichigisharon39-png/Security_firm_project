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
                context.Result = RedirectToAction(nameof(ComingSoon));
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
        public IActionResult ComingSoon()
        {
            ViewBag.DisplayName = Actor;
            ViewBag.Role = "Property Admin";
            return View();
        }

        // ---- 1. Dashboard --------------------------------------------------------------

        [Authorize(Roles = "OpsAdmin")]
        [HttpGet("Home")]
        public async Task<IActionResult> Home()
        {
            Nav("dashboard");
            var orgId = OrgId;
            if (orgId <= 0) return View("Home", new OpsDashboardVm());

            var shift = await ShiftResolver.ResolveForOrgAsync(_db, orgId);
            var today = KenyaTime.Today();
            var fromUtc = OpsSupport.TodayUtcStartEat();
            var toUtc = OpsSupport.TodayUtcEndEat();

            var board = await OpsSupport.LiveBoardAsync(_db, orgId, shift.Name, today);
            var openAtt = await _db.Attendance.AsNoTracking()
                .CountAsync(a => a.CheckOutTimestamp == null);
            var todayAtt = await _db.Attendance.AsNoTracking()
                .CountAsync(a => a.Timestamp >= fromUtc && a.Timestamp < toUtc);
            var openIncidents = await _db.DigitalOB.AsNoTracking()
                .CountAsync(o => o.Status != "Resolved");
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
                SitesCovered = board.Count(s => s.Coverage == "covered"),
                SitesUncovered = board.Count(s => s.Coverage == "uncovered" || s.Coverage == "short"),
                SitesTotal = board.Count,
                OpenIncidents = openIncidents,
                MissedLateRounds = missedLate,
                PatrolRoundsToday = roundsToday.Sum(x => x.N),
                PatrolRoundsDoneToday = roundsToday.Where(x => x.Key == PatrolService.Completed || x.Key == PatrolService.Late).Sum(x => x.N),
                TodayAttendance = todayAtt,
                Board = board,
                Alerts = await OpsSupport.AlertsAsync(_db, orgId, fromUtc, toUtc),
                OpenComplaints = await OpsComplaintsController.OpenCountAsync(_db, orgId),
                UnsatisfactoryInspectionsWeek = await OpsInspectionsController.UnsatisfactoryThisWeekAsync(_db, orgId),
                SitesNotInspected7d = (await OpsInspectionsController.SitesNotInspectedAsync(_db, orgId, 7)).Count
            };
            return View(vm);
        }

        // ---- 2. Live sites -------------------------------------------------------------

        [Authorize(Roles = "OpsAdmin")]
        [HttpGet("Sites")]
        public async Task<IActionResult> Sites(int? regionId, int? zoneId)
        {
            Nav("sites");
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
        public async Task<IActionResult> Roster(int? regionId, int? zoneId, int? siteId, string? shiftName, DateTime? date)
        {
            Nav("roster");
            var vm = await LoadRosterAsync(regionId, zoneId, siteId, shiftName, date);
            return View(vm);
        }

        [Authorize(Roles = "OpsAdmin")]
        [HttpPost("Roster/Assign")]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> RosterAssign(int siteId, string shiftName, DateTime date, int[]? guardUserIds, bool asCover, string? notes)
        {
            var (ok, msg, _) = await ShiftRoster.AssignAsync(_db, User, _config, siteId, date, shiftName,
                guardUserIds ?? Array.Empty<int>(), asCover, notes);
            TempData[ok ? "Success" : "Error"] = msg;
            return RedirectToAction(nameof(Roster), new { siteId, shiftName, date = date.ToString("yyyy-MM-dd") });
        }

        [Authorize(Roles = "OpsAdmin")]
        [HttpPost("Roster/Remove")]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> RosterRemove(int id, int? siteId, string? shiftName, DateTime? date)
        {
            var (ok, msg) = await ShiftRoster.RemoveAsync(_db, User, id);
            TempData[ok ? "Success" : "Error"] = msg;
            return RedirectToAction(nameof(Roster), new { siteId, shiftName, date = date?.ToString("yyyy-MM-dd") });
        }

        private async Task<OpsRosterVm> LoadRosterAsync(int? regionId, int? zoneId, int? siteId, string? shiftName, DateTime? date)
        {
            var orgId = OrgId;
            var day = (date ?? KenyaTime.Today()).Date;
            var vm = new OpsRosterVm
            {
                RegionId = regionId,
                ZoneId = zoneId,
                SiteId = siteId,
                Date = day,
                MinRestHours = ShiftRoster.MinRestHours(_config),
                Regions = await _db.Regions.AsNoTracking().Where(r => r.OrganizationId == orgId && r.IsActive).OrderBy(r => r.Name).ToListAsync(),
                Zones = await _db.Zones.AsNoTracking().Where(z => z.OrganizationId == orgId).OrderBy(z => z.Name).ToListAsync(),
                Sites = await _db.Site.AsNoTracking().Include(s => s.Zone).Where(s => s.OrganizationId == orgId).OrderBy(s => s.Name).ToListAsync(),
                Slots = await ShiftRoster.SlotsForDateAsync(_db, orgId, day)
            };
            if (string.IsNullOrWhiteSpace(shiftName) || ShiftRoster.FindSlot(vm.Slots, shiftName) == null)
                shiftName = vm.Slots.FirstOrDefault()?.Name ?? "Day";
            vm.ShiftName = shiftName;
            if (siteId is int sid && vm.Sites.Any(s => s.Id == sid))
            {
                var site = vm.Sites.First(s => s.Id == sid);
                vm.ZoneId ??= site.ZoneId;
                vm.RegionId ??= site.Zone?.RegionId;
                var slot = ShiftRoster.FindSlot(vm.Slots, shiftName)!;
                vm.Candidates = await ShiftRoster.CandidatesAsync(_db, orgId, site, day, slot, vm.MinRestHours);
                vm.Rows = await ShiftRoster.ForSiteDateAsync(_db, sid, day);
            }
            return vm;
        }

        // ---- 4. Guards -----------------------------------------------------------------

        [Authorize(Roles = "OpsAdmin")]
        [HttpGet("Guards")]
        public async Task<IActionResult> Guards(string? q)
        {
            Nav("guards");
            var orgId = OrgId;
            var guards = await _db.Users.AsNoTracking()
                .Where(u => u.Role == "Guard" && u.OrganizationId == orgId)
                .OrderBy(u => u.Username)
                .ToListAsync();
            if (!string.IsNullOrWhiteSpace(q))
            {
                var s = q.Trim().ToLower();
                guards = guards.Where(g =>
                    (g.Username ?? "").ToLower().Contains(s) ||
                    (g.Email ?? "").ToLower().Contains(s) ||
                    (g.WorkId ?? "").ToLower().Contains(s) ||
                    (g.AssignedSite ?? "").ToLower().Contains(s) ||
                    (g.PhoneNumber ?? "").Contains(s)).ToList();
            }
            var open = await _db.Attendance.AsNoTracking()
                .Where(a => a.CheckOutTimestamp == null)
                .ToListAsync();
            var rows = guards.Select(g =>
            {
                var keys = OpsSupport.GuardKeys(g).ToList();
                var att = open.FirstOrDefault(a => OpsSupport.MatchesGuard(keys, a.GuardId));
                return new OpsGuardRow
                {
                    User = g,
                    OnDuty = att != null,
                    DutySite = att?.SiteId,
                    LastCheckInUtc = att?.Timestamp
                };
            }).ToList();
            var sites = await _db.Site.AsNoTracking().Where(s => s.OrganizationId == orgId).ToDictionaryAsync(s => s.Id, s => s.Name);
            foreach (var r in rows)
                if (r.DutySite is int sid && sites.TryGetValue(sid, out var name))
                    r.DutySiteName = name;
            ViewBag.Query = q;
            return View(rows);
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
            if (mail != null && mail.StartsWith("invalid:", StringComparison.Ordinal))
                ModelState.AddModelError("", "Enter a valid email address, or leave Email empty.");
            if (!string.IsNullOrWhiteSpace(input.Password))
            {
                var pwError = PasswordPolicy.Validate(input.Password);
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

            string? assignedSite = null;
            var regionName = "";
            if (input.SiteId.HasValue && input.SiteId.Value > 0)
            {
                var site = await _db.Site.Include(s => s.Zone).ThenInclude(z => z!.Region)
                    .FirstOrDefaultAsync(s => s.Id == input.SiteId.Value && s.OrganizationId == orgId);
                if (site == null || !_db.IsInCurrentTenant(site))
                {
                    ModelState.AddModelError("", "Selected site does not exist.");
                    await PopulateGuardLookupsAsync();
                    return View(input);
                }
                assignedSite = site.Name;
                regionName = site.Zone?.Region?.Name ?? "";
            }

            var pwd = !string.IsNullOrWhiteSpace(input.Password) ? input.Password : phoneNorm!;
            var newUser = new User
            {
                Username = uName,
                PhoneNumber = phoneNorm,
                Email = email,
                PasswordHash = Hasher.HashPassword(null!, pwd),
                Role = "Guard",
                AssignedSite = assignedSite,
                Region = string.IsNullOrWhiteSpace(regionName) ? null : regionName,
                WorkId = wid,
                OrganizationId = orgId,
                MustChangePassword = true
            };
            _db.Users.Add(newUser);
            await _db.SaveChangesAsync();
            RememberGuard(newUser, phoneNorm!, assignedSite ?? string.Empty, regionName);
            var siteNote = assignedSite != null
                ? $"created for site {assignedSite}"
                : "created with no site assigned yet";
            await OpsSupport.LogAuditAsync(_db, Actor, "Administration", "Guard Created",
                $"Guard {uName} {siteNote} (must change password on first login)");
            var assignLater = assignedSite == null
                ? " No property or site has been assigned yet; you can assign one later."
                : "";
            TempData["Success"] = "Guard '" + uName + "' created. Login: username '" + uName + "' and phone '" + phoneNorm + "'." + assignLater + " They must change their password on first login. Assign their first shift on the Roster.";
            return RedirectToAction(nameof(Guards));
        }

        private async Task PopulateGuardLookupsAsync()
        {
            var orgId = OrgId;
            ViewBag.AvailableRegions = await _db.Regions.Where(r => r.OrganizationId == orgId && r.IsActive).OrderBy(r => r.Name).ToListAsync();
            ViewBag.AvailableZones = await _db.Zones.Where(z => z.OrganizationId == orgId).OrderBy(z => z.Name).ToListAsync();
            ViewBag.AvailableSites = await _db.Site.Include(s => s.Zone).Where(s => s.OrganizationId == orgId).OrderBy(s => s.Name).ToListAsync();
        }

        // ---- 5. Supervisors ------------------------------------------------------------

        [Authorize(Roles = "OpsAdmin")]
        [HttpGet("Supervisors")]
        public async Task<IActionResult> Supervisors()
        {
            Nav("supervisors");
            var orgId = OrgId;
            var supers = await _db.Users.AsNoTracking()
                .Include(u => u.SupervisorRegions).ThenInclude(sr => sr.Region)
                .Include(u => u.SupervisorZones).ThenInclude(sz => sz.Zone)
                .Where(u => u.Role == "Supervisor" && u.OrganizationId == orgId)
                .OrderBy(u => u.Username ?? u.Email)
                .ToListAsync();
            var directSites = await _db.Site.AsNoTracking()
                .Where(s => s.OrganizationId == orgId && s.SupervisorUserId != null)
                .ToListAsync();
            var rows = supers.Select(s => new OpsSupervisorRow
            {
                User = s,
                Regions = s.SupervisorRegions.Select(sr => sr.Region?.Name ?? ("#" + sr.RegionId)).Where(n => n.Length > 0).Distinct().OrderBy(n => n).ToList(),
                Zones = s.SupervisorZones.Select(sz => sz.Zone?.Name ?? ("#" + sz.ZoneId)).Where(n => n.Length > 0).Distinct().OrderBy(n => n).ToList(),
                Sites = directSites.Where(x => x.SupervisorUserId == s.Id).Select(x => x.Name).OrderBy(n => n).ToList()
            }).ToList();
            return View(rows);
        }

        // ---- 6. Patrols ----------------------------------------------------------------

        [Authorize(Roles = "OpsAdmin")]
        [HttpGet("Patrols/Today")]
        public async Task<IActionResult> Patrols(int? regionId, int? zoneId, int? siteId, string? status)
        {
            Nav("patrols");
            var orgId = OrgId;
            var fromUtc = OpsSupport.TodayUtcStartEat();
            var toUtc = OpsSupport.TodayUtcEndEat();
            var sites = await OpsSupport.OrgSitesAsync(_db, orgId);
            IEnumerable<Site> filtered = sites;
            if (regionId == 0) filtered = filtered.Where(s => s.ZoneId == null || s.Zone?.RegionId == null);
            else if (regionId is int rid) filtered = filtered.Where(s => s.Zone?.RegionId == rid);
            if (zoneId == 0) filtered = filtered.Where(s => s.ZoneId == null);
            else if (zoneId is int zid) filtered = filtered.Where(s => s.ZoneId == zid);
            if (siteId is int sid) filtered = filtered.Where(s => s.Id == sid);
            var siteIds = filtered.Select(s => s.Id).ToList();

            var rounds = await _db.PatrolRounds.AsNoTracking()
                .Include(r => r.Site)
                .Include(r => r.Scans)
                .Where(r => siteIds.Contains(r.SiteId)
                    && (r.StartedAt ?? r.ScheduledFor ?? r.FinishedAt) >= fromUtc
                    && (r.StartedAt ?? r.ScheduledFor ?? r.FinishedAt) < toUtc)
                .OrderByDescending(r => r.StartedAt ?? r.ScheduledFor ?? r.FinishedAt)
                .ToListAsync();
            if (!string.IsNullOrWhiteSpace(status))
                rounds = rounds.Where(r => r.Status == status).ToList();

            ViewBag.Regions = await _db.Regions.AsNoTracking().Where(r => r.OrganizationId == orgId).OrderBy(r => r.Name).ToListAsync();
            ViewBag.Zones = await _db.Zones.AsNoTracking().Where(z => z.OrganizationId == orgId).OrderBy(z => z.Name).ToListAsync();
            ViewBag.Sites = sites;
            ViewBag.RegionId = regionId;
            ViewBag.ZoneId = zoneId;
            ViewBag.SiteId = siteId;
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
        public async Task<IActionResult> Incidents(string? q, string? status, string? priority, string? category, int? siteId, DateTime? from, DateTime? to)
        {
            Nav("incidents");
            var orgId = OrgId;
            var query = _db.DigitalOB.AsNoTracking().Include(o => o.Site).AsQueryable();
            if (!string.IsNullOrWhiteSpace(status)) query = query.Where(o => o.Status == status);
            if (!string.IsNullOrWhiteSpace(priority)) query = query.Where(o => o.Priority == priority);
            if (!string.IsNullOrWhiteSpace(category)) query = query.Where(o => o.IncidentType == category);
            if (siteId is int sid) query = query.Where(o => o.SiteId == sid);
            if (from is DateTime f) query = query.Where(o => o.Timestamp >= f.Date.AddHours(-3));
            if (to is DateTime t) query = query.Where(o => o.Timestamp < t.Date.AddDays(1).AddHours(-3));
            if (!string.IsNullOrWhiteSpace(q))
            {
                var s = q.Trim();
                query = query.Where(o => o.Description.Contains(s) || o.GuardId.Contains(s) || o.IncidentType.Contains(s)
                    || (o.Site != null && o.Site.Name.Contains(s)));
            }
            var items = await query.OrderByDescending(o => o.Timestamp).Take(300).ToListAsync();
            ViewBag.Q = q; ViewBag.Status = status; ViewBag.Priority = priority; ViewBag.Category = category;
            ViewBag.SiteId = siteId; ViewBag.From = from; ViewBag.To = to;
            ViewBag.Sites = await _db.Site.AsNoTracking().Where(s => s.OrganizationId == orgId).OrderBy(s => s.Name).ToListAsync();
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
                .Select(u => u.Username ?? u.Email ?? ("#" + u.Id))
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
                TempData["Error"] = $"Incident #{id} is already resolved. Reopen it before changing assignment.";
                return RedirectToAction(nameof(IncidentDetail), new { id });
            }
            entry.AssignedSupervisor = string.IsNullOrWhiteSpace(assignedSupervisor) ? null : assignedSupervisor.Trim();
            entry.Status = (entry.AssignedSupervisor != null || (entry.AssignedGuardId != null && entry.GuardStatus != "Resolved")) ? "Assigned" : "Open";
            entry.LastAdminActionAt = DateTime.UtcNow;
            await CriticalIncidents.AddTimelineAsync(_db, entry, Actor, "Admin", "Update",
                entry.AssignedSupervisor != null ? $"Assigned to supervisor {entry.AssignedSupervisor}." : "Supervisor assignment cleared.");
            await _db.SaveChangesAsync();
            TempData["Success"] = entry.Status == "Assigned" ? $"Incident #{id} assigned." : $"Assignment cleared for #{id}.";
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
                TempData["Error"] = $"Incident #{id} was already resolved.";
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
                TempData["Error"] = $"Add a resolution note to resolve incident #{id}.";
                return RedirectToAction(nameof(IncidentDetail), new { id });
            }
            var (photo, photoErr) = await IncidentVerification.SavePhotoAsync(_uploads, resolutionPhoto);
            if (photoErr != null)
            {
                TempData["Error"] = photoErr;
                return RedirectToAction(nameof(IncidentDetail), new { id });
            }
            var now = DateTime.UtcNow;
            var by = EmergencyExitService.Trunc(Actor, 120);
            IncidentVerification.MarkResolved(entry, by, now, photo);
            entry.ResolutionNotes = notes;
            entry.LastAdminActionAt = now;
            await CriticalIncidents.AddTimelineAsync(_db, entry, Actor, "Admin", "Resolved", notes, photo);
            await _db.SaveChangesAsync();
            try { await IncidentVerification.OnResolvedAsync(_db, _email, _logger, entry, Actor); }
            catch (Exception ex) { _logger.LogWarning(ex, "OnResolved hook failed for OB #{Id}", id); }
            TempData["Success"] = $"Incident #{id} resolved.";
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
                TempData["Error"] = $"Incident #{id} is not resolved.";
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
            await _db.SaveChangesAsync();
            TempData["Success"] = $"Incident #{id} reopened.";
            return RedirectToAction(nameof(IncidentDetail), new { id });
        }

        private Task<DigitalOB?> FindObAsync(int id) =>
            _db.DigitalOB.Include(d => d.Site).FirstOrDefaultAsync(d => d.Id == id && d.Site != null && d.Site.OrganizationId == OrgId);

        // ---- 8. Attendance -------------------------------------------------------------

        [Authorize(Roles = "OpsAdmin")]
        [HttpGet("Attendance")]
        public async Task<IActionResult> Attendance(string? guard, int? siteId, DateTime? from, DateTime? to)
        {
            Nav("attendance");
            var orgId = OrgId;
            if (!from.HasValue && !to.HasValue)
            {
                from = KenyaTime.Today();
                to = KenyaTime.Today();
            }
            var fromUtc = from?.Date.AddHours(-3);
            var toUtc = to?.Date.AddDays(1).AddHours(-3);
            var q = _db.Attendance.AsNoTracking().Include(a => a.Site).AsQueryable();
            if (fromUtc is DateTime f) q = q.Where(a => a.Timestamp >= f);
            if (toUtc is DateTime t) q = q.Where(a => a.Timestamp < t);
            if (siteId is int sid) q = q.Where(a => a.SiteId == sid);
            if (!string.IsNullOrWhiteSpace(guard))
            {
                var g = guard.Trim();
                q = q.Where(a => a.GuardId == g);
            }
            var rows = await q.OrderByDescending(a => a.Timestamp).Take(500).ToListAsync();
            ViewBag.Guard = guard; ViewBag.SiteId = siteId; ViewBag.From = from; ViewBag.To = to;
            ViewBag.Sites = await _db.Site.AsNoTracking().Where(s => s.OrganizationId == orgId).OrderBy(s => s.Name).ToListAsync();
            ViewBag.OnShift = rows.Count(a => a.CheckOutTimestamp == null);
            ViewBag.TodayLabel = (from ?? KenyaTime.Today()).ToString("dd MMM yyyy") +
                                 ((to ?? from) != from ? " â€“ " + (to ?? from)!.Value.ToString("dd MMM yyyy") : "");
            return View(rows);
        }

        // ---- 9. Clients & sites --------------------------------------------------------

        [Authorize(Roles = "OpsAdmin")]
        [HttpGet("Clients")]
        public async Task<IActionResult> Clients()
        {
            Nav("clients");
            var orgId = OrgId;
            var clients = await _db.Users.AsNoTracking()
                .Where(u => u.Role == "Client" && u.OrganizationId == orgId)
                .OrderBy(u => u.Email ?? u.Username)
                .ToListAsync();
            var sites = await _db.Site.AsNoTracking()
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
                var theirs = sites.Where(s =>
                    s.ClientUserId == c.Id ||
                    (!string.IsNullOrWhiteSpace(c.AssignedSite) && string.Equals(s.Name, c.AssignedSite, StringComparison.OrdinalIgnoreCase))
                ).ToList();
                rows.Add(new OpsClientRow { User = c, Sites = theirs });
            }
            var linkedIds = rows.SelectMany(r => r.Sites.Select(s => s.Id)).ToHashSet();
            ViewBag.UnlinkedSites = sites.Where(s => !linkedIds.Contains(s.Id)).ToList();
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
        public async Task<IActionResult> Reports(string? type, DateTime? from, DateTime? to, int? siteId, int? zoneId, int? regionId, string? guard, string? status, string? kind, int? propertyId, int? days, int? saved)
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
                from = f.From; to = f.To; siteId = f.SiteId; zoneId = f.ZoneId; regionId = f.RegionId; propertyId = f.PropertyId;
                guard = f.Guard; status = f.Status; kind = f.Kind; days = f.Days;
            }
            var result = await OpsReportRunner.RunAsync(_db, type, from, to, siteId, zoneId, regionId, guard, status, kind, propertyId, days);
            ViewBag.Defs = OpsReportRunner.Defs;
            ViewBag.Presets = await MyOpsPresets().AsNoTracking().OrderBy(s => s.Name).ToListAsync();
            ViewBag.PresetName = presetName;
            ViewBag.PresetId = presetName != null ? saved : null;
            return View(result);
        }

        [Authorize(Roles = "OpsAdmin")]
        [HttpGet("Reports/Csv")]
        public async Task<IActionResult> ReportsCsv(string? type, DateTime? from, DateTime? to, int? siteId, int? zoneId, int? regionId, string? guard, string? status, string? kind, int? propertyId, int? days)
        {
            var result = await OpsReportRunner.RunAsync(_db, type, from, to, siteId, zoneId, regionId, guard, status, kind, propertyId, days);
            var csv = OpsReportRunner.ToCsv(result);
            var name = $"ops-{result.Type}-{KenyaTime.Today():yyyyMMdd}.csv";
            return File(System.Text.Encoding.UTF8.GetBytes(csv), "text/csv; charset=utf-8", name);
        }

        [Authorize(Roles = "OpsAdmin")]
        [HttpPost("Reports/Save")]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> ReportsSave(string? name, string? type, DateTime? from, DateTime? to, int? siteId, int? zoneId, int? regionId, string? guard, string? status, string? kind, int? propertyId, int? days)
        {
            var orgId = OrgId;
            if (string.IsNullOrWhiteSpace(type) || !OpsReportRunner.Defs.ContainsKey(type)) type = "incidents";
            var back = new { type, from = from?.ToString("yyyy-MM-dd"), to = to?.ToString("yyyy-MM-dd"), siteId, zoneId, regionId, guard, status, kind, propertyId, days };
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
            if (siteId is int s0 && !await _db.Site.AnyAsync(x => x.Id == s0 && x.OrganizationId == orgId)) siteId = null;
            if (zoneId is int z0 && !await _db.Zones.AnyAsync(x => x.Id == z0 && x.OrganizationId == orgId)) zoneId = null;
            if (regionId is int r0 && !await _db.Regions.AnyAsync(x => x.Id == r0 && x.OrganizationId == orgId)) regionId = null;
            if (propertyId is int p0 && !await _db.Properties.AnyAsync(x => x.Id == p0 && x.OrganizationId == orgId)) propertyId = null;

            var filters = System.Text.Json.JsonSerializer.Serialize(new OpsReportRunner.OpsFilters
            {
                From = from, To = to, SiteId = siteId, ZoneId = zoneId, RegionId = regionId, PropertyId = propertyId,
                Guard = string.IsNullOrWhiteSpace(guard) ? null : guard.Trim(), Status = string.IsNullOrWhiteSpace(status) ? null : status,
                Kind = string.IsNullOrWhiteSpace(kind) ? null : kind, Days = days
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

        // ---- 11. Settings --------------------------------------------------------------

        [Authorize(Roles = "OpsAdmin")]
        [HttpGet("Settings")]
        public async Task<IActionResult> Settings()
        {
            Nav("settings");
            var org = await _db.Organizations.AsNoTracking().FirstOrDefaultAsync(o => o.Id == OrgId);
            ViewBag.RegionCount = await _db.Regions.CountAsync(r => r.OrganizationId == OrgId);
            ViewBag.ZoneCount = await _db.Zones.CountAsync(z => z.OrganizationId == OrgId);
            ViewBag.SiteCount = await _db.Site.CountAsync(s => s.OrganizationId == OrgId);
            return View(org);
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
            await OpsSupport.LogAuditAsync(_db, Actor, "Administration", "Role Permissions Updated", "Operations Admin saved the roles & permissions grid");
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
            var zones = await _db.Zones.Include(z => z.Region).Include(z => z.Sites)
                .Where(z => z.OrganizationId == orgId)
                .OrderBy(z => z.Name).ToListAsync();
            ViewBag.Regions = await _db.Regions.Where(r => r.OrganizationId == orgId && r.IsActive).OrderBy(r => r.Name).ToListAsync();
            return View(zones);
        }

        [Authorize(Roles = "OpsAdmin")]
        [HttpPost("Settings/Zones/Create")]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> CreateZone(string name, string? description, int? regionId)
        {
            if (string.IsNullOrWhiteSpace(name))
            {
                TempData["Error"] = "Zone name is required.";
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
            _db.Zones.Add(new Zone
            {
                Name = name.Trim(),
                Description = description?.Trim(),
                OrganizationId = OrgId,
                RegionId = rid,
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
        public async Task<IActionResult> EditZone(int zoneId, string name, string? description, int? regionId)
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
            zone!.Name = name.Trim();
            zone.Description = description?.Trim();
            zone.RegionId = rid;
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
            var zone = await _db.Zones.Include(z => z.Sites).FirstOrDefaultAsync(z => z.Id == zoneId);
            if (!_db.IsInCurrentTenant(zone))
            {
                TempData["Error"] = "Zone not found or does not belong to your organisation.";
                return RedirectToAction(nameof(Zones));
            }
            var name = zone!.Name;
            foreach (var s in zone.Sites) s.ZoneId = null;
            var links = await _db.SupervisorZones.Where(sz => sz.ZoneId == zoneId).ToListAsync();
            _db.SupervisorZones.RemoveRange(links);
            _db.Zones.Remove(zone);
            await _db.SaveChangesAsync();
            await OpsSupport.LogAuditAsync(_db, Actor, "Zone", "Zone Deleted", $"Deleted zone: {name} (ID {zoneId})");
            TempData["Success"] = $"Zone '{name}' deleted. Its sites are now Unassigned.";
            return RedirectToAction(nameof(Zones));
        }

        [Authorize(Roles = "OpsAdmin")]
        [HttpGet("Settings/Sites")]
        public async Task<IActionResult> SettingsSites()
        {
            Nav("settings");
            var orgId = OrgId;
            var sites = await _db.Site.Include(s => s.Zone)!.ThenInclude(z => z!.Region)
                .Where(s => s.OrganizationId == orgId)
                .OrderBy(s => s.Name).ToListAsync();
            ViewBag.Zones = await _db.Zones.Where(z => z.OrganizationId == orgId).OrderBy(z => z.Name).ToListAsync();
            ViewBag.Regions = await _db.Regions.Where(r => r.OrganizationId == orgId).OrderBy(r => r.Name).ToListAsync();
            return View(sites);
        }

        [Authorize(Roles = "OpsAdmin")]
        [HttpPost("Settings/Sites/Edit")]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> EditSettingsSite(int siteId, int? zoneId, int dayGuardsRequired, int nightGuardsRequired)
        {
            var site = await _db.Site.FirstOrDefaultAsync(s => s.Id == siteId);
            if (!_db.IsInCurrentTenant(site))
            {
                TempData["Error"] = "Site not found or does not belong to your organisation.";
                return RedirectToAction(nameof(SettingsSites));
            }
            int? zid = zoneId is > 0 ? zoneId : null;
            if (zid is int id)
            {
                var zone = await _db.Zones.FirstOrDefaultAsync(z => z.Id == id);
                if (!_db.IsInCurrentTenant(zone))
                {
                    TempData["Error"] = "Zone not found.";
                    return RedirectToAction(nameof(SettingsSites));
                }
            }
            site!.ZoneId = zid;
            site.DayGuardsRequired = GuardCoverage.Clamp(dayGuardsRequired);
            site.NightGuardsRequired = GuardCoverage.Clamp(nightGuardsRequired);
            await _db.SaveChangesAsync();
            await OpsSupport.LogAuditAsync(_db, Actor, "Site", "Site Updated",
                $"Site {site.Name}: zone {(zid?.ToString() ?? "none")}, day {site.DayGuardsRequired}, night {site.NightGuardsRequired}");
            TempData["Success"] = $"Site '{site.Name}' updated.";
            return RedirectToAction(nameof(SettingsSites));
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

        private void RememberGuard(User user, string phone, string assignedSite, string region)
        {
            var orgId = user.OrganizationId ?? OrgId;
            if (!string.IsNullOrEmpty(user.Username))
            {
                var key = user.Username.ToLower();
                AccountController.Users[key] = (string.Empty, "Guard", assignedSite, region);
                AccountController.UserOrganizations[key] = orgId;
            }
            if (!string.IsNullOrEmpty(user.Email))
            {
                var key = user.Email.ToLower();
                AccountController.Users[key] = (string.Empty, "Guard", assignedSite, region);
                AccountController.UserOrganizations[key] = orgId;
            }
            if (!string.IsNullOrEmpty(user.Username))
            {
                AccountData.Guards[user.Username.ToLower()] = new AccountData.GuardCredential
                {
                    Username = user.Username,
                    PhoneNumber = phone,
                    Email = user.Email ?? string.Empty,
                    AssignedSite = assignedSite,
                    Region = region
                };
            }
        }
    }

    public class OpsDashboardVm
    {
        public string ShiftName { get; set; } = "";
        public string ShiftWindow { get; set; } = "";
        public int GuardsOnDuty { get; set; }
        public int SitesCovered { get; set; }
        public int SitesUncovered { get; set; }
        public int SitesTotal { get; set; }
        public int OpenIncidents { get; set; }
        public int MissedLateRounds { get; set; }
        /// <summary>All patrol rounds scheduled or started today (EAT), and how many of them finished every checkpoint (on time or late).</summary>
        public int PatrolRoundsToday { get; set; }
        public int PatrolRoundsDoneToday { get; set; }
        public int TodayAttendance { get; set; }
        public int OpenComplaints { get; set; }
        public int UnsatisfactoryInspectionsWeek { get; set; }
        public int SitesNotInspected7d { get; set; }
        public List<OpsSupport.SiteLiveRow> Board { get; set; } = new();
        public List<OpsSupport.AlertItem> Alerts { get; set; } = new();
    }

    public class OpsRosterVm
    {
        public int? RegionId { get; set; }
        public int? ZoneId { get; set; }
        public int? SiteId { get; set; }
        public string? ShiftName { get; set; }
        public DateTime Date { get; set; }
        public int MinRestHours { get; set; }
        public List<Region> Regions { get; set; } = new();
        public List<Zone> Zones { get; set; } = new();
        public List<Site> Sites { get; set; } = new();
        public List<ShiftRoster.SlotInfo> Slots { get; set; } = new();
        public List<ShiftRoster.GuardStatus> Candidates { get; set; } = new();
        public List<ShiftAssignment> Rows { get; set; } = new();
    }

    public class OpsGuardRow
    {
        public User User { get; set; } = null!;
        public bool OnDuty { get; set; }
        public int? DutySite { get; set; }
        public string? DutySiteName { get; set; }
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
        public int? SiteId { get; set; }
    }

    public class OpsSupervisorRow
    {
        public User User { get; set; } = null!;
        public List<string> Regions { get; set; } = new();
        public List<string> Zones { get; set; } = new();
        public List<string> Sites { get; set; } = new();
    }

    public class OpsClientRow
    {
        public User User { get; set; } = null!;
        public List<Site> Sites { get; set; } = new();
    }
}
