using System.Security.Claims;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Security_firm_project.Data;
using Security_firm_project.Models;
using Security_firm_project.Services;

namespace Security_firm_project.Controllers
{
    public class PropertyGuardRow
    {
        public string Name { get; set; } = "";
        public string? Property { get; set; }
        public bool OnDuty { get; set; }
        public DateTime? CheckedInAt { get; set; }
    }

    public class PropertyPropertyCoverage
    {
        public Property Property { get; set; } = null!;
        public int OnDutyNow { get; set; }
        public int CheckInsToday { get; set; }
        public int OpenIncidents { get; set; }
    }

    public class PropertyPortalDashboardVm
    {
        public Property Property { get; set; } = null!;
        public string PortalRole { get; set; } = PropertyPortal.RoleClient;
        public bool IsAdmin => PortalRole == PropertyPortal.RoleAdmin;
        public string UserName { get; set; } = "";
        public List<PropertyPropertyCoverage> Properties { get; set; } = new();
        public List<PropertyGuardRow> Guards { get; set; } = new();
        public List<Attendance> AttendanceToday { get; set; } = new();
        public List<DigitalOB> OpenIncidents { get; set; } = new();
        public List<DigitalOB> RecentIncidents { get; set; } = new();
        public List<PatrolRound> PatrolRounds { get; set; } = new();
        public List<ClientComplaints> Complaints { get; set; } = new();
        public int OnDutyNow { get; set; }
        public int CheckInsToday { get; set; }
        public int OpenComplaints { get; set; }
    }

    /// <summary>
    /// Per-property portal: /nanosec/{company}/{property} (sign-in), .../dashboard, .../complaints and the admin pages. The old /p/{slug} addresses redirect here.
    /// The property's client owner and linked property admins sign in to the portal (every page limited to this property);
    /// guards allocated to the property and its supervisors also sign in on the property page and land on their normal dashboards. The page is closed (404) unless the property switched it on.
    /// </summary>
    [AllowAnonymous]
    public partial class PropertyPortalController : Controller
    {
        private const string GenericLoginError = "Invalid username or password.";
        private readonly Security_firm_projectContext _db;

        public PropertyPortalController(Security_firm_projectContext db)
        {
            _db = db;
        }

        // ---- helpers -------------------------------------------------------------------

        /// <summary>The {company} part of the address as typed (lower-case). Every property lookup must match it, so a property is never served under another company.</summary>
        private string? RouteCompany => (RouteData.Values["company"] as string)?.Trim().ToLowerInvariant();

        private Task<Property?> FindPropertyAsync(string? slug) => PropertyPortal.FindAsync(_db, RouteCompany, slug);

        private IActionResult NotAvailable()
        {
            Response.StatusCode = StatusCodes.Status404NotFound;
            return View("NotAvailable");
        }

        private static string DisplayName(User u) =>
            !string.IsNullOrEmpty(u.Username) ? u.Username! : (u.Email ?? "User");

        private string ClientIp() =>
            Request.Headers["X-Forwarded-For"].FirstOrDefault()?.Split(',')[0].Trim()
            ?? HttpContext.Connection.RemoteIpAddress?.ToString() ?? "127.0.0.1";

        private async Task AuditAsync(string actor, string action, string detail, string status, int? organizationId = null, int? propertyId = null)
        {
            try
            {
                AuditTrail.Add(_db, AuditTrail.Security, action, actor, detail, status, organizationId, propertyId);
                await _db.SaveChangesAsync();
            }
            catch { /* audit must never block sign-in */ }
        }

        private async Task SignOutHereAsync()
        {
            await HttpContext.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
            // Same reason as AccountController.Login: drop the old principal for the rest of this request
            // so tenant filters and the antiforgery token match the signed-out state.
            HttpContext.User = new ClaimsPrincipal(new ClaimsIdentity());
        }

        private sealed record Session(Property Property, User User, string Role);

