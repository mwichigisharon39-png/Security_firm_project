using System.Security.Claims;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Security_firm_project.Models;
using Security_firm_project.Data;
using Security_firm_project.Services;

namespace Security_firm_project.Controllers
{
    [AllowAnonymous]
    [Route("[controller]")]
    public class AccountController : Controller
    {
        private readonly Security_firm_projectContext _context;
        private readonly IEmailSender _emailSender;
        private readonly ILogger<AccountController> _logger;

        public AccountController(Security_firm_projectContext context, IEmailSender emailSender, ILogger<AccountController> logger)
        {
            _context = context;
            _emailSender = emailSender;
            _logger = logger;
        }

        private static readonly Dictionary<string, string> RoleRedirects = new()
        {
            { "SuperAdmin", "/SuperAdmin/Index" },
            { "Admin", "/Admin/Dashboard" },
            { "Supervisor", "/Supervisor/Dashboard" },
            { "Guard", "/Guard/Dashboard" },
            { "Client", "/Client/Dashboard" },
            { "Office", "/Admin/Dashboard" },
            { "OpsAdmin", "/Ops/Home" },
            { "PropertyAdmin", "/Ops/Properties" }
        };

        public static Dictionary<string, (string Password, string Role, string AssignedProperty, string Region)> Users = new(System.StringComparer.OrdinalIgnoreCase)
        {
            { "admin@security.com", ("Admin@123", "Admin", "", "") },
            { "supervisor@security.com", ("Super@123", "Supervisor", "", "Nairobi North") },
            { "supervisor1@security.com", ("Super@123", "Supervisor", "", "Nairobi South") },
            { "supervisor2@security.com", ("Super@123", "Supervisor", "", "Mombasa") },
            { "supervisor3@security.com", ("Super@123", "Supervisor", "", "Kisumu") },
            { "guard@security.com", ("Guard@123", "Guard", "Nairobi Annex", "") },
            { "guard", ("0712345678", "Guard", "Nairobi Annex", "") },
            { "guard1@security.com", ("Guard@123", "Guard", "Nairobi Annex", "") },
            { "guard1", ("0712345671", "Guard", "Nairobi Annex", "") },
            { "guard2@security.com", ("Guard@123", "Guard", "Nairobi Annex", "") },
            { "guard2", ("0712345672", "Guard", "Nairobi Annex", "") },
            { "guard3@security.com", ("Guard@123", "Guard", "Street Plaza", "") },
            { "guard3", ("0712345673", "Guard", "Street Plaza", "") },
            { "guard4@security.com", ("Guard@123", "Guard", "Street Plaza", "") },
            { "guard4", ("0712345674", "Guard", "Street Plaza", "") },
            { "guard5@security.com", ("Guard@123", "Guard", "Street Plaza", "") },
            { "guard5", ("0712345675", "Guard", "Street Plaza", "") },
            { "guard6@security.com", ("Guard@123", "Guard", "Nairobi Annex", "") },
            { "guard6", ("0712345676", "Guard", "Nairobi Annex", "") },
            { "guard7@security.com", ("Guard@123", "Guard", "Nairobi Annex", "") },
            { "guard7", ("0712345677", "Guard", "Nairobi Annex", "") },
            { "guard8@security.com", ("Guard@123", "Guard", "Street Plaza", "") },
            { "guard8", ("0712345678", "Guard", "Street Plaza", "") },
            { "guard9@security.com", ("Guard@123", "Guard", "Street Plaza", "") },
            { "guard9", ("0712345679", "Guard", "Street Plaza", "") },
            { "client@security.com", ("Client@123", "Client", "Nairobi Annex", "") },
            { "client1@security.com", ("Client@123", "Client", "Street Plaza", "") },
            { "client2@security.com", ("Client@123", "Client", "Nairobi Annex", "") },
            { "client3@security.com", ("Client@123", "Client", "Street Plaza", "") },
            { "client4@security.com", ("Client@123", "Client", "Nairobi Annex", "") },
            { "mwichigish@gmail.com", ("Admin@123", "SuperAdmin", "", "") },
            { "adminisaca@gmail.com", ("Admin@123", "Admin", "", "") },
            { "isacaadmin", ("Admin@123", "Admin", "", "") }
        };

        // Organization mapping per user
        public static readonly Dictionary<string, int> UserOrganizations = new(System.StringComparer.OrdinalIgnoreCase)
        {
            { "admin@security.com", 2 },
            { "supervisor@security.com", 2 },
            { "supervisor1@security.com", 2 },
            { "supervisor2@security.com", 2 },
            { "supervisor3@security.com", 2 },
            { "guard@security.com", 2 },
            { "guard", 2 },
            { "guard1@security.com", 2 },
            { "guard1", 2 },
            { "guard2@security.com", 2 },
            { "guard2", 2 },
            { "guard3@security.com", 2 },
            { "guard3", 2 },
            { "guard4@security.com", 2 },
            { "guard4", 2 },
            { "guard5@security.com", 2 },
            { "guard5", 2 },
            { "guard6@security.com", 2 },
            { "guard6", 2 },
            { "guard7@security.com", 2 },
            { "guard7", 2 },
            { "guard8@security.com", 2 },
            { "guard8", 2 },
            { "guard9@security.com", 2 },
            { "guard9", 2 },
            { "client@security.com", 2 },
            { "client1@security.com", 2 },
            { "client2@security.com", 2 },
            { "client3@security.com", 2 },
            { "client4@security.com", 2 },
            { "mwichigish@gmail.com", 1 },
            { "adminisaca@gmail.com", 1 },
            { "isacaadmin", 1 }
        };

        [HttpGet("Login")]
        public async Task<IActionResult> Login(string? returnUrl = null, bool switchUser = false)
        {
            if (switchUser)
            {
                await HttpContext.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
                // SignOutAsync clears the cookie but leaves HttpContext.User as the old principal
                // for this request. The antiforgery token rendered below would then be bound to that
                // user, and the next (now anonymous) login POST would fail validation with 400.
                // Reset to an anonymous principal so the token matches the signed-out state.
                HttpContext.User = new ClaimsPrincipal(new ClaimsIdentity());
            }
            else if (User.Identity?.IsAuthenticated == true)
            {
                ViewBag.CurrentUserName = User.Identity.Name;
                ViewBag.CurrentUserRole = User.Claims.FirstOrDefault(c => c.Type == ClaimTypes.Role)?.Value;
                ViewBag.CurrentRoleHome = GetRoleHome();
            }

            // Signed-out visitors get the portal chooser (/portal); the old combined form is still shown after a failed
            // POST to /Account/Login or /Account/GuardLogin (TempData error) so those older forms keep working.
            if (User.Identity?.IsAuthenticated != true && TempData.Peek("Error") == null)
                return Redirect(PortalUrl(LoginPortals.ChooserPath, returnUrl));

            ViewBag.ReturnUrl = returnUrl;
            ViewBag.ActiveTab = TempData["ActiveTab"] as string ?? "guard";
            // Read TempData error (if any) â€“ it will be cleared after this request
            ViewBag.Error = TempData["Error"];
            return View();
        }

