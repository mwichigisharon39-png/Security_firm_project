using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Security_firm_project.Data;
using Security_firm_project.Models;
using Security_firm_project.Services;

namespace Security_firm_project.Controllers
{
    /// <summary>
    /// Operations Admin role-based user creation and the organisation user list.
    /// Does not share routes or allowed-role lists with the staff Create User page.
    /// </summary>
    [Authorize(Roles = "OpsAdmin")]
    [Route("Ops")]
    public class OpsUsersController : Controller
    {
        public static readonly string[] AllowedCreateRoles = { "Guard", "Supervisor", "Client", "Admin" };

        private readonly Security_firm_projectContext _db;
        private readonly IUserProvisioningService _provisioning;
        private readonly IEmailSender _emailSender;
        private readonly ILogger<OpsUsersController> _logger;
        private readonly IPermissionService _permissions;

        public OpsUsersController(
            Security_firm_projectContext db,
            IUserProvisioningService provisioning,
            IEmailSender emailSender,
            ILogger<OpsUsersController> logger,
            IPermissionService permissions)
        {
            _db = db;
            _provisioning = provisioning;
            _emailSender = emailSender;
            _logger = logger;
            _permissions = permissions;
        }

        private static readonly Microsoft.AspNetCore.Identity.PasswordHasher<User> Hasher = new();

        private int OrgId => OpsAccess.OrgId(User);
        private string Actor => OpsAccess.Actor(User);

        public override void OnActionExecuting(Microsoft.AspNetCore.Mvc.Filters.ActionExecutingContext context)
        {
            ViewBag.OpsOrgName = OpsAccess.OrgName(User);
            ViewBag.OpsUserName = Actor;
            ViewBag.OpsRole = "Operations Admin";
            base.OnActionExecuting(context);
        }

        private void Nav(string key) => ViewBag.OpsNav = key;

        /// <summary>Tabs shown on /Ops/Users, in order. Each maps to one or more roles.</summary>
        public static readonly (string Key, string Title, string[] Roles)[] UserTabs =
        {
            ("guards", "Guards", new[] { "Guard" }),
            ("clients", "Clients", new[] { "Client", "PropertyAdmin" }),
            ("supervisors", "Supervisors", new[] { "Supervisor" }),
            ("admins", "Admins", new[] { "Admin", "OpsAdmin", "Office", "PropertyAdmin" }),
        };

        [HttpGet("Users")]
        public async Task<IActionResult> Index(string? tab, string? role, string? q, string? propertyId)
        {
            Nav("users");
            // NAN-34: where a guard is allocated now lives on Shifts & deployment > Allocations; keep old filtered links working.
            if (string.Equals((tab ?? "").Trim(), "guards", StringComparison.OrdinalIgnoreCase) && !string.IsNullOrWhiteSpace(propertyId))
                return Redirect("/Ops/Allocations?propertyId=" + Uri.EscapeDataString(propertyId.Trim()));
            var orgId = OrgId;
            if (orgId <= 0)
            {
                TempData["Error"] = "Your account is not linked to an organisation.";
                return RedirectToAction("Home", "Ops");
            }

            var rows = await BuildUserRowsAsync(orgId, null);
            var key = (tab ?? "").Trim().ToLowerInvariant();
            if (!UserTabs.Any(t => t.Key == key) && !string.IsNullOrWhiteSpace(role))
            {
                var r = role.Trim();
                key = UserTabs.FirstOrDefault(t => t.Roles.Contains(r, StringComparer.OrdinalIgnoreCase)).Key ?? "";
            }
            if (!UserTabs.Any(t => t.Key == key)) key = UserTabs[0].Key;
            ViewBag.ActiveTab = key;
            ViewBag.Query = q;
            ViewBag.Tabs = UserTabs;
            ViewBag.SiteManagers = await SiteManagers.OpsOverviewAsync(_db, orgId);
            return View("~/Views/Ops/Users.cshtml", rows);
        }

        /// <summary>NAN-34: Shifts &amp; deployment &gt; Allocations. Where every guard is allocated: Unallocated first, then by property, with today's shift
        /// (open check-in or today's roster) and the Allocate / Change actions (POST /Ops/Guards/Allocate). Read-only here; no schema change.</summary>
        [HttpGet("Allocations")]
        public async Task<IActionResult> Allocations(string? propertyId)
        {
            Nav("users");
            ViewBag.OpsNav = "guardrequests";
            var orgId = OrgId;
            var vm = new OpsAllocVm { Filter = string.IsNullOrWhiteSpace(propertyId) ? null : propertyId.Trim() };
            if (orgId <= 0) return View("~/Views/Ops/Allocations.cshtml", vm);
            var props = await _db.Properties.AsNoTracking().Where(p => p.OrganizationId == orgId).OrderBy(p => p.Name).ToListAsync();
            vm.Properties = props.Select(p => (p.Id, p.Name, p.IsActive)).ToList();
            var names = props.ToDictionary(p => p.Id, p => p.Name);
            var guards = await _db.Users.AsNoTracking().Where(u => u.OrganizationId == orgId && u.Role == "Guard").OrderBy(u => u.Username ?? u.Email).ToListAsync();
            var today = KenyaTime.Today();
            var open = await _db.Attendance.AsNoTracking().Where(a => a.CheckOutTimestamp == null && a.Timestamp >= OnDuty.HardCutUtc() && (a.ExtendedUntilUtc ?? a.PlannedEndUtc ?? a.Timestamp.AddHours(OnDuty.FallbackShiftHours)) >= OnDuty.GraceCutUtc()).ToListAsync();
            var roster = await _db.ShiftAssignments.AsNoTracking().Where(a => a.OrganizationId == orgId && a.Date >= today && a.Date < today.AddDays(1)).ToListAsync();
            foreach (var u in guards)
            {
                var keys = OpsSupport.GuardKeys(u).ToList();
                var att = open.FirstOrDefault(a => OpsSupport.MatchesGuard(keys, a.GuardId));
                var ro = roster.Where(a => a.GuardUserId == u.Id).OrderBy(a => a.StartTime).FirstOrDefault();
                string? dutyProp = null, rosterProp = null;
                if (att?.PropertyId is int sid) names.TryGetValue(sid, out dutyProp);
                if (ro != null) names.TryGetValue(ro.PropertyId, out rosterProp);
                vm.Guards.Add(new OpsAllocRow
                {
                    Id = u.Id, Name = u.Username ?? u.Email ?? RefLabels.NoName, PropertyId = u.AssignedPropertyId,
                    OnDuty = att != null, DutyShift = att?.Shift, DutyProperty = dutyProp, DutyPropertyId = att?.PropertyId,
                    RosterShift = ro?.ShiftName, RosterProperty = rosterProp
                });
            }
            return View("~/Views/Ops/Allocations.cshtml", vm);
        }

        [HttpGet("Users/{id:int}")]
        public async Task<IActionResult> Details(int id)
        {
            Nav("users");
            var orgId = OrgId;
            if (orgId <= 0) return NotFound();
            var rows = await BuildUserRowsAsync(orgId, id);
            var row = rows.FirstOrDefault();
            if (row == null) return NotFound();
            ViewBag.TabKey = UserTabs.FirstOrDefault(t => t.Roles.Contains(row.User.Role, StringComparer.OrdinalIgnoreCase)).Key ?? "admins";
            if (OpsAccess.CanAssignProperty(row.User.Role))
            {
                var taken = row.AssignedProperties.Select(p => p.Id).ToHashSet();
                ViewBag.AvailableProperties = await _db.Properties.AsNoTracking()
                    .Where(p => p.OrganizationId == orgId && !taken.Contains(p.Id))
                    .OrderBy(p => p.Name).ToListAsync();
            }
            if (string.Equals(row.User.Role, "Supervisor", StringComparison.OrdinalIgnoreCase))
            {
                var orgProps = await _db.Properties.AsNoTracking().Where(p => p.OrganizationId == orgId).OrderBy(p => p.Name).ToListAsync();
                ViewBag.SupInCharge = SupervisorManagement.InCharge(row.User, orgProps, await SupervisorManagement.LinksAsync(_db, orgId));
                ViewBag.SupAllProps = orgProps.Select(p => (p.Id, p.Name)).ToList();
            }
            ViewBag.UsePropertyAdmins = await PropertyAdminSetting.EnabledAsync(_db, OrgId);   // NAN-37
            if (string.Equals(row.User.Role, "Guard", StringComparison.OrdinalIgnoreCase))   // NAN-43
            {
                var gb = $"/Ops/Users/{row.User.Id}";
                ViewBag.OffDays = await GuardTimeOffService.LoadAsync(_db, row.User, gb + "/OffDays", gb + "/Leave", gb + "/Leave/Cancel", gb, "ops");
            }
            return View("~/Views/Ops/UserDetails.cshtml", row);
        }