        /// <summary>The signed-in portal session for this property, or a redirect/404 when there is none.</summary>
        private async Task<(Session? S, IActionResult? Fail)> SessionAsync(string slug)
        {
            var p = await FindPropertyAsync(slug);

            // NAN-37: an operations admin opens any property of their own company with their normal Ops login (no portal session,
            // no other account). Another company's operations admin never gets in: the property must belong to the org in their
            // sign-in claim AND to the org of their user row, which must still be an enabled OpsAdmin.
            if (p != null && User.Identity?.IsAuthenticated == true && PropertyPortal.PortalSessionSlug(User) == null && OpsAccess.IsOpsAdmin(User))
            {
                if (!p.IsActive || string.IsNullOrEmpty(p.Slug) || OpsAccess.OrgId(User) != p.OrganizationId) return (null, NotAvailable());
                var opsId = PropertyPortal.UserId(User);
                var ops = await _db.Users.IgnoreQueryFilters().AsNoTracking()
                    .FirstOrDefaultAsync(u => u.Id == opsId && u.Role == OpsAccess.OpsAdmin && u.OrganizationId == p.OrganizationId && !u.IsDisabled);
                if (ops == null) return (null, NotAvailable());
                HttpContext.Items[PropertyPortal.OpsViewItem] = true;
                HttpContext.Items[PropertyPortal.OpsPropertiesItem] = await _db.Properties.IgnoreQueryFilters().AsNoTracking()
                    .Where(x => x.OrganizationId == p.OrganizationId && x.IsActive)
                    .OrderBy(x => x.Name).Select(x => new KeyValuePair<int, string>(x.Id, x.Name)).ToListAsync();
                return (new Session(p, ops, PropertyPortal.RoleAdmin), null);
            }

            if (!PropertyPortal.IsOpen(p)) return (null, NotAvailable());

            // NAN-40: a signed-in client owner may open any property they own (same session, no re-login); a property that is not
            // theirs is a 404, never a redirect to somebody else's sign-in.
            var clientSession = User.Identity?.IsAuthenticated == true && PropertyPortal.PortalSessionSlug(User) != null
                && string.Equals(User.FindFirst(PropertyPortal.PortalRoleClaim)?.Value, PropertyPortal.RoleClient, StringComparison.Ordinal);
            if (clientSession)
            {
                if (p!.ClientUserId != PropertyPortal.UserId(User)) return (null, NotAvailable());
            }
            else if (User.Identity?.IsAuthenticated != true || PropertyPortal.SessionPropertyId(User) != p!.Id)
                return (null, Redirect(PropertyPortal.LoginUrl(p!)));

            if (User.HasClaim("MustChangePassword", "true"))
                return (null, Redirect("/Account/ChangePassword"));

            var uid = PropertyPortal.UserId(User);
            var user = await _db.Users.IgnoreQueryFilters().AsNoTracking().FirstOrDefaultAsync(u => u.Id == uid);
            var role = user == null ? null : await PropertyPortal.AccessRoleAsync(_db, p, user);
            if (user == null || role == null)
            {
                await SignOutHereAsync();
                TempData["PropertyLoginError"] = "Your access to this property has ended. Contact the security company.";
                return (null, Redirect(PropertyPortal.LoginUrl(p)));
            }
            return (new Session(p, user, role), null);
        }

        private void Brand(Property p)
        {
            ViewData["PortalProperty"] = p;
            ViewData["Title"] = p.Name;
        }

        // ---- landing + sign-in ---------------------------------------------------------