        [HttpPost("Login")]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Login(string email, string password, bool rememberMe, [FromServices] IUserAuthService authService, string? returnUrl = null)
        {
            var trimmedEmail = email?.Trim() ?? string.Empty;
            // Look the account up as anonymous: a still-signed-in user's OrganizationId would otherwise
            // filter the Users query and hide accounts of other companies. A failed attempt keeps the old cookie.
            if (User.Identity?.IsAuthenticated == true)
                HttpContext.User = new ClaimsPrincipal(new ClaimsIdentity());
            var user = await authService.ValidateAsync(trimmedEmail, password);
            if (user != null)
            {
                await LogSecurityEventAsync(trimmedEmail, "User Login", $"Credential: {trimmedEmail} | Role: {user.Role} | Login Type: Staff Credentials | IP: {GetClientIp()}", "Success", user.OrganizationId);
                return await SignInAndRedirectUser(user, rememberMe, returnUrl, password);
            }

            await LogSecurityEventAsync(string.IsNullOrEmpty(trimmedEmail) ? "Unknown" : trimmedEmail, "Failed Login Attempt", $"Attempted Credential: '{trimmedEmail}' | Method: Staff Login | IP: {GetClientIp()} | Reason: Invalid email or password", "Failed");

            // Store error in TempData and redirect back to GET â€“ prevents error persisting after refresh
            TempData["Error"] = "Invalid email or password.";
            TempData["ActiveTab"] = "staff";
            return RedirectToAction(nameof(Login), new { returnUrl });
        }

        [HttpPost("GuardLogin")]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> GuardLogin(string username, string phoneNumber, bool rememberMe, [FromServices] IUserAuthService authService, string? returnUrl = null)
        {
            var trimmedUser = username?.Trim() ?? string.Empty;
            var trimmedPhone = phoneNumber?.Trim() ?? string.Empty;
            // Look the account up as anonymous: a still-signed-in user's OrganizationId would otherwise
            // filter the Users query and hide accounts of other companies. A failed attempt keeps the old cookie.
            if (User.Identity?.IsAuthenticated == true)
                HttpContext.User = new ClaimsPrincipal(new ClaimsIdentity());
            var user = await authService.ValidateGuardAsync(trimmedUser, trimmedPhone);
            if (user != null)
            {
                await LogSecurityEventAsync(user.Username ?? trimmedUser, "Guard Login", $"Credential: {trimmedUser} | Role: Guard | Property: {user.AssignedProperty ?? "N/A"} | IP: {GetClientIp()}", "Success", user.OrganizationId, user.AssignedPropertyId);
                return await SignInAndRedirectUser(user, rememberMe, returnUrl);
            }

            await LogSecurityEventAsync(string.IsNullOrEmpty(trimmedUser) ? "Unknown Guard" : trimmedUser, "Failed Guard Login", $"Attempted Credential: '{trimmedUser}' | Phone: '{trimmedPhone}' | Method: Guard Login | IP: {GetClientIp()} | Reason: Invalid guard username or phone number", "Failed");

            TempData["Error"] = "Invalid guard username or phone number.";
            TempData["ActiveTab"] = "guard";
            return RedirectToAction(nameof(Login), new { returnUrl });
        }

        // ---- Role portals: /portal chooser + /guard|supervisor|client|staff|ops/login ----

        private string PortalUrl(string path, string? returnUrl) =>
            !string.IsNullOrEmpty(returnUrl) && Url.IsLocalUrl(returnUrl) && returnUrl != "/" ? path + "?returnUrl=" + Uri.EscapeDataString(returnUrl) : path;

        [HttpGet("/portal")]
        public IActionResult Portal(string? returnUrl = null)
        {
            ViewBag.ReturnUrl = !string.IsNullOrEmpty(returnUrl) && Url.IsLocalUrl(returnUrl) && returnUrl != "/" ? returnUrl : null;
            return View("Portal");
        }

        [HttpGet("/{portal:regex(^(guard|supervisor|client|staff|ops)$)}/login")]
        public async Task<IActionResult> RoleLogin(string portal, string? returnUrl = null)
        {
            var p = LoginPortals.ByKey(portal);
            if (p == null) return Redirect(LoginPortals.ChooserPath);
            // Already signed in: own portal -> home; another role's portal -> sign out first so the old
            // session (e.g. an Admin cookie) never carries into the supervisor/client/guard portal.
            if (User.Identity?.IsAuthenticated == true)
            {
                var mine = LoginPortals.ForRole(User.FindFirst(ClaimTypes.Role)?.Value);
                if (mine.Key == p.Key) return Redirect(GetRoleHome());
                await LogSecurityEventAsync(User.Identity?.Name ?? "User", "User Logout", $"Signed out on opening {p.Title} | Was: {mine.Title} | IP: {GetClientIp()}", "Success");
                await HttpContext.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
                HttpContext.User = new ClaimsPrincipal(new ClaimsIdentity()); // antiforgery token must match the signed-out state
                ViewBag.SignedOutNote = $"You were signed out of the {mine.Title}.";
            }
            ViewBag.Portal = p;
            ViewBag.ReturnUrl = !string.IsNullOrEmpty(returnUrl) && Url.IsLocalUrl(returnUrl) ? returnUrl : null;
            ViewBag.Error = TempData["RoleLoginError"] as string;
            ViewBag.CorrectPortal = TempData["RoleLoginCorrect"] as string;
            return View(p.Key == "ops" ? "OpsLogin" : "RoleLogin");
        }