        // NAN-43: off days & leave for a guard of this company.
        [HttpPost("Users/{id:int}/OffDays")]
        [ValidateAntiForgeryToken]
        public Task<IActionResult> GuardOffDays(int id, string[]? days) =>
            OffDaysActionAsync(id, g => GuardTimeOffService.SaveOffDaysAsync(_db, g, days, Actor));

        [HttpPost("Users/{id:int}/Leave")]
        [ValidateAntiForgeryToken]
        public Task<IActionResult> GuardLeaveAdd(int id, string? type, string? start, string? end, string? note) =>
            OffDaysActionAsync(id, g => GuardTimeOffService.AddLeaveAsync(_db, g, type, start, end, note, Actor));

        [HttpPost("Users/{id:int}/Leave/Cancel")]
        [ValidateAntiForgeryToken]
        public Task<IActionResult> GuardLeaveCancel(int id, int timeOffId) =>
            OffDaysActionAsync(id, g => GuardTimeOffService.CancelLeaveAsync(_db, g, timeOffId, Actor));

        private async Task<IActionResult> OffDaysActionAsync(int id, Func<User, Task<(bool Ok, string Message)>> act)
        {
            var g = await _db.Users.FirstOrDefaultAsync(u => u.Id == id && u.Role == "Guard" && u.OrganizationId == OrgId);
            if (g == null || OrgId <= 0) return NotFound();
            var (ok, msg) = await act(g);
            TempData[ok ? "Success" : "Error"] = msg;
            return Redirect($"/Ops/Users/{id}#off-days");
        }

        [HttpPost("Users/{id:int}/Properties/Assign")]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> AssignProperty(int id, int propertyId)
        {
            var user = await LoadAssignableAdminAsync(id);
            if (user == null) return NotFound();
            if (!await PropertyAdminSetting.EnabledAsync(_db, OrgId))
            {
                TempData["Error"] = "Property admins are switched off for this company (Settings), so admins cannot be assigned to properties.";
                return RedirectToAction(nameof(Details), new { id });
            }
            var property = await _db.Properties.FirstOrDefaultAsync(p => p.Id == propertyId && p.OrganizationId == OrgId);
            if (property == null)
            {
                TempData["Error"] = "Choose a property in your organisation.";
                return RedirectToAction(nameof(Details), new { id });
            }
            if (!await _db.PropertyAdmins.AnyAsync(a => a.UserId == id && a.PropertyId == propertyId))
            {
                _db.PropertyAdmins.Add(new PropertyAdmin { UserId = id, PropertyId = propertyId });
                await _db.SaveChangesAsync();
                await OpsSupport.LogAuditAsync(_db, Actor, "Property", "Property Admin Assigned",
                    $"{user.Username ?? user.Email} -> property {property.Name} (ID {property.Id})");
            }
            TempData["Success"] = $"{user.Username ?? user.Email} assigned to {property.Name}.";
            return RedirectToAction(nameof(Details), new { id });
        }

        [HttpPost("Users/{id:int}/Properties/Remove")]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> RemoveProperty(int id, int propertyId)
        {
            var user = await LoadAssignableAdminAsync(id);
            if (user == null) return NotFound();
            var link = await _db.PropertyAdmins.FirstOrDefaultAsync(a => a.UserId == id && a.PropertyId == propertyId);
            if (link != null)
            {
                var name = await _db.Properties.AsNoTracking().Where(p => p.Id == propertyId).Select(p => p.Name).FirstOrDefaultAsync();
                _db.PropertyAdmins.Remove(link);
                await _db.SaveChangesAsync();
                await OpsSupport.LogAuditAsync(_db, Actor, "Property", "Property Admin Removed",
                    $"{user.Username ?? user.Email} removed from property {name ?? propertyId.ToString()} (ID {propertyId})");
                TempData["Success"] = $"{user.Username ?? user.Email} removed from {name ?? "the property"}.";
            }
            return RedirectToAction(nameof(Details), new { id });
        }

        private Task<User?> LoadAssignableAdminAsync(int id) =>
            _db.Users.FirstOrDefaultAsync(u => u.Id == id && u.OrganizationId == OrgId && OpsAccess.PropertyAssignableRoles.Contains(u.Role));

        /// <summary>Full next-of-kin phone / email / address for the masked card. Own organisation only, audited (values never logged).</summary>
        [HttpPost("Users/RevealNextOfKin")]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> RevealNextOfKin(int id)
        {
            Response.Headers["Cache-Control"] = "no-store";
            var orgId = OrgId;
            var k = await _db.GuardNextOfKin.AsNoTracking().Include(x => x.User)
                .FirstOrDefaultAsync(x => x.Id == id && x.User != null && x.User.OrganizationId == orgId && orgId > 0);
            if (k == null)
            {
                await OpsSupport.LogAuditAsync(_db, Actor, "Administration", "Next of Kin Reveal Denied",
                    "Reveal requested for a next of kin record that was not found in this organisation", "Warning");
                return NotFound(new { ok = false });
            }
            await OpsSupport.LogAuditAsync(_db, Actor, "Administration", "Next of Kin Viewed",
                $"Next-of-kin contact details shown for {k.User!.Role.ToLowerInvariant()} {k.User.Username ?? k.User.Email}");
            return Json(NextOfKinMasking.RevealPayload(k));
        }