        /// <summary>The property page IS the sign-in: /nanosec/{company}/{property}. A property under another company (or an unknown one) is a 404.</summary>
        [HttpGet("/nanosec/{company}/{slug}")]
        public async Task<IActionResult> Landing(string slug)
        {
            var p = await FindPropertyAsync(slug);
            if (!PropertyPortal.IsOpen(p)) return NotAvailable();
            if (!string.Equals(slug, p!.Slug, StringComparison.Ordinal) || !string.Equals(RouteCompany, p.Organization?.Slug, StringComparison.Ordinal))
                return Redirect(PropertyPortal.Url(p));
            if (User.Identity?.IsAuthenticated == true && (PropertyPortal.SessionPropertyId(User) == p.Id
                || (PropertyPortal.PortalSessionSlug(User) != null && p.ClientUserId == PropertyPortal.UserId(User)
                    && string.Equals(User.FindFirst(PropertyPortal.PortalRoleClaim)?.Value, PropertyPortal.RoleClient, StringComparison.Ordinal))))
                return Redirect(PropertyPortal.DashboardUrl(p));
            ViewBag.Error = TempData["PropertyLoginError"] as string;
            ViewBag.Notice = TempData["PropertyLoginNotice"] as string;
            LoginRedirect.ApplyTo(this);
            if (ViewBag.Notice == null) ViewBag.Notice = ViewBag.LoginNotice as string;
            Brand(p);
            return View("Login", p);
        }

        /// <summary>Old sign-in address of the property page: moved permanently to the page itself.</summary>
        [HttpGet("/nanosec/{company}/{slug}/login")]
        public async Task<IActionResult> Login(string slug)
        {
            var p = await FindPropertyAsync(slug);
            if (!PropertyPortal.IsOpen(p)) return NotAvailable();
            return RedirectPermanent(PropertyPortal.Url(p!));
        }