        /// <summary>
        /// Role portal sign-in. Uses the same credential check as the staff form (IUserAuthService.ValidateAsync: password
        /// hash, or a guard's username + phone) and the same SignInAndRedirectUser. A valid account whose role belongs
        /// to another portal is NOT signed in; it is told which portal to use. A guard who signs in on the supervisor
        /// page is the exception: they are signed in and sent to the guard workspace.
        /// </summary>
        [HttpPost("/{portal:regex(^(guard|supervisor|client|staff|ops)$)}/login")]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> RoleLogin(string portal, bool rememberMe, [FromServices] IUserAuthService authService, string? returnUrl = null, string? username = null, string? password = null)
        {
            var p = LoginPortals.ByKey(portal);
            if (p == null) return Redirect(LoginPortals.ChooserPath);
            // Each portal posts its own field names (GuardUsername/GuardPassword, StaffUsername/StaffPassword, ...)
            // so browsers keep separate saved logins per portal; map them back here (plain names still accepted).
            var fieldPrefix = char.ToUpperInvariant(p.Key[0]) + p.Key.Substring(1);
            if (Request.HasFormContentType)
            {
                var fu = Request.Form[fieldPrefix + "Username"].ToString();
                var fp = Request.Form[fieldPrefix + "Password"].ToString();
                if (!string.IsNullOrEmpty(fu)) username = fu;
                if (!string.IsNullOrEmpty(fp)) password = fp;
            }
            // Any sign-in attempt ends an existing session first; a failed or wrong-portal attempt leaves nobody signed in.
            if (User.Identity?.IsAuthenticated == true)
            {
                await HttpContext.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
                // SignOutAsync leaves HttpContext.User as the old principal for this request; drop it so the
                // Users tenant filter does not use the previous session's OrganizationId during the lookup.
                HttpContext.User = new ClaimsPrincipal(new ClaimsIdentity());
            }
            var cred = username?.Trim() ?? string.Empty;
            var safeReturn = !string.IsNullOrEmpty(returnUrl) && Url.IsLocalUrl(returnUrl) ? returnUrl : null;
            var user = await authService.ValidateAsync(cred, password ?? string.Empty);
            if (user == null)
            {
                await LogSecurityEventAsync(string.IsNullOrEmpty(cred) ? "Unknown" : cred, "Failed Login Attempt", $"Attempted Credential: '{cred}' | Method: {p.Title} | IP: {GetClientIp()} | Reason: Invalid credentials", "Failed");
                TempData["RoleLoginError"] = p.Key == "guard" ? "Invalid username, password or phone number." : "Invalid username or password.";
                return Redirect(PortalUrl(p.Path, safeReturn));
            }

            var right = LoginPortals.ForRole(user.Role);
            if (!string.Equals(right.Key, p.Key, StringComparison.Ordinal))
            {
                // A guard who types their credentials on the supervisor page is signed in and sent to the guard workspace.
                if (string.Equals(p.Key, LoginPortals.Supervisor.Key, StringComparison.OrdinalIgnoreCase)
                    && string.Equals(user.Role, "Guard", StringComparison.OrdinalIgnoreCase))
                {
                    await LogSecurityEventAsync(user.Username ?? cred, "Guard Login", $"Credential: {cred} | Entered on supervisor login | Sent to guard workspace | IP: {GetClientIp()}", "Success", user.OrganizationId, user.AssignedPropertyId);
                    return await SignInAndRedirectUser(user, rememberMe, null, password);
                }

                await LogSecurityEventAsync(cred, "Wrong Portal Login", $"Credential: {cred} | Role: {user.Role} | Tried: {p.Title} | Correct portal: {right.Title} | IP: {GetClientIp()}", "Failed", user.OrganizationId);
                TempData["RoleLoginError"] = $"This account is not a {p.Short} account. Use the {right.Title} login.";
                TempData["RoleLoginCorrect"] = right.Key;
                return Redirect(PortalUrl(p.Path, safeReturn));
            }

            await LogSecurityEventAsync(user.Username ?? cred, user.Role == "Guard" ? "Guard Login" : "User Login", $"Credential: {cred} | Role: {user.Role} | Login Type: {p.Title} | IP: {GetClientIp()}", "Success", user.OrganizationId, user.AssignedPropertyId);
            return await SignInAndRedirectUser(user, rememberMe, safeReturn, password);
        }

        /// <summary>
        /// The claims of a normal (main login) session for this user. Shared by the main, role and company logins and by
        /// the guard / supervisor sign-in on a property page (/nanosec/{company}/{property}), so every route signs in with the same session.
        /// </summary>
        internal static async Task<List<Claim>> BuildUserClaimsAsync(Security_firm_projectContext context, User user, bool? sessionMustChange = null)
        {
            // Stable identity: Username (preferred) so email/username/phone login all share one GuardId.
            var displayName = user.Role == "Guard"
                ? GuardIdentity.CanonicalId(user)
                : (!string.IsNullOrEmpty(user.Username) ? user.Username : user.Email ?? "User");
            var claims = new List<Claim>
            {
                new Claim(ClaimTypes.Name, displayName),
                new Claim(ClaimTypes.NameIdentifier, user.Id.ToString()),
                new Claim(ClaimTypes.Role, user.Role)
            };

            // Only real emails become a claim; guards without one get none (no synthetic address).
            if (!string.IsNullOrWhiteSpace(user.Email))
                claims.Add(new Claim(ClaimTypes.Email, user.Email));

            if (!string.IsNullOrEmpty(user.Username))
                claims.Add(new Claim("Username", user.Username));

            if (!string.IsNullOrEmpty(user.PhoneNumber))
                claims.Add(new Claim(ClaimTypes.MobilePhone, user.PhoneNumber));

            // Priority: DB value > in-memory map > role default
            var orgKey = user.Email ?? user.Username ?? "";
            int resolvedOrgId = -1;
            if (user.OrganizationId.HasValue)
                resolvedOrgId = user.OrganizationId.Value;
            else if (UserOrganizations.TryGetValue(orgKey, out var mappedOrg))
                resolvedOrgId = mappedOrg;
            else if (!string.IsNullOrEmpty(user.Email) && UserOrganizations.TryGetValue(user.Email, out mappedOrg))
                resolvedOrgId = mappedOrg;
            else if (!string.IsNullOrEmpty(user.Username) && UserOrganizations.TryGetValue(user.Username, out mappedOrg))
                resolvedOrgId = mappedOrg;
            else if (user.Role == "SuperAdmin" || orgKey.Contains("isaca", StringComparison.OrdinalIgnoreCase))
                resolvedOrgId = 1;
            else if (user.Role == "Admin" && orgKey.Contains("security.com", StringComparison.OrdinalIgnoreCase))
                resolvedOrgId = 2;
            else if (user.Role == "Admin")
                resolvedOrgId = 1; // Default tenant admin to tenant 1 if unspecified
            else
                resolvedOrgId = 2;

            claims.Add(new Claim("OrganizationId", resolvedOrgId.ToString()));

            if (resolvedOrgId > 0)
            {
                var orgBrand = await context.Organizations.AsNoTracking()
                    .Where(o => o.Id == resolvedOrgId)
                    .Select(o => new { o.Name, o.LogoPath })
                    .FirstOrDefaultAsync();
                if (!string.IsNullOrEmpty(orgBrand?.Name))
                    claims.Add(new Claim("OrganizationName", orgBrand.Name));
                if (!string.IsNullOrEmpty(orgBrand?.LogoPath))
                    claims.Add(new Claim("OrganizationLogo", orgBrand.LogoPath));
            }

            if (!string.IsNullOrEmpty(user.AssignedProperty))
                claims.Add(new Claim("AssignedProperty", user.AssignedProperty));
            if (!string.IsNullOrEmpty(user.Region))
                claims.Add(new Claim("Region", user.Region));

            var mustChange = !PasswordPolicy.IsGuardRole(user.Role) && (sessionMustChange ?? user.MustChangePassword);
            if (mustChange)
                claims.Add(new Claim("MustChangePassword", "true"));
            return claims;
        }