        /// <summary>Org-scoped rows for the Users tabs (all users) or one user's detail page.</summary>
        private async Task<List<OpsUserRow>> BuildUserRowsAsync(int orgId, int? onlyUserId)
        {
            var uq = _db.Users.AsNoTracking().Where(u => u.OrganizationId == orgId);
            if (onlyUserId is int oid) uq = uq.Where(u => u.Id == oid);
            var users = await uq.OrderBy(u => u.Username ?? u.Email).ToListAsync();
            if (users.Count == 0) return new List<OpsUserRow>();
            var ids = users.Select(u => u.Id).ToList();

            var properties = await _db.Properties.AsNoTracking().Include(s => s.Zone).ThenInclude(z => z!.Region)
                .Where(s => s.OrganizationId == orgId).OrderBy(s => s.Name).ToListAsync();
            var zones = await _db.Zones.AsNoTracking().Include(z => z.Region).Where(z => z.OrganizationId == orgId).ToListAsync();
            var supRegions = await _db.SupervisorRegions.AsNoTracking().Include(x => x.Region)
                .Where(x => ids.Contains(x.UserId) && x.Region.OrganizationId == orgId).ToListAsync();
            var supZones = await _db.SupervisorZones.AsNoTracking().Include(x => x.Zone).ThenInclude(z => z.Region)
                .Where(x => ids.Contains(x.UserId) && x.Zone.OrganizationId == orgId).ToListAsync();
            var kin = await _db.GuardNextOfKin.AsNoTracking().Where(k => ids.Contains(k.UserId)).ToListAsync();
            var clientContacts = await _db.ClientContacts.AsNoTracking().Where(x => x.OrganizationId == orgId && ids.Contains(x.ClientUserId)).OrderBy(x => x.Id).ToListAsync();
            var supLinkRows = await SupervisorManagement.LinksAsync(_db, orgId);
            var propertyLinks = await _db.PropertyAdmins.AsNoTracking()
                .Where(a => ids.Contains(a.UserId))
                .Select(a => new { a.UserId, a.PropertyId })
                .ToListAsync();
            var open = users.Any(u => u.Role == "Guard")
                ? await _db.Attendance.AsNoTracking().Where(a => a.CheckOutTimestamp == null && a.Timestamp >= OnDuty.HardCutUtc() && (a.ExtendedUntilUtc ?? a.PlannedEndUtc ?? a.Timestamp.AddHours(OnDuty.FallbackShiftHours)) >= OnDuty.GraceCutUtc()).ToListAsync()
                : new List<Attendance>();
            var propertyNames = properties.ToDictionary(s => s.Id, s => s.Name);

            var rows = new List<OpsUserRow>();
            foreach (var u in users)
            {
                var row = new OpsUserRow { User = u, NextOfKin = kin.FirstOrDefault(k => k.UserId == u.Id) };
                switch (u.Role)
                {
                    case "Guard":
                    {
                        var property = u.AssignedPropertyId == null ? null : properties.FirstOrDefault(s => s.Id == u.AssignedPropertyId);
                        row.Property = property;
                        row.PropertyName = property?.Name;
                        row.ZoneName = property?.Zone?.Name;
                        row.RegionName = property?.Zone?.Region?.Name ?? (string.IsNullOrWhiteSpace(u.Region) ? null : u.Region);
                        var keys = OpsSupport.GuardKeys(u).ToList();
                        var att = open.FirstOrDefault(a => OpsSupport.MatchesGuard(keys, a.GuardId));
                        row.OnDuty = att != null;
                        row.LastCheckInUtc = att?.Timestamp;
                        if (att?.PropertyId is int sid && propertyNames.TryGetValue(sid, out var dn)) row.DutyPropertyName = dn;
                        break;
                    }
                    case "Supervisor":
                    {
                        // Scope matches SupervisorScope (NAN-47, ticked-only): linked properties (PropertySupervisors, the old
                        // Property.SupervisorUserId field and the legacy AssignedProperty name as fallbacks). Held zones and
                        // regions are still listed by name, but they no longer add properties by themselves.
                        var headedRegionIds = supRegions.Where(x => x.UserId == u.Id).Select(x => x.RegionId).ToHashSet();
                        var zoneIds = supZones.Where(x => x.UserId == u.Id).Select(x => x.ZoneId).ToHashSet();
                        foreach (var z in zones.Where(z => z.RegionId is int rid && headedRegionIds.Contains(rid)))
                            zoneIds.Add(z.Id);
                        var legacy = (u.AssignedProperty ?? "").Trim();
                        var covered = properties.Where(s =>
                            s.SupervisorUserId == u.Id
                            || supLinkRows.Any(l => l.SupervisorUserId == u.Id && l.PropertyId == s.Id)   // NAN-47: ticked-only, no whole-zone grant
                            || (legacy.Length > 0 && string.Equals(s.Name, legacy, StringComparison.OrdinalIgnoreCase))
                        ).ToList();
                        row.CoveredPropertyCount = covered.Count;
                        row.Properties = covered.Select(s => s.Name).Where(n => !string.IsNullOrWhiteSpace(n)).Distinct().OrderBy(n => n).ToList();
                        var regionNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                        foreach (var x in supRegions.Where(x => x.UserId == u.Id && !string.IsNullOrWhiteSpace(x.Region != null ? x.Region.Name : null)))
                            regionNames.Add(x.Region.Name);
                        foreach (var z in zones.Where(z => zoneIds.Contains(z.Id) && !string.IsNullOrWhiteSpace(z.Region != null ? z.Region.Name : null)))
                            regionNames.Add(z.Region!.Name);
                        foreach (var s in covered)
                        {
                            var rn = s.Zone?.Region?.Name;
                            if (!string.IsNullOrWhiteSpace(rn)) regionNames.Add(rn);
                        }
                        row.Regions = regionNames.OrderBy(n => n).ToList();
                        var zoneNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                        foreach (var x in supZones.Where(x => x.UserId == u.Id && !string.IsNullOrWhiteSpace(x.Zone != null ? x.Zone.Name : null)))
                            zoneNames.Add(x.Zone.Name);
                        foreach (var z in zones.Where(z => zoneIds.Contains(z.Id) && !string.IsNullOrWhiteSpace(z.Name)))
                            zoneNames.Add(z.Name);
                        foreach (var s in covered)
                        {
                            var zn = s.Zone?.Name;
                            if (!string.IsNullOrWhiteSpace(zn)) zoneNames.Add(zn);
                        }
                        row.Zones = zoneNames.OrderBy(n => n).ToList();
                        break;
                    }
                    case "Client":
                    {
                        row.OwnedProperties = properties.Where(p => p.ClientUserId == u.Id).ToList();
                        row.Properties = row.OwnedProperties.Select(p => p.Name).Distinct().OrderBy(n => n).ToList();
                        row.ClientContacts = clientContacts.Where(x => x.ClientUserId == u.Id).ToList();
                        break;
                    }
                }
                if (OpsAccess.CanAssignProperty(u.Role))
                {
                    var taken = propertyLinks.Where(a => a.UserId == u.Id).Select(a => a.PropertyId).ToHashSet();
                    row.AssignedProperties = properties.Where(p => taken.Contains(p.Id)).OrderBy(p => p.Name).ToList();
                    row.Properties = row.AssignedProperties.Select(p => p.Name).ToList();
                }
                if (u.Role == "Client" || u.Role == "PropertyAdmin")
                    row.PasswordState = PasswordStateFor(u);
                rows.Add(row);
            }
            return rows;
        }

        /// <summary>Not set / Default (hash matches the system default) / Must change (flag set) / Own.</summary>
        private static string PasswordStateFor(User u)
        {
            if (string.IsNullOrEmpty(u.PasswordHash)) return "Not set";
            var r = Hasher.VerifyHashedPassword(u, u.PasswordHash, PasswordPolicy.SharedDefault);
            if (r != Microsoft.AspNetCore.Identity.PasswordVerificationResult.Failed) return "Default";
            return u.MustChangePassword ? "Must change" : "Own";
        }

        private static readonly string[] PasswordActionRoles = { "Client", "PropertyAdmin" };

        private Task<User?> LoadPasswordTargetAsync(int id) =>
            _db.Users.FirstOrDefaultAsync(u => u.Id == id && u.OrganizationId == OrgId && PasswordActionRoles.Contains(u.Role));

        /// <summary>NAN-42: issues a fresh random temporary password (the old shared default is retired). Shown once to the admin, never logged or audited; the user must choose their own at next sign-in.</summary>
        [HttpPost("Users/{id:int}/ResetToDefaultPassword")]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> ResetToDefaultPassword(int id)
        {
            var user = await LoadPasswordTargetAsync(id);
            if (user == null) return NotFound();
            var temp = PasswordPolicy.GenerateTemporary();
            user.PasswordHash = Hasher.HashPassword(user, temp);
            user.MustChangePassword = true;
            await _db.SaveChangesAsync();
            var who = user.Username ?? user.Email ?? RefLabels.NoName;
            await OpsSupport.LogAuditAsync(_db, Actor, AuditTrail.Security, "Password Reset To Default",
                $"{user.Role} {who} given a new random temporary password; change required at next login");
            TempData["Success"] = $"{who} was given a new temporary password. They must set their own at next login." + PasswordPolicy.ShownOnce(temp);
            return RedirectToAction(nameof(Index), new { tab = "clients" });
        }

        /// <summary>Keep their current password but force a change at next sign-in.</summary>
        [HttpPost("Users/{id:int}/RequirePasswordChange")]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> RequirePasswordChange(int id)
        {
            var user = await LoadPasswordTargetAsync(id);
            if (user == null) return NotFound();
            user.MustChangePassword = true;
            await _db.SaveChangesAsync();
            var who = user.Username ?? user.Email ?? RefLabels.NoName;
            await OpsSupport.LogAuditAsync(_db, Actor, AuditTrail.Security, "Password Change Required",
                $"{user.Role} {who} must change password at next login");
            TempData["Success"] = $"{who} must set a new password at next login.";
            return RedirectToAction(nameof(Index), new { tab = "clients" });
        }