        [HttpPost("/nanosec/{company}/{slug}/login")]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Login(string slug, bool rememberMe, [FromServices] IUserAuthService authService, string? username = null, string? password = null)
        {
            var p = await FindPropertyAsync(slug);
            if (!PropertyPortal.IsOpen(p)) return NotAvailable();

            // Any attempt ends an existing session first; a failed attempt leaves nobody signed in.
            if (User.Identity?.IsAuthenticated == true)
                await SignOutHereAsync();

            var cred = username?.Trim() ?? string.Empty;
            // Owner / admin / supervisor: username or email + password. Guard: work ID or username + phone number in the
            // password field (same as the company guard sign-in), looked up in this property's company only.
            // NAN-24: one check with lockout; guards of every company are looked up so a guard on the wrong page is sent to theirs.
            var check = await authService.CheckAnyAsync(cred, password ?? string.Empty);
            await LoginRedirect.AuditLocksAsync(this, _db, check, $"{p!.Name} property sign-in");
            if (check.Outcome != LoginOutcome.Ok)
            {
                await AuditAsync(string.IsNullOrEmpty(cred) ? "Unknown" : cred, "Failed Login Attempt",
                    $"Attempted Credential: '{cred}' | Method: property sign-in | IP: {ClientIp()} | Reason: {(check.Outcome == LoginOutcome.Locked ? "Locked (too many failed attempts)" : "Invalid email or password")}", "Failed", p.OrganizationId, p.Id);
                TempData["PropertyLoginError"] = check.Outcome == LoginOutcome.Locked ? LoginRedirect.LockedMessage : GenericLoginError;
                return Redirect(PropertyPortal.LoginUrl(p));
            }

            User? user = null;
            string? role = null;
            foreach (var candidate in check.Users)
            {
                role = await PropertyPortal.LoginRoleAsync(_db, p, candidate);
                if (role != null) { user = candidate; break; }
            }
            if (user == null || role == null)
            {
                // Verified, but not linked to this property: nobody is signed in; go to their own sign-in page, prefilled.
                return await LoginRedirect.SendAsync(this, _db, check.Users, cred, $"{p.Name} property sign-in ({p.Organization?.Name})");
            }

            // Guards and supervisors get their normal dashboards: the same session the main login creates (so check-in,
            // messages and every role check behave exactly as after a main sign-in), plus a marker so sign-out returns here.
            var mustChange = PasswordPolicy.MustChangeOnSignIn(user.Role, user.MustChangePassword, password);
            if (role is PropertyPortal.RoleGuard or PropertyPortal.RoleSupervisor)
            {
                var normal = await AccountController.BuildUserClaimsAsync(_db, user, mustChange);
                normal.Add(new Claim(PropertyPortal.LoginViaSlugClaim, p!.Slug!));
                if (!normal.Any(c => c.Type == PropertyPortal.CompanySlugClaim))
                    normal.Add(new Claim(PropertyPortal.CompanySlugClaim, p.Organization!.Slug));
                await HttpContext.SignInAsync(CookieAuthenticationDefaults.AuthenticationScheme,
                    new ClaimsPrincipal(new ClaimsIdentity(normal, CookieAuthenticationDefaults.AuthenticationScheme)),
                    new AuthenticationProperties { IsPersistent = rememberMe, ExpiresUtc = DateTimeOffset.UtcNow.AddHours(8) });
                // NAN-26: signing in through a property's own link presets the supervisor's "Viewing" switcher to that property (no picker).
                if (role == PropertyPortal.RoleSupervisor) SupervisorView.Write(Response, p.Id);
                await AuditAsync(user.Username ?? DisplayName(user), role == PropertyPortal.RoleGuard ? "Guard Login" : "User Login",
                    $"Credential: {cred} | Role: {user.Role} | Property sign-in: {p.Name} | IP: {ClientIp()}", "Success", p.OrganizationId, p.Id);
                if (mustChange) return Redirect("/Account/ChangePassword");
                return Redirect(role == PropertyPortal.RoleGuard
                    ? GuardUrls.Dashboard(p.Organization!.Slug, p.Slug)
                    : "/Supervisor/Dashboard");
            }

            var claims = new List<Claim>
            {
                new(ClaimTypes.Name, DisplayName(user)),
                new(ClaimTypes.NameIdentifier, user.Id.ToString()),
                new(ClaimTypes.Role, user.Role),
                new("OrganizationId", p!.OrganizationId.ToString()),
                new(PropertyPortal.PropertyIdClaim, p.Id.ToString()),
                new(PropertyPortal.PropertySlugClaim, p.Slug!),
                new(PropertyPortal.CompanySlugClaim, p.Organization!.Slug),
                new(PropertyPortal.PortalRoleClaim, role)
            };
            if (!string.IsNullOrWhiteSpace(user.Email)) claims.Add(new Claim(ClaimTypes.Email, user.Email));
            if (!string.IsNullOrEmpty(user.Username)) claims.Add(new Claim("Username", user.Username));
            if (!string.IsNullOrEmpty(user.PhoneNumber)) claims.Add(new Claim(ClaimTypes.MobilePhone, user.PhoneNumber));
            if (!string.IsNullOrEmpty(p.Organization?.Name)) claims.Add(new Claim("OrganizationName", p.Organization.Name));
            if (!string.IsNullOrEmpty(p.Organization?.LogoPath)) claims.Add(new Claim("OrganizationLogo", p.Organization.LogoPath));
            if (!string.IsNullOrEmpty(user.AssignedProperty)) claims.Add(new Claim("AssignedProperty", user.AssignedProperty));
            if (!string.IsNullOrEmpty(user.Region)) claims.Add(new Claim("Region", user.Region));
            if (mustChange) claims.Add(new Claim("MustChangePassword", "true"));

            var principal = new ClaimsPrincipal(new ClaimsIdentity(claims, CookieAuthenticationDefaults.AuthenticationScheme));
            await HttpContext.SignInAsync(CookieAuthenticationDefaults.AuthenticationScheme, principal,
                new AuthenticationProperties { IsPersistent = rememberMe, ExpiresUtc = DateTimeOffset.UtcNow.AddHours(8) });

            await AuditAsync(DisplayName(user), "User Login",
                $"Credential: {cred} | Role: {user.Role} | Property portal: {p.Name} as {role} | IP: {ClientIp()}", "Success", p.OrganizationId, p.Id);

            return mustChange ? Redirect("/Account/ChangePassword") : Redirect(PropertyPortal.DashboardUrl(p));
        }