        private async Task<IActionResult> SignInAndRedirectUser(User user, bool rememberMe, string? returnUrl, string? passwordUsed = null)
        {
            var mustChange = PasswordPolicy.MustChangeOnSignIn(user.Role, user.MustChangePassword, passwordUsed);
            var claims = await BuildUserClaimsAsync(_context, user, mustChange);

            var identity = new ClaimsIdentity(claims, CookieAuthenticationDefaults.AuthenticationScheme);
            var principal = new ClaimsPrincipal(identity);
            var authProps = new AuthenticationProperties
            {
                IsPersistent = rememberMe,
                ExpiresUtc = DateTimeOffset.UtcNow.AddHours(8)
            };

            await HttpContext.SignInAsync(CookieAuthenticationDefaults.AuthenticationScheme, principal, authProps);
            if (mustChange)
            {
                return RedirectToAction(nameof(ChangePassword));
            }

            if (!string.IsNullOrEmpty(returnUrl) && Url.IsLocalUrl(returnUrl) && returnUrl != "/" && returnUrl != Url.Content("~/"))
            {
                return Redirect(returnUrl);
            }

            // Guards: always land on the dashboard (no check-in-first redirect); Check-in is under Attendance in the menu.
            if (string.Equals(user.Role, "Guard", StringComparison.OrdinalIgnoreCase))
            {
                return Redirect("/Guard/Dashboard");
            }

            if (RoleRedirects.TryGetValue(user.Role, out var targetRedirect))
            {
                return Redirect(targetRedirect);
            }

            return Redirect(GetRoleHome());
        }

        [HttpPost("Logout")]
        [HttpGet("Logout")]
        public async Task<IActionResult> Logout()
        {
            var userName = User.Identity?.Name ?? "User";
            var userRole = User.FindFirst(ClaimTypes.Role)?.Value ?? "User";
            int.TryParse(User.FindFirst("OrganizationId")?.Value, out var logoutOrgId);
            await LogSecurityEventAsync(userName, "User Logout", $"Credential: {userName} | Role: {userRole} | IP: {GetClientIp()}", "Success", logoutOrgId);

            var portalSlug = PropertyPortal.PortalSessionSlug(User);
            // Guards and supervisors who signed in on a property page go back to that page when they sign out.
            var signedInViaSlug = User.FindFirst(PropertyPortal.LoginViaSlugClaim)?.Value;
            var portalCompany = User.FindFirst(PropertyPortal.CompanySlugClaim)?.Value;
            await HttpContext.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
            // The company slug is stored with the session; a session from before the 3-level addresses has none and
            // gets the old /p/{slug} address, which redirects (301) to the right page.
            if (portalSlug != null)
                return Redirect(PropertyPortal.LoginUrl(portalCompany, portalSlug));
            if (!string.IsNullOrEmpty(signedInViaSlug))
                return Redirect(PropertyPortal.LoginUrl(portalCompany, signedInViaSlug));
            // Super admin signs back in at /nanosec; an Operations Admin at their company page.
            if (string.Equals(userRole, "SuperAdmin", StringComparison.OrdinalIgnoreCase))
                return Redirect(CompanyUrls.SuperAdminLogin);
            if (string.Equals(userRole, "OpsAdmin", StringComparison.OrdinalIgnoreCase) && logoutOrgId > 0)
            {
                var opsSlug = await _context.Organizations.AsNoTracking().Where(o => o.Id == logoutOrgId).Select(o => o.Slug).FirstOrDefaultAsync();
                if (!string.IsNullOrEmpty(opsSlug)) return Redirect(CompanyUrls.Login(opsSlug));
            }
            var homePortal = LoginPortals.ForRole(userRole);
            return Redirect(homePortal.Key == LoginPortals.Ops.Key ? homePortal.Path : LoginPortals.ChooserPath);
        }

        private string GetClientIp()
        {
            var forwarded = HttpContext.Request.Headers["X-Forwarded-For"].FirstOrDefault();
            if (!string.IsNullOrEmpty(forwarded))
                return forwarded.Split(',')[0].Trim();
            return HttpContext.Connection.RemoteIpAddress?.ToString() ?? "127.0.0.1";
        }

        private async Task LogSecurityEventAsync(string actor, string action, string detail, string status, int? organizationId = null, int? propertyId = null)
        {
            try
            {
                AuditTrail.Add(_context, AuditTrail.Security, action, actor, detail, status, organizationId, propertyId);
                await _context.SaveChangesAsync();
            }
            catch { }
        }

        private string GetRoleHome()
        {
            if (User.IsInRole("SuperAdmin")) return "/SuperAdmin/Index";
            if (User.IsInRole("Admin")) return "/Admin/Dashboard";
            if (User.IsInRole("Supervisor")) return "/Supervisor/Dashboard";
            if (User.IsInRole("Guard")) return "/Guard/Dashboard";
            if (User.IsInRole("Client")) return "/Client/Dashboard";
            if (User.IsInRole("Office")) return "/Admin/Dashboard";
            if (User.IsInRole("OpsAdmin")) return "/Ops/Home";
            if (User.IsInRole("PropertyAdmin")) return "/Ops/Properties";
            return "/";
        }

        // â”€â”€â”€ FORGOT PASSWORD â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€

        /// <summary>
        /// Authenticated users who hit a role gate land here (see Cookie AccessDeniedPath).
        /// Unauthenticated callers are sent to Login instead.
        /// </summary>
        [HttpGet("AccessDenied")]
        public async Task<IActionResult> AccessDenied()
        {
            if (User?.Identity?.IsAuthenticated != true)
                return Redirect(LoginPortals.ChooserPath);

            int.TryParse(User.FindFirst("OrganizationId")?.Value, out var orgId);
            var where = Request.Query["ReturnUrl"].ToString();
            if (string.IsNullOrWhiteSpace(where)) where = Request.Path.Value ?? "/Account/AccessDenied";
            var role = User.FindFirst(ClaimTypes.Role)?.Value ?? "User";
            await LogSecurityEventAsync(User.Identity?.Name ?? "User", "Access Denied",
                $"Denied {where} | Role: {role} | IP: {GetClientIp()}", "Failed", orgId);

            ViewData["Title"] = "Access Denied";
            ViewBag.HomeUrl = GetHomeUrlForCurrentUser();
            return View();
        }

        private string GetHomeUrlForCurrentUser()
        {
            foreach (var kv in RoleRedirects)
            {
                if (User.IsInRole(kv.Key)) return kv.Value;
            }
            return "/Account/Login";
        }

        /// <summary>Picks the signed-in role's shell (staff, operations, or property portal) for the change-password page.</summary>
        private async Task PrepareChangePasswordChromeAsync()
        {
            ViewBag.MustChange = User.HasClaim("MustChangePassword", "true");
            ViewBag.HomeUrl = GetRoleHome();
            var slug = PropertyPortal.PortalSessionSlug(User);
            var company = PropertyPortal.PortalSessionCompany(User);
            if (!string.IsNullOrEmpty(slug))
            {
                var property = await _context.Properties.IgnoreQueryFilters()
                    .Include(p => p.Organization)
                    .FirstOrDefaultAsync(p => p.Slug == slug && (company == null || p.Organization!.Slug == company));
                if (property != null)
                {
                    ViewData["PortalProperty"] = property;
                    ViewData["PortalNav"] = "";
                    ViewBag.ChangeLayout = "portal";
                    return;
                }
            }
            if (User.IsInRole("OpsAdmin") || User.IsInRole("PropertyAdmin"))
            {
                ViewBag.OpsOrgName = User.FindFirst("OrganizationName")?.Value ?? "Organisation";
                ViewBag.OpsUserName = User.Identity?.Name ?? "User";
                ViewBag.OpsRole = User.IsInRole("OpsAdmin") ? "Operations Admin" : "Property admin";
                ViewBag.OpsNav = "";
                ViewBag.ChangeLayout = "ops";
                return;
            }
            ViewBag.ChangeLayout = "app";
        }

        
        // ---- Forced / voluntary password change (authenticated) ----
        [Authorize]
        [HttpGet("ChangePassword")]
        public async Task<IActionResult> ChangePassword()
        {
            if (User?.Identity?.IsAuthenticated != true)
                return Redirect(LoginPortals.ChooserPath);
            await PrepareChangePasswordChromeAsync();
            return View();
        }