        // ---- NAN-24: switch an account off / on, and clear a sign-in lock ----------------------------------------

        private async Task<User?> LoadOrgUserAsync(int id)
        {
            var me = int.TryParse(User.FindFirst(ClaimTypes.NameIdentifier)?.Value, out var mine) ? mine : 0;
            return await _db.Users.FirstOrDefaultAsync(u => u.Id == id && u.Id != me && u.OrganizationId == OrgId && OrgId > 0 && u.Role != "SuperAdmin");
        }

        private static string TabFor(string? tab, User u) =>
            UserTabs.Any(t => t.Key == tab) ? tab! : UserTabs.FirstOrDefault(t => t.Roles.Contains(u.Role, StringComparer.OrdinalIgnoreCase)).Key ?? "admins";

        /// <summary>Disable (cannot sign in on any page; signed out on their next page) or enable an account of this organisation.</summary>
        [HttpPost("Users/{id:int}/SetDisabled")]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> SetDisabled(int id, bool disable, string? tab = null)
        {
            var user = await LoadOrgUserAsync(id);
            if (user == null) return NotFound();
            var who = user.Username ?? user.Email ?? RefLabels.NoName;
            if (user.IsDisabled != disable)
            {
                user.IsDisabled = disable;
                AuditTrail.Add(_db, AuditTrail.Security, disable ? "User Disabled" : "User Enabled", Actor,
                    $"{user.Role} {who} {(disable ? "disabled: cannot sign in" : "enabled: can sign in again")} | By: Operations Admin",
                    "Success", OrgId);
                await _db.SaveChangesAsync();
            }
            TempData["Success"] = disable ? $"{who} is disabled and can no longer sign in." : $"{who} is enabled and can sign in again.";
            return RedirectToAction(nameof(Index), new { tab = TabFor(tab, user) });
        }

        /// <summary>Clear a lock from too many failed sign-in attempts.</summary>
        [HttpPost("Users/{id:int}/Unlock")]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Unlock(int id, string? tab = null)
        {
            var user = await LoadOrgUserAsync(id);
            if (user == null) return NotFound();
            var who = user.Username ?? user.Email ?? RefLabels.NoName;
            user.LockoutEndUtc = null;
            user.FailedLoginCount = 0;
            AuditTrail.Add(_db, AuditTrail.Security, "Account Unlocked", Actor, $"{user.Role} {who} sign-in lock cleared | By: Operations Admin", "Success", OrgId);
            await _db.SaveChangesAsync();
            TempData["Success"] = $"{who} is unlocked and can try to sign in again.";
            return RedirectToAction(nameof(Index), new { tab = TabFor(tab, user) });
        }

        [HttpGet("Users/Create")]
        public async Task<IActionResult> Create(string? role = null, int? propertyId = null, string? returnUrl = null)
        {
            Nav("users");
            if (OrgId <= 0)
            {
                TempData["Error"] = "Your account is not linked to an organisation.";
                return RedirectToAction(nameof(Index));
            }
            var selected = _provisioning.NormalizeRole(role);
            var preselected = selected != null && AllowedCreateRoles.Contains(selected);
            // Stay on step 1. A ?role= value only preselects the dropdown; the admin still confirms it.
            // From a property page: preselect that property (same organisation only) and come back to it afterwards.
            UserProvisionRequest? seed = null;
            if (propertyId is int pre && pre > 0 && await _db.Properties.AnyAsync(x => x.Id == pre && x.OrganizationId == OrgId))
                seed = new UserProvisionRequest { PropertyId = pre };
            ViewBag.ReturnUrl = SafePropertyReturn(returnUrl);
            await PopulateWizardAsync(preselected ? selected! : "", 1, seed, null, null);
            return View("~/Views/Ops/CreateUser.cshtml");
        }