        [HttpPost("/nanosec/{company}/{slug}/logout")]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Logout(string slug)
        {
            if (User.Identity?.IsAuthenticated == true)
            {
                int.TryParse(User.FindFirst("OrganizationId")?.Value, out var oid);
                int.TryParse(User.FindFirst(PropertyPortal.PropertyIdClaim)?.Value, out var pid);
                await AuditAsync(User.Identity?.Name ?? "User", "User Logout", $"Property portal sign-out | IP: {ClientIp()}", "Success", oid, pid);
                await SignOutHereAsync();
            }
            return Redirect(PropertyPortal.LoginUrl(RouteCompany, PropertyPortal.Normalize(slug)));
        }

        // ---- dashboards ----------------------------------------------------------------

        [HttpGet("/nanosec/{company}/{slug}/dashboard")]
        public async Task<IActionResult> Dashboard(string slug, string? view)
        {
            var (s, fail) = await SessionAsync(slug);
            if (s == null) return fail!;
            // NAN-40: the property owner has the simple client dashboard (PropertyPortalController.Client.cs).
            if (s.Role == PropertyPortal.RoleClient) return await ClientDashboardAsync(slug, view);
            // Property admins use the sectioned property admin dashboard (PropertyAdminPortalController).
            if (s.Role == PropertyPortal.RoleAdmin) return Redirect(PropertyPortal.Url(s.Property) + "/overview");
            var vm = await BuildDashboardAsync(s);
            Brand(s.Property);
            ViewData["PortalNav"] = "dashboard";
            return View(vm.IsAdmin ? "AdminDashboard" : "ClientDashboard", vm);
        }

        [HttpGet("/nanosec/{company}/{slug}/complaints")]
        public async Task<IActionResult> Complaints(string slug)
        {
            var (s, fail) = await SessionAsync(slug);
            if (s == null) return fail!;
            // NAN-40: for the owner, complaints live under Digital OB.
            if (s.Role == PropertyPortal.RoleClient) return Redirect(PropertyPortal.Url(s.Property) + "/ob?tab=complaints");
            var vm = await BuildDashboardAsync(s);
            Brand(s.Property);
            ViewData["PortalNav"] = "complaints";
            ViewBag.Success = TempData["PortalSuccess"] as string;
            ViewBag.Error = TempData["PortalError"] as string;
            return View("Complaints", vm);
        }

        // NAN-40: POST /complaints (owner raises a complaint) now lives in PropertyPortalController.Client.cs.