        [Authorize]
        [HttpPost("ChangePassword")]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> ChangePassword(string currentPassword, string newPassword, string confirmPassword)
        {
            if (User?.Identity?.IsAuthenticated != true)
                return Redirect(LoginPortals.ChooserPath);
            await PrepareChangePasswordChromeAsync();
            var idClaim = User.FindFirst(ClaimTypes.NameIdentifier)?.Value;
            if (!int.TryParse(idClaim, out var userId))
            {
                ViewBag.Error = "Your session is invalid. Please sign in again.";
                return View();
            }

            var user = await _context.Users.IgnoreQueryFilters().FirstOrDefaultAsync(u => u.Id == userId);
            if (user == null)
            {
                ViewBag.Error = "Account not found.";
                return View();
            }

            var hasher = new Microsoft.AspNetCore.Identity.PasswordHasher<User>();
            if (string.IsNullOrEmpty(user.PasswordHash) ||
                hasher.VerifyHashedPassword(user, user.PasswordHash, currentPassword ?? "") == Microsoft.AspNetCore.Identity.PasswordVerificationResult.Failed)
            {
                ViewBag.Error = "Current password is incorrect.";
                return View();
            }

            var pwError = PasswordPolicy.Validate(newPassword, confirmPassword, checkConfirm: true);
            if (pwError != null)
            {
                ViewBag.Error = pwError;
                return View();
            }

            if (string.Equals(currentPassword, newPassword, StringComparison.Ordinal))
            {
                ViewBag.Error = "New password must be different from the current password.";
                return View();
            }

            if (!PasswordPolicy.IsGuardRole(user.Role) && PasswordPolicy.IsSharedDefault(newPassword))
            {
                ViewBag.Error = PasswordPolicy.NotTemporaryMessage;
                return View();
            }

            user.PasswordHash = hasher.HashPassword(user, newPassword);
            user.MustChangePassword = false;
            await _context.SaveChangesAsync();

            await LogSecurityEventAsync(user.Email ?? user.Username ?? user.Id.ToString(), "Password Changed",
                $"{user.Role} changed their password | IP: {GetClientIp()}", "Success", user.OrganizationId);

            // Property portal session: keep its portal claims (minus MustChangePassword) and go back to that property.
            var portalSlug = PropertyPortal.PortalSessionSlug(User);
            if (portalSlug != null)
            {
                var keep = User.Claims.Where(c => c.Type != "MustChangePassword").Select(c => new Claim(c.Type, c.Value)).ToList();
                var portalIdentity = new ClaimsIdentity(keep, CookieAuthenticationDefaults.AuthenticationScheme);
                await HttpContext.SignInAsync(CookieAuthenticationDefaults.AuthenticationScheme, new ClaimsPrincipal(portalIdentity),
                    new AuthenticationProperties { IsPersistent = false, ExpiresUtc = DateTimeOffset.UtcNow.AddHours(8) });
                return Redirect(PropertyPortal.DashboardUrl(User.FindFirst(PropertyPortal.CompanySlugClaim)?.Value, portalSlug));
            }

            // Re-sign in without the MustChangePassword claim so the gate lifts immediately.
            return await SignInAndRedirectUser(user, rememberMe: false, returnUrl: null);
        }

        [HttpGet("ForgotPassword")]
        public IActionResult ForgotPassword()
        {
            return View();
        }

        [HttpPost("ForgotPassword")]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> ForgotPassword(string email)
        {
            if (string.IsNullOrWhiteSpace(email))
            {
                ViewBag.Error = "Please enter your email address.";
                return View();
            }

            var emailLower = email.Trim().ToLower();

            // Check if the user exists in the database
            var user = await _context.Users.FirstOrDefaultAsync(u => u.Email != null && u.Email.ToLower() == emailLower);

            // Also check in-memory demo users
            bool userExists = user != null || Users.ContainsKey(emailLower);

            if (!userExists)
            {
                // Don't reveal whether an email exists â€” always show success message
                ViewBag.Success = "If an account with that email exists, a password reset link has been sent. Please check your inbox.";
                return View();
            }

            // Generate token
            var token = Convert.ToBase64String(Guid.NewGuid().ToByteArray())
                              .Replace("+", "-").Replace("/", "_").Replace("=", "");

            var resetToken = new PasswordResetToken
            {
                Token = token,
                Email = emailLower,
                CreatedAt = DateTime.UtcNow,
                ExpiresAt = DateTime.UtcNow.AddHours(1),
                IsUsed = false
            };

            _context.PasswordResetTokens.Add(resetToken);
            await _context.SaveChangesAsync();

            var resetLink = Url.Action("ResetPassword", "Account",
                new { token = token }, Request.Scheme)!;

            // Dev-friendly: always emit the reset URL to app output logs so local testing
            // does not depend on SMTP delivery or the UI fallback.
            _logger.LogInformation("Password reset URL for {Email}: {ResetUrl}", emailLower, resetLink);
            Console.WriteLine($"[ForgotPassword] Reset URL for {emailLower}: {resetLink}");
            // Try to send the email
            if (_emailSender.IsConfigured)
            {
                try
                {
                    var body =
                        "<div style=\"font-family:Arial,Helvetica,sans-serif;max-width:520px;color:#222\">" +
                        "<h2 style=\"margin:0 0 16px\">Password Reset Request</h2>" +
                        "<p>Hello,</p>" +
                        "<p>We received a request to reset your password. Click the button below to set a new password:</p>" +
                        "<p style=\"margin:28px 0\">" +
                        $"<a href=\"{resetLink}\" style=\"background:#0d6efd;color:#ffffff;padding:12px 28px;border-radius:6px;text-decoration:none;display:inline-block\">Reset My Password</a>" +
                        "</p>" +
                        $"<p style=\"color:#666;font-size:13px\">This link expires in <strong>1 hour</strong> and can only be used once.</p>" +
                        "<p style=\"color:#666;font-size:13px\">If you did not request a password reset, you can safely ignore this email.</p>" +
                        "<p style=\"color:#666;font-size:13px\">If the button does not work, copy and paste this link into your browser:<br/>" +
                        $"<a href=\"{resetLink}\">{resetLink}</a></p>" +
                        "</div>";
                    await _emailSender.SendAsync(emailLower, "Password Reset Request - NanoSec", body);
                }
                catch { }
            }

            await LogSecurityEventAsync(emailLower, "Password Reset Requested",
                $"Password reset link generated for {emailLower} | IP: {GetClientIp()}", "Info");

            ViewBag.Success = "If an account with that email exists, a password reset link has been sent. Please check your inbox.";
            ViewBag.ResetLink = !_emailSender.IsConfigured ? resetLink : null;
            return View();
        }