        /// <summary>
        /// Final POST of the five-step wizard (Role, Details, Credentials, Access, Review). The steps are one form;
        /// everything is validated here and the wizard reopens on the first step that has an error.
        /// </summary>
        [HttpPost("Users/Create")]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Create(
            UserProvisionRequest input,
            [Bind(Prefix = "nok")] NextOfKinInput? nok,
            [Bind(Prefix = "cc")] ClientContactInput? cc,
            List<string>? perms,
            List<string>? permsShown,
            string? returnUrl = null,
            IFormFile? GuardPhotoFile = null,
            string? GuardPhotoBase64 = null,
            IFormFile? GuardPhotoUpload = null,
            string? GuardPhotoKeep = null)
        {
            Nav("users");
            ViewBag.ReturnUrl = SafePropertyReturn(returnUrl);
            var orgId = OrgId;
            if (orgId <= 0)
            {
                TempData["Error"] = "Your account is not linked to an organisation.";
                return RedirectToAction(nameof(Index));
            }
            input ??= new UserProvisionRequest();
            input.SentByEmail = User.FindFirstValue(ClaimTypes.Name) ?? User.Identity?.Name ?? Actor;
            var role = _provisioning.NormalizeRole(input.Role) ?? "";

            // Supervisor scope comes from the multi-select chips on the Access step.
            if (role == "Supervisor") input.ScopeKind = "multi";

            // Wizard-only checks first (the service does the rest).
            var stepErrors = new List<(int Step, string Error)>();
            nok ??= new NextOfKinInput();
            cc ??= new ClientContactInput();
            if (string.IsNullOrEmpty(role) || !AllowedCreateRoles.Contains(role))
            {
                return await RedisplayAsync(input, nok, perms, permsShown,
                    new List<(int Step, string Error)> { (1, "Choose a role.") }, cc);
            }
            if (role == "Guard")
            {
                // Mandatory for guards: full name, relationship and phone.
                if (nok.IsEmpty)
                    stepErrors.Add((2, "Next of kin is required for guards: enter their full name, relationship and phone."));
                else
                {
                    foreach (var e in nok.Validate()) stepErrors.Add((2, e));
                    if (string.IsNullOrWhiteSpace(nok.Relationship))
                        stepErrors.Add((2, "Next of kin: choose the relationship (required for guards)."));
                }
            }
            else if (role == "Supervisor")
            {
                // Optional for supervisors; validated only when something is entered.
                foreach (var e in nok.Validate()) stepErrors.Add((2, e));
            }
            if (role == "Client")
            {
                foreach (var e in cc.Validate()) stepErrors.Add((2, e));
            }
            if (role == "Guard")
            {
                // Guard photos: optional registered photo from the camera box on step 2.
                var (photo, photoErr) = await GuardProfilePhotos.ReadOrKeptAsync(GuardPhotoFile, GuardPhotoBase64, GuardPhotoUpload, GuardPhotoKeep, Actor);
                if (photoErr != null) stepErrors.Add((2, photoErr + " (Take the photo again before creating the guard.)"));
                input.GuardPhoto = photo;
            }
            if (stepErrors.Count > 0)
                return await RedisplayAsync(input, nok, perms, permsShown, stepErrors, cc);

            var options = new UserProvisionOptions
            {
                AllowedRoles = AllowedCreateRoles,
                SupervisorScopeRequired = false,
                ClientPropertiesRequired = false,
                AllowClientInvitation = true
            };
            var result = await _provisioning.CreateAsync(orgId, input, options, Actor);
            if (!result.Succeeded)
            {
                return await RedisplayAsync(input, nok, perms, permsShown,
                    result.Errors.Select(e => (StepForError(role, e), e)).ToList(), cc);
            }

            // Extras saved after the account exists: next of kin (guards, supervisors), client contact
            // details on owned properties, and per-user permission overrides.
            var extras = new List<string>();
            if (result.User != null)
            {
                if (role == "Client" && cc.HasPropertyFields)
                {
                    var owned = await _db.Properties.Where(p => p.OrganizationId == orgId && p.ClientUserId == result.User.Id).ToListAsync();
                    if (owned.Count == 0)
                        extras.Add("contact person / address not saved (link a property to store them)");
                    else if (cc.ApplyToProperties)
                    {
                        var filled = 0;
                        foreach (var p in owned) filled += cc.FillBlanks(p, result.User.PhoneNumber);
                        if (filled > 0)
                        {
                            await _db.SaveChangesAsync();
                            extras.Add($"contact details added to {owned.Count} owned propert{(owned.Count == 1 ? "y" : "ies")}");
                        }
                    }
                }
                if ((role == "Guard" || role == "Supervisor") && !nok.IsEmpty)
                {
                    var kin = new GuardNextOfKin { UserId = result.User.Id, CreatedAt = DateTime.UtcNow, UpdatedBy = Actor };
                    nok.ApplyTo(kin);
                    _db.GuardNextOfKin.Add(kin);
                    await _db.SaveChangesAsync();
                    extras.Add(string.IsNullOrEmpty(kin.AlternatePhoneNumber) ? "next of kin saved" : "next of kin saved (with other number)");
                }
                var overridable = PermissionKeys.OverridableKeysFor(role);
                var shown = (permsShown ?? new()).Where(k => overridable.Contains(k)).ToList();
                if (shown.Count > 0)
                {
                    var ticked = new HashSet<string>(perms ?? new(), StringComparer.OrdinalIgnoreCase);
                    var wanted = shown.ToDictionary(k => k, k => ticked.Contains(k), StringComparer.OrdinalIgnoreCase);
                    var count = await _permissions.SaveUserOverridesAsync(orgId, result.User.Id, role, wanted);
                    if (count > 0)
                    {
                        extras.Add($"{count} permission change(s) for this user only");
                        await OpsSupport.LogAuditAsync(_db, Actor, "Administration", "User Permissions Set",
                            $"{count} permission override(s) set for {result.User.Username ?? result.User.Email} ({role}) at creation");
                    }
                }
            }

            if (result.Invitation != null && result.Email != null)
            {
                var token = result.Invitation.Token;
                var link = Url.Action("Register", "Client", new { token }, Request.Scheme)!;
                var orgName = OpsAccess.OrgName(User);
                var subject = string.IsNullOrWhiteSpace(orgName) || orgName == "Organisation"
                    ? "Your client invitation"
                    : $"{orgName}: your client invitation";
                var html = ClientOnboarding.BuildEmail(
                    string.IsNullOrWhiteSpace(orgName) || orgName == "Organisation" ? "You're invited" : $"{orgName} invited you",
                    (string.IsNullOrWhiteSpace(orgName) || orgName == "Organisation" ? "You have" : $"{orgName} has")
                        + " invited you to the client portal. Click the button below to enter your details, choose how many guards you want on site, and set your own password.",
                    "Complete your registration", link, result.Invitation.ExpiresAt, orgName);
                var (emailed, error) = await SendEmailAsync(result.Email, subject, html);
                ShowLinkResult(result.Email, link, emailed, error, "invite");
                if (emailed) TempData["Success"] = $"Invitation emailed to {result.Email}.";
                return RedirectToAction(nameof(Create), new { role = "Client" });
            }

            if (result.SendSetPasswordLink && result.Email != null)
            {
                if (result.ClientPortal)
                {
                    var (link, expiresUtc) = await IssueSetPasswordTokenAsync(result.Email, clientPortal: true);
                    var html = ClientOnboarding.BuildEmail("Set your password",
                        "Your client account has been created. Click the button below to set your own password and sign in.",
                        "Set your password", link, expiresUtc);
                    var (emailed, error) = await SendEmailAsync(result.Email, "Set your password", html);
                    ShowLinkResult(result.Email, link, emailed, error, "password");
                    if (emailed) TempData["Success"] = $"Account created and a set-password email was sent to {result.Email}.";
                }
                else
                {
                    await IssueAndSendSetPasswordAsync(result.Email, result.SetPasswordKind ?? result.Role.ToLowerInvariant(),
                        result.SetPasswordIntro ?? "Your account has been created. Click the button below to set your own password and sign in.");
                }
            }
            else if (!string.IsNullOrEmpty(result.SuccessMessage))
            {
                TempData["Success"] = result.SuccessMessage;
            }
            if (extras.Count > 0)
            {
                var msg = TempData.Peek("Success") as string;
                TempData["Success"] = (string.IsNullOrEmpty(msg) ? $"{result.Role} created." : msg) + " Also: " + string.Join("; ", extras) + ".";
            }

            if (result.Invitation == null && result.SendSetPasswordLink && TempData.Peek("InviteLink") is string)
            {
                // Link could not be emailed: stay on the wizard so the copy-link box is shown.
                return RedirectToAction(nameof(Create), new { role = result.Role });
            }
            if (role == "Guard" && SafePropertyReturn(returnUrl) is string backToProperty)
                return Redirect(backToProperty);
            // Land on the Users tab for the new account's role.
            var tabKey = UserTabs.FirstOrDefault(t => t.Roles.Contains(result.Role, StringComparer.OrdinalIgnoreCase)).Key ?? "admins";
            return RedirectToAction(nameof(Index), new { tab = tabKey });
        }

        /// <summary>Only an Ops property page path (/Ops/Properties/{id}) is accepted as a return target.</summary>
        private static string? SafePropertyReturn(string? url) =>
            !string.IsNullOrWhiteSpace(url) && System.Text.RegularExpressions.Regex.IsMatch(url, @"^/Ops/Properties/\d+(#[a-z]+)?$") ? url : null;

        /// <summary>Which wizard step an error from the provisioning service belongs to (2 Details, 3 Credentials, 4 Access).</summary>
        internal static int StepForError(string role, string error)
        {
            var e = (error ?? "").ToLowerInvariant();
            if (e.Contains("not allowed to create")) return 1;
            if (e.Contains("next of kin")) return 2;
            if (role == "Guard")
            {
                if (e.Contains("guard name") || e.Contains("phone") || e.Contains("valid email")) return 2;
                if (e.Contains("work id") || e.Contains("username") || e.Contains("password") || e.Contains("already exists")) return 3;
                if (e.Contains("property") || e.Contains("scope")) return 4;
                return 2;
            }
            if (e.Contains("username")) return 2;
            if (e.Contains("email") || e.Contains("password") || e.Contains("invitation")) return 3;
            if (e.Contains("region") || e.Contains("zone") || e.Contains("property") || e.Contains("propert")) return 4;
            return 2;
        }

        // ---- NAN5: "Add next of kin" from the Users > Guards More row (only guards with none yet) ----

        private Task<User?> FindOrgGuardAsync(int id) =>
            _db.Users.FirstOrDefaultAsync(u => u.Id == id && u.OrganizationId == OrgId && OrgId > 0 && u.Role == "Guard");

        [HttpGet("Users/{id:int}/NextOfKin")]
        public async Task<IActionResult> AddNextOfKin(int id)
        {
            Nav("users");
            var guard = await FindOrgGuardAsync(id);
            if (guard == null) return NotFound();
            if (await _db.GuardNextOfKin.AnyAsync(k => k.UserId == id)) return Redirect($"/Ops/Users/{id}");
            ViewBag.Guard = guard;
            return View("~/Views/Ops/UserNextOfKin.cshtml", new NextOfKinInput());
        }