        private async Task<PropertyPortalDashboardVm> BuildDashboardAsync(Session s)
        {
            var p = s.Property;
            var orgId = p.OrganizationId;
            var fromUtc = OpsSupport.TodayUtcStartEat();
            var toUtc = OpsSupport.TodayUtcEndEat();

            var properties = await _db.Properties.AsNoTracking().Include(x => x.Region).Include(x => x.Zone)!.ThenInclude(z => z!.Region)
                .Where(x => x.Id == p.Id && x.OrganizationId == orgId)
                .OrderBy(x => x.Name).ToListAsync();
            var propertyIds = properties.Select(x => x.Id).ToList();


            var attendanceToday = propertyIds.Count == 0 ? new List<Attendance>() : await _db.Attendance.AsNoTracking().Include(a => a.Property)
                .Where(a => a.PropertyId != null && propertyIds.Contains(a.PropertyId.Value) && a.Timestamp >= fromUtc && a.Timestamp < toUtc)
                .OrderByDescending(a => a.Timestamp).ToListAsync();
            // On duty = still checked in (no check-out), even if the shift started before midnight.
            var openAttendance = propertyIds.Count == 0 ? new List<Attendance>() : await _db.Attendance.AsNoTracking()
                .Where(a => a.PropertyId != null && propertyIds.Contains(a.PropertyId.Value) && a.CheckOutTimestamp == null && a.Timestamp >= OnDuty.HardCutUtc() && (a.ExtendedUntilUtc ?? a.PlannedEndUtc ?? a.Timestamp.AddHours(OnDuty.FallbackShiftHours)) >= OnDuty.GraceCutUtc())
                .ToListAsync();

            var incidents = propertyIds.Count == 0 ? new List<DigitalOB>() : await ObPropertyLocation.WithPlace(_db.DigitalOB.AsNoTracking())
                .Where(d => propertyIds.Contains(d.PropertyId) && d.Status != "Resolved")
                .OrderByDescending(d => d.Timestamp).Take(100).ToListAsync();

            var vm = new PropertyPortalDashboardVm
            {
                Property = p,
                PortalRole = s.Role,
                UserName = DisplayName(s.User),
                AttendanceToday = attendanceToday,
                OpenIncidents = incidents,
                OnDutyNow = openAttendance.Count,
                CheckInsToday = attendanceToday.Count
            };

            vm.Properties = properties.Select(x => new PropertyPropertyCoverage
            {
                Property = x,
                OnDutyNow = openAttendance.Count(a => a.PropertyId == x.Id),
                CheckInsToday = attendanceToday.Count(a => a.PropertyId == x.Id),
                OpenIncidents = incidents.Count(d => d.PropertyId == x.Id)
            }).ToList();

            if (propertyIds.Count > 0)
            {
                vm.RecentIncidents = await ObPropertyLocation.WithPlace(_db.DigitalOB.AsNoTracking())
                    .Where(d => propertyIds.Contains(d.PropertyId))
                    .OrderByDescending(d => d.Timestamp).Take(20).ToListAsync();

                var complaints = ObPropertyLocation.WithPlace(_db.ClientComplaints.AsNoTracking())
                    .Where(c => c.PropertyId != null && propertyIds.Contains(c.PropertyId.Value));
                if (!vm.IsAdmin)
                {
                    // The owner sees the complaints they raised (same key the client dashboard uses).
                    var me = User.Identity?.Name ?? vm.UserName;
                    complaints = complaints.Where(c => c.ClientUserId == me);
                }
                vm.Complaints = await complaints.OrderByDescending(c => c.CreatedAt).Take(100).ToListAsync();
                vm.OpenComplaints = vm.Complaints.Count(c => c.Status == "Open");
            }

            if (vm.IsAdmin && propertyIds.Count > 0)
            {
                vm.PatrolRounds = await _db.PatrolRounds.AsNoTracking().Include(r => r.Property)
                    .Where(r => propertyIds.Contains(r.PropertyId) && r.OrganizationId == orgId)
                    .OrderByDescending(r => r.StartedAt ?? r.ScheduledFor ?? r.DueAt)
                    .Take(30).ToListAsync();

                // Guards on these properties: allocated to one (by id), or rostered on one today.
                var guardUsers = await _db.Users.AsNoTracking()
                    .Where(u => u.Role == "Guard" && u.OrganizationId == orgId && u.AssignedPropertyId != null && propertyIds.Contains(u.AssignedPropertyId.Value))
                    .ToListAsync();
                var todayEat = KenyaTime.Today();
                var rostered = await _db.ShiftAssignments.AsNoTracking().Include(a => a.GuardUser).Include(a => a.Property)
                    .Where(a => propertyIds.Contains(a.PropertyId) && a.OrganizationId == orgId && a.Date == todayEat)
                    .ToListAsync();
                var rows = new Dictionary<int, PropertyGuardRow>();
                foreach (var g in guardUsers)
                    rows[g.Id] = new PropertyGuardRow { Name = GuardIdentity.CanonicalId(g), Property = g.AssignedProperty };
                foreach (var a in rostered.Where(a => a.GuardUser != null))
                    if (!rows.ContainsKey(a.GuardUserId))
                        rows[a.GuardUserId] = new PropertyGuardRow { Name = GuardIdentity.CanonicalId(a.GuardUser!), Property = a.Property?.Name };
                foreach (var r in rows.Values)
                {
                    var open = openAttendance.Where(a => string.Equals(a.GuardId, r.Name, StringComparison.OrdinalIgnoreCase))
                        .OrderByDescending(a => a.Timestamp).FirstOrDefault();
                    r.OnDuty = open != null;
                    r.CheckedInAt = open?.Timestamp;
                }
                vm.Guards = rows.Values.OrderByDescending(r => r.OnDuty).ThenBy(r => r.Property).ThenBy(r => r.Name).ToList();
            }
            return vm;
        }
    }
}