        [HttpGet("ResetPassword")]
        public async Task<IActionResult> ResetPassword(string? token)
        {
            if (string.IsNullOrWhiteSpace(token))
            {
                ViewBag.Error = "Invalid or missing reset token.";
                return View();
            }

            var resetToken = await _context.PasswordResetTokens
                .FirstOrDefaultAsync(t => t.Token == token && !t.IsUsed && t.ExpiresAt > DateTime.UtcNow);

            if (resetToken == null)
            {
                ViewBag.Error = "This password reset link is invalid or has expired.";
                return View();
            }

            ViewBag.Token = token;
            ViewBag.Email = resetToken.Email;
            return View();
        }

        [HttpPost("ResetPassword")]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> ResetPassword(string token, string newPassword, string confirmPassword)
        {
            if (string.IsNullOrWhiteSpace(token))
            {
                ViewBag.Error = "Invalid or missing reset token.";
                return View();
            }

            var pwError = Security_firm_project.Services.PasswordPolicy.Validate(newPassword, confirmPassword, checkConfirm: true);
            if (pwError == null && PasswordPolicy.IsSharedDefault(newPassword))
                pwError = PasswordPolicy.NotTemporaryMessage;
            if (pwError != null)
            {
                ViewBag.Error = pwError;
                ViewBag.Token = token;
                return View();
            }

            var resetToken = await _context.PasswordResetTokens
                .FirstOrDefaultAsync(t => t.Token == token && !t.IsUsed && t.ExpiresAt > DateTime.UtcNow);

            if (resetToken == null)
            {
                ViewBag.Error = "This password reset link is invalid or has expired.";
                return View();
            }

            // Find the user and update their password
            var user = await _context.Users.FirstOrDefaultAsync(u => u.Email != null && u.Email.ToLower() == resetToken.Email.ToLower());

            if (user != null)
            {
                var hasher = new Microsoft.AspNetCore.Identity.PasswordHasher<User>();
                user.PasswordHash = hasher.HashPassword(user, newPassword);
                user.MustChangePassword = false;
                await _context.SaveChangesAsync();
            }

            // Also update in-memory demo credentials if present
            if (Users.TryGetValue(resetToken.Email, out var demoUser))
            {
                // Persist role/property metadata only — never mirror the new password into the in-memory map.
                Users[resetToken.Email] = (string.Empty, demoUser.Role, demoUser.AssignedProperty, demoUser.Region);
            }

            // Mark the token as used
            resetToken.IsUsed = true;
            await _context.SaveChangesAsync();

            await LogSecurityEventAsync(resetToken.Email, "Password Reset Completed",
                $"Password successfully reset for {resetToken.Email} | IP: {GetClientIp()}", "Success");

            ViewBag.Success = "Your password has been reset successfully. You can now log in with your new password.";
            return View();
        }

        // ── 3-level sign-in ──
        //   /nanosec                       super admin only
        //   /nanosec/{company}             that company's Operations Admin only; any other valid account is sent to its own sign-in page
        //   /nanosec/{company}/guard       that company's guards
        //   /nanosec/{company}/{property}  the property sign-in (PropertyPortalController)

        private const string WrongAddressText = "Please sign in here. This is the sign-in page for your account.";
        private const string GenericCompanyError = "Invalid email or password.";

        [HttpGet("/nanosec")]
        public IActionResult SuperAdminLogin(string? returnUrl = null)
        {
            if (User.Identity?.IsAuthenticated == true && PropertyPortal.PortalSessionSlug(User) == null && User.IsInRole("SuperAdmin"))
                return Redirect("/SuperAdmin/Index");
            ViewBag.Error = TempData["SuperAdminLoginError"] as string;
            ViewBag.Notice = TempData["SuperAdminLoginNotice"] as string;
            ViewBag.ReturnUrl = returnUrl;
            return View("SuperAdminLogin");
        }

        [HttpPost("/nanosec")]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> SuperAdminLogin(bool rememberMe, [FromServices] IUserAuthService authService, string? returnUrl = null, string? username = null, string? password = null)
        {
            var cred = username?.Trim() ?? string.Empty;
            if (User.Identity?.IsAuthenticated == true)
            {
                await HttpContext.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
                HttpContext.User = new ClaimsPrincipal(new ClaimsIdentity());
            }

            var user = await authService.ValidatePasswordAsync(cred, password ?? string.Empty);
            if (user == null)
            {
                await LogSecurityEventAsync(string.IsNullOrEmpty(cred) ? "Unknown" : cred, "Failed Login Attempt", $"Attempted Credential: '{cred}' | Method: super admin login /nanosec | IP: {GetClientIp()} | Reason: Invalid credentials", "Failed");
                TempData["SuperAdminLoginError"] = GenericCompanyError;
                return Redirect(CompanyUrls.SuperAdminLogin);
            }

            if (!string.Equals(user.Role, "SuperAdmin", StringComparison.OrdinalIgnoreCase))
            {
                // Valid account, wrong door: nobody is signed in; send them to their own sign-in page.
                await LogSecurityEventAsync(user.Username ?? cred, "Wrong Portal Login", $"Credential: {cred} | Role: {user.Role} | Tried: super admin login | IP: {GetClientIp()}", "Failed", user.OrganizationId);
                return await RedirectToCorrectSignInAsync(user);
            }

            await LogSecurityEventAsync(user.Username ?? cred, "User Login", $"Credential: {cred} | Role: {user.Role} | Login Type: super admin /nanosec | IP: {GetClientIp()}", "Success");
            return await SignInAndRedirectUser(user, rememberMe, returnUrl, password);
        }

        /// <summary>Old company sign-in address: moved permanently to /nanosec/{company}. (/org/{slug}/login also lands here.)</summary>
        [HttpGet("/nanosec/{slug}/login")]
        [HttpGet("/org/{slug}/login")]
        public async Task<IActionResult> CompanyLoginMoved(string slug)
        {
            var org = await FindCompanyBySlugAsync(slug);
            if (org == null) return NotFound();
            return RedirectPermanent(CompanyUrls.Login(org.Slug));
        }

        /// <summary>
        /// The company page is the Operations Admin sign-in. A signed-in user who is not that company's Operations Admin is
        /// sent to their own place (their dashboard) instead of seeing this page.
        /// </summary>
        [HttpGet("/nanosec/{slug}")]
        public async Task<IActionResult> CompanyLogin(string slug)
        {
            var org = await FindCompanyBySlugAsync(slug);
            if (org == null) return NotFound();
            if (!string.Equals(slug, org.Slug, StringComparison.Ordinal))
                return Redirect(CompanyUrls.Login(org.Slug));

            if (User.Identity?.IsAuthenticated == true && PropertyPortal.PortalSessionSlug(User) == null)
            {
                var isOps = User.IsInRole("OpsAdmin");
                var sameCompany = int.TryParse(User.FindFirst("OrganizationId")?.Value, out var oid) && oid == org.Id;
                if (isOps && sameCompany) return Redirect("/Ops/Home");
                if (!isOps) return Redirect(GetRoleHome());
                // An Operations Admin of another company sees the form; signing in again replaces that session.
            }

            ViewBag.Org = org;
            ViewBag.Door = "staff";
            ViewBag.Error = TempData["CompanyLoginError"] as string;
            ViewBag.Success = TempData["SuccessMessage"] as string;
            ViewBag.Notice = TempData["CompanyLoginNotice"] as string;
            return View("CompanyLogin");
        }