        [HttpPost("Users/{id:int}/NextOfKin")]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> AddNextOfKin(int id, [Bind(Prefix = "nok")] NextOfKinInput? nok)
        {
            Nav("users");
            var guard = await FindOrgGuardAsync(id);
            if (guard == null) return NotFound();
            var who = guard.Username ?? guard.Email ?? RefLabels.NoName;
            if (await _db.GuardNextOfKin.AnyAsync(k => k.UserId == id))
            {
                TempData["Error"] = $"{who} already has a next of kin. Open the full profile to see it.";
                return RedirectToAction(nameof(Index), new { tab = "guards" });
            }
            nok ??= new NextOfKinInput();
            var errors = new List<string>();
            if (string.IsNullOrWhiteSpace(nok.FullName)) errors.Add("Next of kin: enter the full name.");
            // Format check only: a next of kin's phone may be shared with other people, so no uniqueness check here.
            if (string.IsNullOrWhiteSpace(nok.PhoneNumber)) errors.Add("Next of kin: enter a phone number.");
            else if (PhoneNumbers.Normalize(nok.PhoneNumber) == null) errors.Add("Next of kin phone: " + PhoneNumbers.InvalidMessage);
            // Same format check for the optional other number (blank is fine; Validate also rejects a copy of the main number).
            if (!string.IsNullOrWhiteSpace(nok.AlternatePhoneNumber) && PhoneNumbers.Normalize(nok.AlternatePhoneNumber) == null)
                errors.Add("Next of kin other phone: " + PhoneNumbers.InvalidMessage);
            if (errors.Count == 0) errors.AddRange(nok.Validate());
            if (errors.Count > 0)
            {
                foreach (var e in errors.Distinct()) ModelState.AddModelError("", e);
                ViewBag.Guard = guard;
                nok.NationalIdNumber = null; // never echo an ID back into the page
                return View("~/Views/Ops/UserNextOfKin.cshtml", nok);
            }
            var kin = new GuardNextOfKin { UserId = guard.Id, CreatedAt = DateTime.UtcNow, UpdatedBy = EmergencyExitService.Trunc(Actor, 256) };
            nok.ApplyTo(kin);
            _db.GuardNextOfKin.Add(kin);
            // Audit names the record, never the phone, ID or email.
            AuditTrail.Add(_db, "Administration", "Guard Next of Kin Added", Actor,
                $"Next of kin recorded for guard {who}: {kin.FullName} ({kin.RelationshipDisplay}){NextOfKinInput.OtherNumberNote(kin)} | By: Operations Admin", "Success", OrgId);
            await _db.SaveChangesAsync();
            TempData["Success"] = $"Next of kin added for {who}.";
            return RedirectToAction(nameof(Index), new { tab = "guards" });
        }

        // ---- NAN6/6b: Users > Clients > More > Edit: the client's own contact details and their additional contacts (ClientContacts) ----

        private Task<User?> FindOrgClientAsync(int id) =>
            _db.Users.FirstOrDefaultAsync(u => u.Id == id && u.OrganizationId == OrgId && OrgId > 0 && u.Role == "Client");

        private async Task<IActionResult> ClientEditViewAsync(User u, OpsClientContactsInput input)
        {
            Nav("users");
            ViewBag.Client = u;
            ViewBag.PropertyNames = await _db.Properties.AsNoTracking().Where(p => p.OrganizationId == OrgId && p.ClientUserId == u.Id)
                .OrderBy(p => p.Name).Select(p => new { p.Id, p.Name }).ToDictionaryAsync(p => p.Id, p => p.Name);
            // always offer one empty row to add a contact
            if (!input.Contacts.Any(c => c.Id == 0)) input.Contacts.Add(new OpsClientContactInput());
            return View("~/Views/Ops/ClientEdit.cshtml", input);
        }

        [HttpGet("Users/{id:int}/EditClient")]
        public async Task<IActionResult> EditClient(int id)
        {
            var u = await FindOrgClientAsync(id);
            if (u == null) return NotFound();
            var contacts = await _db.ClientContacts.AsNoTracking().Where(x => x.ClientUserId == u.Id && x.OrganizationId == OrgId).OrderBy(x => x.Id)
                .Select(x => new OpsClientContactInput { Id = x.Id, PropertyId = x.PropertyId, FullName = x.FullName, Relationship = x.Relationship, PhoneNumber = x.PhoneNumber, Email = x.Email })
                .ToListAsync();
            return await ClientEditViewAsync(u, new OpsClientContactsInput { Name = u.Username, Email = u.Email, Phone = u.PhoneNumber, Phone2 = u.SecondaryPhoneNumber, Contacts = contacts });
        }

        [HttpPost("Users/{id:int}/EditClient")]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> EditClient(int id, OpsClientContactsInput input)
        {
            var u = await FindOrgClientAsync(id);
            if (u == null) return NotFound();
            input ??= new OpsClientContactsInput();
            input.Contacts ??= new List<OpsClientContactInput>();
            var name = input.Name?.Trim() ?? ""; var email = input.Email?.Trim().ToLowerInvariant() ?? "";
            var errors = new List<string>();
            if (name.Length == 0 || name.Length > 150) errors.Add("Enter the client's full name (150 characters at most).");
            else if (await _db.Users.IgnoreQueryFilters().AnyAsync(x => x.Username != null && x.Username.ToLower() == name.ToLower() && x.Id != u.Id))
                errors.Add($"There is already a user called '{name}'.");
            // Login phones: format + no duplicates across all users (primary and other number).
            var (phoneNorm, pErr) = await PhoneNumbers.ValidateAsync(_db, input.Phone, u.Id, required: true, label: "Phone");
            if (pErr != null) errors.Add(pErr);
            var (phone2Norm, p2Err) = await PhoneNumbers.ValidateAsync(_db, input.Phone2, u.Id, label: "Other number", sameAs: input.Phone);
            if (p2Err != null) errors.Add(p2Err);
            if (email.Length == 0 || email.Length > 150 || !new System.ComponentModel.DataAnnotations.EmailAddressAttribute().IsValid(email)) errors.Add("Enter a valid email address.");
            else if (await _db.Users.IgnoreQueryFilters().AnyAsync(x => x.Email != null && x.Email.ToLower() == email && x.Id != u.Id))
                errors.Add("Another account already uses this email.");

            var propIds = await _db.Properties.AsNoTracking().Where(p => p.OrganizationId == OrgId && p.ClientUserId == u.Id).Select(p => p.Id).ToListAsync();
            var existing = await _db.ClientContacts.Where(x => x.ClientUserId == u.Id && x.OrganizationId == OrgId).ToListAsync();
            var plan = new List<(ClientContact? Row, OpsClientContactInput In, string? Phone, string? Mail)>();
            var n = 0;
            foreach (var ci in input.Contacts)
            {
                n++;
                var row = ci.Id > 0 ? existing.FirstOrDefault(x => x.Id == ci.Id) : null;
                if (ci.Id > 0 && row == null) continue; // not this client's contact
                var cn = string.IsNullOrWhiteSpace(ci.FullName) ? null : ci.FullName.Trim();
                var rel = string.IsNullOrWhiteSpace(ci.Relationship) ? null : ci.Relationship.Trim();
                var ce = string.IsNullOrWhiteSpace(ci.Email) ? null : ci.Email.Trim().ToLowerInvariant();
                var blank = cn == null && rel == null && ce == null && string.IsNullOrWhiteSpace(ci.PhoneNumber);
                if (ci.Remove || (row == null && blank)) { plan.Add((row, ci, null, null)); continue; }
                var label = $"Additional contact {n}";
                string? cp = null;
                // Additional contact: format check only (the number may be shared, e.g. a relative or office line).
                if (!string.IsNullOrWhiteSpace(ci.PhoneNumber))
                {
                    cp = PhoneNumbers.Normalize(ci.PhoneNumber);
                    if (cp == null) errors.Add($"{label} phone: {PhoneNumbers.InvalidMessage}");
                }
                if (cn == null) errors.Add($"{label}: enter a name (or tick Remove).");
                else if (cn.Length > 150) errors.Add($"{label}: name is 150 characters at most.");
                if (rel != null && rel.Length > 60) errors.Add($"{label}: relationship / role is 60 characters at most.");
                if (ce != null && (ce.Length > 150 || !new System.ComponentModel.DataAnnotations.EmailAddressAttribute().IsValid(ce)))
                    errors.Add($"{label} email: enter a valid email address, or leave it empty.");
                if (ci.PropertyId is int pid && !propIds.Contains(pid)) errors.Add($"{label}: choose one of this client's properties.");
                plan.Add((row, ci, cp, ce));
            }
            if (errors.Count > 0)
            {
                foreach (var e in errors) ModelState.AddModelError("", e);
                return await ClientEditViewAsync(u, input);
            }

            var changed = new List<string>();
            if (!string.Equals(u.Username, name, StringComparison.Ordinal)) changed.Add("name");
            if (!string.Equals(u.Email, email, StringComparison.Ordinal)) changed.Add("email");
            if (!string.Equals(u.PhoneNumber ?? "", phoneNorm ?? "", StringComparison.Ordinal)) changed.Add("phone");
            if (!string.Equals(u.SecondaryPhoneNumber ?? "", phone2Norm ?? "", StringComparison.Ordinal)) changed.Add("other number");
            var oldKeys = new[] { u.Username, u.Email }.Where(k => !string.IsNullOrWhiteSpace(k)).Select(k => k!.ToLower()).ToList();
            var keysChanged = changed.Contains("name") || changed.Contains("email");
            u.Username = name; u.Email = email; u.PhoneNumber = phoneNorm; u.SecondaryPhoneNumber = phone2Norm;

            int added = 0, updated = 0, removed = 0;
            var actor = EmergencyExitService.Trunc(Actor, 256);
            foreach (var (row, ci, cp, ce) in plan)
            {
                var cn = ci.FullName?.Trim(); var rel = string.IsNullOrWhiteSpace(ci.Relationship) ? null : ci.Relationship.Trim();
                if (ci.Remove || (row == null && string.IsNullOrWhiteSpace(cn)))
                {
                    if (row != null) { _db.ClientContacts.Remove(row); removed++; }
                    continue;
                }
                if (row == null)
                {
                    _db.ClientContacts.Add(new ClientContact
                    {
                        OrganizationId = OrgId, ClientUserId = u.Id, PropertyId = ci.PropertyId, FullName = cn!, Relationship = rel,
                        PhoneNumber = cp, Email = ce, CreatedAt = DateTime.UtcNow, UpdatedBy = actor
                    });
                    added++;
                }
                else if (row.FullName != cn || row.Relationship != rel || row.PhoneNumber != cp || row.Email != ce || row.PropertyId != ci.PropertyId)
                {
                    row.FullName = cn!; row.Relationship = rel; row.PhoneNumber = cp; row.Email = ce; row.PropertyId = ci.PropertyId;
                    row.UpdatedAt = DateTime.UtcNow; row.UpdatedBy = actor;
                    updated++;
                }
            }
            if (added > 0) changed.Add($"{added} additional contact(s) added");
            if (updated > 0) changed.Add($"{updated} additional contact(s) updated");
            if (removed > 0) changed.Add($"{removed} additional contact(s) removed");
            if (changed.Count == 0)
            {
                TempData["Success"] = "No changes to save.";
                return RedirectToAction(nameof(Index), new { tab = "clients" });
            }
            // Audit lists what changed, never names, phone numbers or emails of contacts.
            AuditTrail.Add(_db, "Client", "Client Contacts Updated", Actor,
                $"Client ID {u.Id} updated from Users > Clients: {string.Join(", ", changed)} | By: Operations Admin", "Success", OrgId);
            await _db.SaveChangesAsync();
            if (keysChanged)
            {
                // keep the in-memory sign-in lookup in step with the new name / email (same as the Properties page edit)
                foreach (var k in oldKeys) { AccountController.Users.Remove(k); AccountController.UserOrganizations.Remove(k); }
                foreach (var k in new[] { name.ToLower(), email })
                {
                    AccountController.Users[k] = (string.Empty, "Client", u.AssignedProperty ?? string.Empty, u.Region ?? string.Empty);
                    AccountController.UserOrganizations[k] = u.OrganizationId ?? 0;
                }
            }
            TempData["Success"] = $"Contact details saved for {name}.";
            return RedirectToAction(nameof(Index), new { tab = "clients" });
        }