        [HttpPost("/nanosec/{slug}")]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> CompanyLogin(string slug, bool rememberMe, [FromServices] IUserAuthService authService, string? username = null, string? password = null)
        {
            var org = await FindCompanyBySlugAsync(slug);
            if (org == null) return NotFound();

            if (!org.CanSignIn)
            {
                var word = org.AccountStatus == OrganizationAccountStatus.Deactivated ? "deactivated" : "suspended";
                var attempt = username?.Trim();
                await LogSecurityEventAsync(string.IsNullOrEmpty(attempt) ? "Unknown" : attempt, "Access Denied",
                    $"Sign-in closed because the company is {word} | IP: {GetClientIp()}", "Failed", org.Id);
                TempData["CompanyLoginError"] = $"{org.Name} is {word}. Sign-in is closed until the platform activates the company.";
                return Redirect(CompanyUrls.Login(org.Slug));
            }

            var cred = username?.Trim() ?? string.Empty;
            if (User.Identity?.IsAuthenticated == true)
            {
                await HttpContext.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
                // SignOutAsync leaves HttpContext.User as the old principal for this request; drop it so the
                // Users tenant filter does not use the previous session's OrganizationId during the lookup.
                HttpContext.User = new ClaimsPrincipal(new ClaimsIdentity());
            }

            var user = await authService.ValidatePasswordAsync(cred, password ?? string.Empty);

            // Unknown credentials, and valid credentials of another company, get the same generic message.
            if (user == null || (user.OrganizationId != org.Id && !string.Equals(user.Role, "SuperAdmin", StringComparison.OrdinalIgnoreCase)))
            {
                await LogSecurityEventAsync(string.IsNullOrEmpty(cred) ? "Unknown" : cred, "Failed Login Attempt",
                    $"Attempted Credential: '{cred}' | Method: company staff login | IP: {GetClientIp()} | Reason: Invalid email or password", "Failed", org.Id);
                TempData["CompanyLoginError"] = GenericCompanyError;
                return Redirect(CompanyUrls.Login(org.Slug));
            }

            if (!string.Equals(user.Role, "OpsAdmin", StringComparison.OrdinalIgnoreCase))
            {
                // Valid account of this company (or the super admin), but not an Operations Admin: nobody is signed in here.
                await LogSecurityEventAsync(user.Username ?? cred, "Wrong Portal Login", $"Credential: {cred} | Role: {user.Role} | Tried: company staff login | IP: {GetClientIp()}", "Failed", org.Id);
                return await RedirectToCorrectSignInAsync(user, org);
            }

            await LogSecurityEventAsync(user.Username ?? cred, "User Login", $"Credential: {cred} | Role: {user.Role} | Company: {org.CompanyCode} | IP: {GetClientIp()}", "Success", org.Id);
            return await SignInAndRedirectUser(user, rememberMe, null, password);
        }

        /// <summary>
        /// Sends a valid account that used the wrong door to its own sign-in page, without signing it in:
        /// SuperAdmin -> /nanosec; Admin/Office -> /staff/login; guard -> its allocated property page, else the company guard page;
        /// supervisor, client, property admin -> their one property page when it is determinable, else their role portal.
        /// </summary>
        private async Task<IActionResult> RedirectToCorrectSignInAsync(User user, Organization? org = null)
        {
            var role = user.Role ?? string.Empty;
            bool Is(string r) => string.Equals(role, r, StringComparison.OrdinalIgnoreCase);

            if (Is("SuperAdmin"))
            {
                TempData["SuperAdminLoginNotice"] = WrongAddressText;
                return Redirect(CompanyUrls.SuperAdminLogin);
            }

            org ??= user.OrganizationId is int oid ? await _context.Organizations.AsNoTracking().FirstOrDefaultAsync(o => o.Id == oid) : null;

            if (Is("OpsAdmin"))   // reached from /nanosec: its own company page
            {
                if (org != null && !string.IsNullOrEmpty(org.Slug))
                {
                    TempData["CompanyLoginNotice"] = WrongAddressText;
                    return Redirect(CompanyUrls.Login(org.Slug));
                }
                TempData["RoleLoginError"] = WrongAddressText;
                return Redirect(LoginPortals.Ops.Path);
            }

            string? propertyUrl = null;
            if (org != null && !string.IsNullOrEmpty(org.Slug) && !Is("Admin") && !Is("Office"))
            {
                var open = _context.Properties.IgnoreQueryFilters()
                    .Where(p => p.OrganizationId == org.Id && p.IsActive && p.IsLoginEnabled && p.Slug != null);
                List<string> slugs;
                if (Is("Guard"))
                    slugs = await open.Where(p => p.Id == user.AssignedPropertyId).Select(p => p.Slug!).Take(2).ToListAsync();
                else if (Is("Supervisor"))
                {
                    // Same cover rules as the property sign-in (ignores tenant filters; nobody is signed in here).
                    slugs = new List<string>();
                    foreach (var p in await open.AsNoTracking().ToListAsync())
                    {
                        if (await SupervisorScope.CoversPropertyAsync(_context, user, p)) slugs.Add(p.Slug!);
                        if (slugs.Count > 1) break;
                    }
                }
                else if (Is("Client"))
                    slugs = await open.Where(p => p.ClientUserId == user.Id).Select(p => p.Slug!).Take(2).ToListAsync();
                else
                    slugs = await open.Where(p => _context.PropertyAdmins.IgnoreQueryFilters().Any(a => a.PropertyId == p.Id && a.UserId == user.Id))
                        .Select(p => p.Slug!).Take(2).ToListAsync();
                if (slugs.Count == 1) propertyUrl = PropertyPortal.Url(org.Slug, slugs[0]);
            }

            if (propertyUrl != null)
            {
                TempData["PropertyLoginNotice"] = WrongAddressText;
                return Redirect(propertyUrl);
            }

            if (Is("Guard") && org != null && !string.IsNullOrEmpty(org.Slug))
            {
                TempData["GuardNote"] = "Guards sign in here with their work ID and phone number.";
                return Redirect(CompanyUrls.GuardLogin(org.Slug));
            }

            var portal = LoginPortals.ForRole(role);
            TempData["RoleLoginError"] = WrongAddressText;
            return Redirect(portal.Path);
        }
        [HttpGet("/nanosec/guard")]
        public IActionResult GuardFinder()
        {
            ViewBag.Error = TempData["GuardFinderError"] as string;
            return View("GuardFinder", Array.Empty<GuardCompanyMatch>());
        }