        // ---- Per-user access (permission overrides) -------------------------------------

        [HttpGet("Users/{id:int}/Access")]
        public async Task<IActionResult> Access(int id)
        {
            Nav("users");
            var user = await FindOrgUserAsync(id);
            if (user == null) return NotFound();
            await PopulateAccessAsync(user);
            return View("~/Views/Ops/UserAccess.cshtml", user);
        }

        [HttpPost("Users/{id:int}/Access")]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Access(int id, List<string>? perms, bool resetDefaults = false)
        {
            Nav("users");
            var user = await FindOrgUserAsync(id);
            if (user == null) return NotFound();
            var keys = PermissionKeys.OverridableKeysFor(user.Role);
            if (keys.Count == 0)
            {
                TempData["Error"] = $"{user.Role} accounts have no per-user permissions to change.";
                return RedirectToAction(nameof(Access), new { id });
            }
            Dictionary<string, bool> wanted;
            if (resetDefaults)
            {
                var baseline = await _permissions.GetRoleBaselineAsync(OrgId, user.Role);
                wanted = keys.ToDictionary(k => k, k => baseline.TryGetValue(k, out var b) && b, StringComparer.OrdinalIgnoreCase);
            }
            else
            {
                var ticked = new HashSet<string>(perms ?? new(), StringComparer.OrdinalIgnoreCase);
                wanted = keys.ToDictionary(k => k, k => ticked.Contains(k), StringComparer.OrdinalIgnoreCase);
            }
            var count = await _permissions.SaveUserOverridesAsync(OrgId, user.Id, user.Role, wanted);
            await OpsSupport.LogAuditAsync(_db, Actor, AuditTrail.Security, "User Permissions Updated",
                $"Permissions for {user.Username ?? user.Email} ({user.Role}) saved: {count} override(s)", organizationId: OrgId);
            TempData["Success"] = count == 0
                ? $"Access for {user.Username ?? user.Email} now follows the {user.Role} defaults."
                : $"Access saved for {user.Username ?? user.Email}: {count} change(s) from the {user.Role} defaults.";
            return RedirectToAction(nameof(Access), new { id });
        }

        private Task<User?> FindOrgUserAsync(int id)
        {
            var orgId = OrgId;
            return _db.Users.AsNoTracking().FirstOrDefaultAsync(u => u.Id == id && u.OrganizationId == orgId);
        }

        private async Task PopulateAccessAsync(User user)
        {
            var keys = PermissionKeys.OverridableKeysFor(user.Role);
            ViewBag.Keys = keys;
            ViewBag.Baseline = keys.Count == 0 ? new Dictionary<string, bool>() : await _permissions.GetRoleBaselineAsync(OrgId, user.Role);
            ViewBag.Overrides = keys.Count == 0 ? new Dictionary<string, bool>() : await _permissions.GetUserOverridesAsync(user.Id);
        }

        [HttpGet("Users/Create/scope-preview")]
        public async Task<IActionResult> ScopePreview(string? kind, int? regionId, int? zoneId, int? propertyId)
        {
            var orgId = OrgId;
            if (orgId <= 0) return Json(new { ok = false });
            var text = await _provisioning.ScopePreviewTextAsync(orgId, kind, regionId, zoneId, propertyId);
            if (text == null) return Json(new { ok = false });
            return Json(new { ok = true, text });
        }

        private async Task<IActionResult> RedisplayAsync(UserProvisionRequest input, NextOfKinInput? nok,
            List<string>? perms, List<string>? permsShown, List<(int Step, string Error)> errors, ClientContactInput? cc = null)
        {
            foreach (var (_, err) in errors)
                ModelState.AddModelError("", err);
            var selected = _provisioning.NormalizeRole(input.Role);
            if (selected == null || !AllowedCreateRoles.Contains(selected))
                selected = "";
            var step = errors.Count == 0 ? 1 : errors.Min(e => e.Step);
            await PopulateWizardAsync(selected, step, input, nok, permsShown != null && permsShown.Count > 0 ? perms ?? new() : null);
            ViewBag.ClientContact = cc ?? new ClientContactInput();
            ViewBag.StepErrors = errors.Select(e => new KeyValuePair<int, string>(e.Step, e.Error)).ToList();
            // Guard photos: keep the checked photo so it survives the error round trip.
            if (selected == "Guard" && input.GuardPhoto != null)
                (ViewData["GuardPhotoKeepToken"], ViewData["GuardPhotoKeepPreview"]) = GuardProfilePhotos.Hold(input.GuardPhoto, Actor);
            return View("~/Views/Ops/CreateUser.cshtml");
        }