        [HttpPost("/nanosec/guard")]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> GuardFinder([FromServices] IUserAuthService authService, string? workId = null, string? phone = null)
        {
            var matches = await authService.FindGuardCompaniesAsync(workId ?? string.Empty, phone ?? string.Empty);
            if (matches.Count != 1)
            {
                var reason = matches.Count == 0 ? "No match" : "More than one match; company names withheld";
                await LogSecurityEventAsync(string.IsNullOrWhiteSpace(workId) ? "Unknown Guard" : workId.Trim(), "Failed Guard Lookup", $"Work ID lookup at /nanosec/guard | IP: {GetClientIp()} | Reason: {reason}", "Failed");
                TempData["GuardFinderError"] = "No sign-in was found for that work ID and phone number.";
                return Redirect(CompanyUrls.GuardFinder);
            }

            var company = matches[0];
            TempData["GuardNote"] = $"This is {company.CompanyName}. Sign in with the same work ID and phone.";
            return Redirect(CompanyUrls.GuardLogin(company.Slug));
        }

        [HttpGet("/nanosec/{slug}/guard")]
        public async Task<IActionResult> CompanyGuardLogin(string slug)
        {
            var org = await FindCompanyBySlugAsync(slug);
            if (org == null) return NotFound();
            ViewBag.Org = org;
            ViewBag.Door = "guard";
            ViewBag.Error = TempData["CompanyLoginError"] as string;
            ViewBag.Success = TempData["SuccessMessage"] as string;
            ViewBag.GuardNote = TempData["GuardNote"] as string;
            return View("CompanyLogin");
        }

        [HttpPost("/nanosec/{slug}/guard")]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> CompanyGuardLogin(string slug, bool rememberMe, [FromServices] IUserAuthService authService, string? workId = null, string? phone = null)
        {
            var org = await FindCompanyBySlugAsync(slug);
            if (org == null) return NotFound();

            if (!org.CanSignIn)
            {
                var word = org.AccountStatus == OrganizationAccountStatus.Deactivated ? "deactivated" : "suspended";
                var attempt = workId?.Trim();
                await LogSecurityEventAsync(string.IsNullOrEmpty(attempt) ? "Unknown Guard" : attempt, "Access Denied",
                    $"Guard sign-in closed because the company is {word} | IP: {GetClientIp()}", "Failed", org.Id);
                TempData["CompanyLoginError"] = $"{org.Name} is {word}. Sign-in is closed until the platform activates the company.";
                return Redirect(CompanyUrls.GuardLogin(org.Slug));
            }

            var wid = workId?.Trim() ?? string.Empty;
            if (User.Identity?.IsAuthenticated == true)
            {
                await HttpContext.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
                // SignOutAsync leaves HttpContext.User as the old principal for this request; drop it so the
                // Users tenant filter does not use the previous session's OrganizationId during the lookup.
                HttpContext.User = new ClaimsPrincipal(new ClaimsIdentity());
            }

            var user = await authService.ValidateCompanyGuardAsync(org.Id, wid, phone ?? string.Empty);
            if (user == null)
            {
                await LogSecurityEventAsync(string.IsNullOrEmpty(wid) ? "Unknown Guard" : wid, "Failed Guard Login", $"Work ID: '{wid}' | Method: company guard login | IP: {GetClientIp()} | Reason: Invalid work ID or phone", "Failed", org.Id);
                TempData["CompanyLoginError"] = "Invalid work ID or phone number.";
                return Redirect(CompanyUrls.GuardLogin(org.Slug));
            }

            await LogSecurityEventAsync(user.Username ?? wid, "Guard Login", $"Work ID: {wid} | Company: {org.CompanyCode} | IP: {GetClientIp()}", "Success", org.Id, user.AssignedPropertyId);
            return await SignInAndRedirectUser(user, rememberMe, null);
        }

        private Task<Organization?> FindCompanyBySlugAsync(string? slug)
        {
            var key = (slug ?? string.Empty).Trim().ToLowerInvariant();
            return _context.Organizations.FirstOrDefaultAsync(o => o.Slug == key);
        }

        // ── Generic set-password (any role; e.g. new company admins created by the super admin) ──
        [HttpGet("SetPassword")]
        [AllowAnonymous]
        public async Task<IActionResult> SetPassword(string? token)
        {
            var t = await ValidSetPasswordTokenAsync(token);
            if (t == null) return View("~/Views/Client/InvalidToken.cshtml");
            return SetPasswordView(token!, t.Value.Row.Email, t.Value.User.Role);
        }

        [HttpPost("SetPassword")]
        [AllowAnonymous]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> SetPassword(string token, string password, string confirmPassword)
        {
            var t = await ValidSetPasswordTokenAsync(token);
            if (t == null) return View("~/Views/Client/InvalidToken.cshtml");
            var pwError = PasswordPolicy.Validate(password, confirmPassword, checkConfirm: true);
            if (pwError == null && !PasswordPolicy.IsGuardRole(t.Value.User.Role) && PasswordPolicy.IsSharedDefault(password))
                pwError = PasswordPolicy.NotTemporaryMessage;
            if (pwError != null)
            {
                ModelState.AddModelError("", pwError);
                return SetPasswordView(token, t.Value.Row.Email, t.Value.User.Role);
            }
            var (row, user) = t.Value;
            user.PasswordHash = new Microsoft.AspNetCore.Identity.PasswordHasher<User>().HashPassword(user, password);
            user.MustChangePassword = false;
            row.IsUsed = true;
            await _context.SaveChangesAsync();
            await LogSecurityEventAsync(row.Email, "Password Set", $"{user.Role} {row.Email} set their own password via the emailed link | IP: {GetClientIp()}", "Success", user.OrganizationId);
            TempData["SuccessMessage"] = "Your password is set. You can now log in.";
            if (user.OrganizationId is int orgId)
            {
                var companySlug = await _context.Organizations.Where(o => o.Id == orgId).Select(o => o.Slug).FirstOrDefaultAsync();
                if (!string.IsNullOrEmpty(companySlug) && user.Role == "OpsAdmin")   // the company page is the Operations Admin sign-in
                    return Redirect(CompanyUrls.Login(companySlug));
            }
            return RedirectToAction("Login");
        }

        private IActionResult SetPasswordView(string token, string email, string role)
        {
            ViewBag.Token = token;
            ViewBag.InvitedEmail = email;
            ViewBag.SetPasswordOnly = true;
            ViewBag.SetPasswordAction = "/Account/SetPassword";
            ViewBag.AccountKind = role == "OpsAdmin" ? "operations admin account" : role == "Admin" ? "company admin account" : "account";
            return View("~/Views/Client/Register.cshtml");
        }

        private async Task<(PasswordResetToken Row, User User)?> ValidSetPasswordTokenAsync(string? token)
        {
            if (string.IsNullOrWhiteSpace(token)) return null;
            var row = await _context.PasswordResetTokens.FirstOrDefaultAsync(x => x.Token == token && !x.IsUsed && x.ExpiresAt > DateTime.UtcNow);
            if (row == null) return null;
            var email = row.Email.ToLower();
            var user = await _context.Users.IgnoreQueryFilters().FirstOrDefaultAsync(u => u.Email != null && u.Email.ToLower() == email);
            return user == null ? null : (row, user);
        }
    }
}