        private async Task PopulateWizardAsync(string selectedRole, int step, UserProvisionRequest? input, NextOfKinInput? nok, List<string>? tickedPerms)
        {
            var orgId = OrgId;
            ViewBag.AvailableRegions = await _db.Regions.Where(r => r.OrganizationId == orgId && r.IsActive).OrderBy(r => r.Name).ToListAsync();
            ViewBag.AvailableZones = await _db.Zones.Include(z => z.Region).Where(z => z.OrganizationId == orgId).OrderBy(z => z.Name).ToListAsync();
            ViewBag.AvailableProperties = await _db.Properties.Include(s => s.Zone).Where(s => s.OrganizationId == orgId && s.IsActive).OrderBy(s => s.Name).ToListAsync();
            ViewBag.SelectedRole = selectedRole;
            ViewBag.WizardStep = step;
            ViewBag.AllowedRoles = AllowedCreateRoles.ToList();
            ViewBag.EmailConfigured = _emailSender.IsConfigured;
            ViewBag.Input = input;
            ViewBag.Nok = nok ?? new NextOfKinInput();
            ViewBag.TickedPerms = tickedPerms;
            var baselines = new Dictionary<string, Dictionary<string, bool>>();
            foreach (var r in new[] { "Supervisor", "Guard" })
                baselines[r] = await _permissions.GetRoleBaselineAsync(orgId, r);
            ViewBag.PermBaselines = baselines;
        }

        private async Task IssueAndSendSetPasswordAsync(string email, string kind, string intro)
        {
            var (link, expiresUtc) = await IssueSetPasswordTokenAsync(email, clientPortal: false);
            var html = ClientOnboarding.BuildEmail("Set your password", intro, "Set your password", link, expiresUtc);
            var (emailed, error) = await SendEmailAsync(email, "Set your password", html);
            ShowLinkResult(email, link, emailed, error, "password");
            if (emailed) TempData["Success"] = $"Account created and a set-password email was sent to {email}.";
        }

        private void ShowLinkResult(string email, string link, bool emailed, string? error, string kind)
        {
            TempData["InviteLink"] = emailed ? null : link;
            TempData["InviteEmail"] = email;
            TempData["InviteEmailed"] = emailed;
            TempData["InviteEmailError"] = error;
            TempData["InviteKind"] = kind;
        }

        private async Task<(string Link, DateTime ExpiresUtc)> IssueSetPasswordTokenAsync(string email, bool clientPortal)
        {
            var tok = await ClientOnboarding.IssueSetPasswordTokenAsync(_db, email);
            var link = clientPortal
                ? Url.Action("SetPassword", "Client", new { token = tok.Token }, Request.Scheme)!
                : Url.Action("SetPassword", "Account", new { token = tok.Token }, Request.Scheme)!;
            return (link, tok.ExpiresAt);
        }

        private async Task<(bool Emailed, string? Error)> SendEmailAsync(string to, string subject, string html)
        {
            if (!_emailSender.IsConfigured) return (false, null);
            try
            {
                await _emailSender.SendAsync(to, subject, html);
                return (true, null);
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Failed to send onboarding email to {Recipient}", to);
                return (false, ex.Message);
            }
        }
    }

    /// <summary>Client "contact details" on wizard step 2 (posted with the "cc." prefix). The phone goes on
    /// User.PhoneNumber; contact person, contact email and address have no column on Users, so they are
    /// stored on the client's owned properties (empty fields only).</summary>
    public class ClientContactInput
    {
        public string? ContactName { get; set; }
        public string? ContactEmail { get; set; }
        public string? Address { get; set; }
        public bool ApplyToProperties { get; set; } = true;

        public bool HasPropertyFields =>
            !string.IsNullOrWhiteSpace(ContactName) || !string.IsNullOrWhiteSpace(ContactEmail) || !string.IsNullOrWhiteSpace(Address);

        private static string? Clean(string? v, int max)
        {
            if (string.IsNullOrWhiteSpace(v)) return null;
            v = v.Trim();
            return v.Length > max ? v.Substring(0, max) : v;
        }

        public List<string> Validate()
        {
            var errors = new List<string>();
            ContactName = Clean(ContactName, 150);
            ContactEmail = Clean(ContactEmail, 150)?.ToLowerInvariant();
            Address = Clean(Address, 300);
            if (ContactEmail != null && !new System.ComponentModel.DataAnnotations.EmailAddressAttribute().IsValid(ContactEmail))
                errors.Add("Contact email: enter a valid email address, or leave it empty.");
            return errors;
        }

        /// <summary>Fills empty contact fields on a property. Returns how many fields were set.</summary>
        public int FillBlanks(Property p, string? phone)
        {
            var n = 0;
            if (string.IsNullOrWhiteSpace(p.ContactName) && ContactName != null) { p.ContactName = ContactName; n++; }
            if (string.IsNullOrWhiteSpace(p.ContactEmail) && ContactEmail != null) { p.ContactEmail = ContactEmail; n++; }
            if (string.IsNullOrWhiteSpace(p.Address) && Address != null) { p.Address = Address; n++; }
            var ph = string.IsNullOrWhiteSpace(phone) ? null : (phone.Trim().Length > 30 ? phone.Trim().Substring(0, 30) : phone.Trim());
            if (n > 0 && string.IsNullOrWhiteSpace(p.ContactPhone) && ph != null) { p.ContactPhone = ph; n++; }
            return n;
        }
    }

    /// <summary>NAN6: Users > Clients > Edit form.</summary>
    public class OpsClientContactsInput
    {
        public string? Name { get; set; }
        public string? Email { get; set; }
        public string? Phone { get; set; }
        public string? Phone2 { get; set; }
        public List<OpsClientContactInput> Contacts { get; set; } = new();
    }

    /// <summary>NAN6b: one additional contact row (ClientContacts). Id 0 = new; Remove deletes an existing row.</summary>
    public class OpsClientContactInput
    {
        public int Id { get; set; }
        public int? PropertyId { get; set; }
        public string? FullName { get; set; }
        public string? Relationship { get; set; }
        public string? PhoneNumber { get; set; }
        public string? Email { get; set; }
        public bool Remove { get; set; }
    }

    /// <summary>One row on the Ops Users tabs / detail page.</summary>
    /// <summary>NAN-34: one guard on the Allocations page.</summary>
    public class OpsAllocRow
    {
        public int Id { get; set; }
        public string Name { get; set; } = "";
        public int? PropertyId { get; set; }
        public bool OnDuty { get; set; }
        public string? DutyShift { get; set; }
        public string? DutyProperty { get; set; }
        public int? DutyPropertyId { get; set; }
        public string? RosterShift { get; set; }
        public string? RosterProperty { get; set; }
    }

    public class OpsAllocVm
    {
        /// <summary>null = all, "0" = unallocated, otherwise a property id.</summary>
        public string? Filter { get; set; }
        public List<(int Id, string Name, bool Active)> Properties { get; set; } = new();
        public List<OpsAllocRow> Guards { get; set; } = new();
    }

    public class OpsUserRow
    {
        public User User { get; set; } = null!;
        public GuardNextOfKin? NextOfKin { get; set; }
        // Guards
        public Property? Property { get; set; }
        public string? PropertyName { get; set; }
        public string? ZoneName { get; set; }
        public string? RegionName { get; set; }
        public bool OnDuty { get; set; }
        public string? DutyPropertyName { get; set; }
        public DateTime? LastCheckInUtc { get; set; }
        // Supervisors / clients
        public List<string> Regions { get; set; } = new();
        public List<string> Zones { get; set; } = new();
        public List<string> Properties { get; set; } = new();
        public int CoveredPropertyCount { get; set; }
        public List<Property> OwnedProperties { get; set; } = new();
        /// <summary>NAN6b: the client's additional contacts (ClientContacts table).</summary>
        public List<ClientContact> ClientContacts { get; set; } = new();
        public List<Property> AssignedProperties { get; set; } = new();
        public string? PasswordState { get; set; }

        public string DisplayName => !string.IsNullOrWhiteSpace(User.Username) ? User.Username! : (User.Email ?? RefLabels.NoName);
    }
}
