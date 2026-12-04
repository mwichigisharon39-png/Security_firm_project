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
                return Redirect(await BrandedEntry.DefaultAsync(_context));   // NAN-38: no chooser; the company page

            ViewBag.ReturnUrl = returnUrl;
            ViewBag.ActiveTab = TempData["ActiveTab"] as string ?? "guard";
            // Read TempData error (if any) – it will be cleared after this request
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
            // Legacy combined form: still signs in any role (Sharon: leave as is), now with lockout and disabled accounts.
            var check = await authService.CheckAnyAsync(trimmedEmail, password ?? string.Empty);
            await LoginRedirect.AuditLocksAsync(this, _context, check, "legacy staff form");
            var user = check.Users.FirstOrDefault();
            // NAN-38: a client never signs in on this old form; verified details send them to their branded property page (not signed in).
            if (user != null && string.Equals(user.Role, "Client", StringComparison.OrdinalIgnoreCase))
                return await LoginRedirect.SendAsync(this, _context, check.Users, trimmedEmail, "legacy staff form");
            if (user != null)
            {
                await LogSecurityEventAsync(trimmedEmail, "User Login", $"Credential: {trimmedEmail} | Role: {user.Role} | Login Type: Staff Credentials | IP: {GetClientIp()}", "Success", user.OrganizationId);
                return await SignInAndRedirectUser(user, rememberMe, returnUrl, password);
            }

            await LogSecurityEventAsync(string.IsNullOrEmpty(trimmedEmail) ? "Unknown" : trimmedEmail, "Failed Login Attempt", $"Attempted Credential: '{trimmedEmail}' | Method: Staff Login | IP: {GetClientIp()} | Reason: {FailReason(check)}", "Failed");

            // Store error in TempData and redirect back to GET – prevents error persisting after refresh
            TempData["Error"] = check.Outcome == LoginOutcome.Locked ? LoginRedirect.LockedMessage : "Invalid email or password.";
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
            var check = await authService.CheckGuardAsync(null, trimmedUser, trimmedPhone);
            await LoginRedirect.AuditLocksAsync(this, _context, check, "legacy guard form");
            var user = check.Users.FirstOrDefault();
            if (user != null)
            {
                await LogSecurityEventAsync(user.Username ?? trimmedUser, "Guard Login", $"Credential: {trimmedUser} | Role: Guard | Property: {user.AssignedProperty ?? "N/A"} | IP: {GetClientIp()}", "Success", user.OrganizationId, user.AssignedPropertyId);
                return await SignInAndRedirectUser(user, rememberMe, returnUrl);
            }

            await LogSecurityEventAsync(string.IsNullOrEmpty(trimmedUser) ? "Unknown Guard" : trimmedUser, "Failed Guard Login", $"Attempted Credential: '{trimmedUser}' | Method: Guard Login | IP: {GetClientIp()} | Reason: {FailReason(check)}", "Failed");

            TempData["Error"] = check.Outcome == LoginOutcome.Locked ? LoginRedirect.LockedMessage : "Invalid guard username or phone number.";
            TempData["ActiveTab"] = "guard";
            return RedirectToAction(nameof(Login), new { returnUrl });
        }

        // ---- Role portals: /portal chooser + /guard|supervisor|client|staff|ops/login ----

        private string PortalUrl(string path, string? returnUrl) =>
            !string.IsNullOrEmpty(returnUrl) && Url.IsLocalUrl(returnUrl) && returnUrl != "/" ? path + "?returnUrl=" + Uri.EscapeDataString(returnUrl) : path;

        /// <summary>
        /// NAN-38: the old portal chooser and the old guard / supervisor / client sign-in pages no longer exist. Every old address
        /// redirects: a signed-in client to their branded property page, a signed-in property portal session to its dashboard,
        /// a signed-in staff user to their home, everyone else to the company page (guards: the company guard sign-in).
        /// </summary>
        [HttpGet("/portal")]
        [HttpGet("/{portal:regex(^(guard|supervisor|client)$)}/login")]
        public async Task<IActionResult> LegacyPortalEntry(string? portal = null)
        {
            if (User.Identity?.IsAuthenticated == true)
            {
                var slug = PropertyPortal.PortalSessionSlug(User);
                var company = PropertyPortal.PortalSessionCompany(User);
                if (slug != null && company != null) return Redirect(PropertyPortal.DashboardUrl(company, slug));
                if (User.IsInRole("Client")) return Redirect(await BrandedEntry.ForUserIdAsync(_context, PropertyPortal.UserId(User)));
                return Redirect(GetRoleHome());
            }
            return Redirect(await BrandedEntry.LegacyLoginAsync(_context, portal));
        }

        [HttpGet("/{portal:regex(^(staff|ops)$)}/login")]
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
            LoginRedirect.ApplyTo(this);
            return View(p.Key == "ops" ? "OpsLogin" : "RoleLogin");
        }

        /// <summary>
        /// Role portal sign-in. Uses the same credential check as the staff form (IUserAuthService.ValidateAsync: password
        /// hash, or a guard's username + phone) and the same SignInAndRedirectUser. A valid account whose role belongs
        /// to another portal is NOT signed in; it is told which portal to use. A guard who signs in on the supervisor
        /// page is the exception: they are signed in and sent to the guard workspace.
        /// </summary>
        [HttpPost("/{portal:regex(^(staff|ops)$)}/login")]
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
            var check = await authService.CheckAnyAsync(cred, password ?? string.Empty);
            await LoginRedirect.AuditLocksAsync(this, _context, check, p.Title);
            if (check.Outcome != LoginOutcome.Ok)
            {
                await LogSecurityEventAsync(string.IsNullOrEmpty(cred) ? "Unknown" : cred, "Failed Login Attempt", $"Attempted Credential: '{cred}' | Method: {p.Title} | IP: {GetClientIp()} | Reason: {FailReason(check)}", "Failed");
                TempData["RoleLoginError"] = check.Outcome == LoginOutcome.Locked ? LoginRedirect.LockedMessage
                    : p.Key == "guard" ? "Invalid username, password or phone number." : "Invalid username or password.";
                return Redirect(PortalUrl(p.Path, safeReturn));
            }

            var user = check.Users.FirstOrDefault(u => LoginPortals.ForRole(u.Role).Key == p.Key);
            if (user == null)
            {
                // A guard who types their credentials on the supervisor page is signed in and sent to the guard workspace (existing rule).
                var guardOnSupervisor = string.Equals(p.Key, LoginPortals.Supervisor.Key, StringComparison.OrdinalIgnoreCase) && check.Users.Count == 1
                    ? check.Users.FirstOrDefault(u => string.Equals(u.Role, "Guard", StringComparison.OrdinalIgnoreCase)) : null;
                if (guardOnSupervisor != null)
                {
                    await LogSecurityEventAsync(guardOnSupervisor.Username ?? cred, "Guard Login", $"Credential: {cred} | Entered on supervisor login | Sent to guard workspace | IP: {GetClientIp()}", "Success", guardOnSupervisor.OrganizationId, guardOnSupervisor.AssignedPropertyId);
                    return await SignInAndRedirectUser(guardOnSupervisor, rememberMe, null, password);
                }

                // Valid details, wrong page: nobody is signed in; go to the right page with the identifier filled in.
                return await LoginRedirect.SendAsync(this, _context, check.Users, cred, p.Title);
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
                    .Select(o => new { o.Name, o.LogoPath, o.Slug })
                    .FirstOrDefaultAsync();
                if (!string.IsNullOrEmpty(orgBrand?.Name))
                    claims.Add(new Claim("OrganizationName", orgBrand.Name));
                if (!string.IsNullOrEmpty(orgBrand?.LogoPath))
                    claims.Add(new Claim("OrganizationLogo", orgBrand.LogoPath));
                if (!string.IsNullOrEmpty(orgBrand?.Slug))
                    claims.Add(new Claim(PropertyPortal.CompanySlugClaim, orgBrand.Slug));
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
            // NAN-26: a normal sign-in starts with no "Viewing" choice, so supervisors/clients with several properties get the picker first.
            SupervisorView.Clear(Response);
            ClientView.Clear(Response);
            if (mustChange)
            {
                return RedirectToAction(nameof(ChangePassword));
            }

            if (!string.IsNullOrEmpty(returnUrl) && Url.IsLocalUrl(returnUrl) && returnUrl != "/" && returnUrl != Url.Content("~/"))
            {
                return Redirect(returnUrl);
            }

            // Guards: always land on the dashboard under the company they signed in at
            // (/nanosec/{company}/Guard/Dashboard). Check-in stays under Attendance in the menu.
            if (string.Equals(user.Role, "Guard", StringComparison.OrdinalIgnoreCase))
            {
                var company = claims.FirstOrDefault(c => c.Type == PropertyPortal.CompanySlugClaim)?.Value;
                return Redirect(GuardUrls.Dashboard(company));
            }

            if (RoleRedirects.TryGetValue(user.Role, out var targetRedirect))
            {
                return Redirect(targetRedirect);
            }

            return Redirect(GetRoleHome());
        }

        [HttpGet("Logout")]
        public IActionResult Logout()
        {
            if (User.Identity?.IsAuthenticated != true)
                return Redirect(LoginPortals.ChooserPath);
            return View();
        }

        [HttpPost("Logout")]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> LogoutPost()
        {
            var userName = User.Identity?.Name ?? "User";
            var userRole = User.FindFirst(ClaimTypes.Role)?.Value ?? "User";
            int.TryParse(User.FindFirst("OrganizationId")?.Value, out var logoutOrgId);
            await LogSecurityEventAsync(userName, "User Logout", $"Credential: {userName} | Role: {userRole} | IP: {GetClientIp()}", "Success", logoutOrgId);

            // NAN-38: a client without a portal session (older cookie) signs out to their branded property page.
            var clientBack = string.Equals(userRole, "Client", StringComparison.OrdinalIgnoreCase) && PropertyPortal.PortalSessionSlug(User) == null
                ? await BrandedEntry.ForUserIdAsync(_context, PropertyPortal.UserId(User)) : null;
            var portalSlug = PropertyPortal.PortalSessionSlug(User);
            // Guards and supervisors who signed in on a property page go back to that page when they sign out.
            var signedInViaSlug = User.FindFirst(PropertyPortal.LoginViaSlugClaim)?.Value;
            var portalCompany = User.FindFirst(PropertyPortal.CompanySlugClaim)?.Value;
            string dest;
            // The company slug is stored with the session; a session from before the 3-level addresses has none and
            // gets the old /p/{slug} address, which redirects (301) to the right page.
            if (portalSlug != null)
                dest = PropertyPortal.LoginUrl(portalCompany, portalSlug);
            else if (!string.IsNullOrEmpty(signedInViaSlug))
                dest = PropertyPortal.LoginUrl(portalCompany, signedInViaSlug);
            else if (string.Equals(userRole, "SuperAdmin", StringComparison.OrdinalIgnoreCase))
                dest = CompanyUrls.SuperAdminLogin;
            else if (string.Equals(userRole, "OpsAdmin", StringComparison.OrdinalIgnoreCase) && logoutOrgId > 0
                     && await _context.Organizations.AsNoTracking().Where(o => o.Id == logoutOrgId).Select(o => o.Slug).FirstOrDefaultAsync() is { Length: > 0 } opsSlug)
                dest = CompanyUrls.Login(opsSlug);
            else if (clientBack != null)
                dest = clientBack;
            else if (logoutOrgId > 0
                     && await _context.Organizations.IgnoreQueryFilters().AsNoTracking().Where(o => o.Id == logoutOrgId).Select(o => o.Slug).FirstOrDefaultAsync() is { Length: > 0 } orgSlug)
            {
                // Company address stays after sign-out (guards: the company's guard sign-in, not /nanosec).
                dest = string.Equals(userRole, "Guard", StringComparison.OrdinalIgnoreCase) ? CompanyUrls.GuardLogin(orgSlug) : CompanyUrls.Login(orgSlug);
            }
            else
            {
                var homePortal = LoginPortals.ForRole(userRole);
                dest = homePortal.Key == LoginPortals.Ops.Key ? homePortal.Path : await BrandedEntry.LegacyLoginAsync(_context, homePortal.Key);
            }

            await HttpContext.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
            // When this request was rewritten under /nanosec/{company}, cookie sign-out may already have
            // set Location to that prefix plus /Account/Logout. Always send the caller to the sign-in page above.
            return RedirectAfterSignOut(dest);
        }


        /// <summary>Set the 302 after cookie sign-out, overwriting any Location the cookie handler already wrote.</summary>
        private IActionResult RedirectAfterSignOut(string url)
        {
            Response.Headers.Location = url;
            Response.StatusCode = StatusCodes.Status302Found;
            return new EmptyResult();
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
            if (User.IsInRole("Guard")) return GuardUrls.Dashboard(User);
            if (User.IsInRole("Client")) return "/Client/Dashboard";
            if (User.IsInRole("Office")) return "/Admin/Dashboard";
            if (User.IsInRole("OpsAdmin")) return "/Ops/Home";
            if (User.IsInRole("PropertyAdmin")) return "/Ops/Properties";
            return "/";
        }

        // ─── FORGOT PASSWORD ────────────────────────────────────────────────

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
                // Don't reveal whether an email exists — always show success message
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

        private const string GenericCompanyError = "Invalid email or password.";

        [HttpGet("/nanosec")]
        public IActionResult SuperAdminLogin(string? returnUrl = null)
        {
            if (User.Identity?.IsAuthenticated == true && PropertyPortal.PortalSessionSlug(User) == null && User.IsInRole("SuperAdmin"))
                return Redirect("/SuperAdmin/Index");
            ViewBag.Error = TempData["SuperAdminLoginError"] as string;
            ViewBag.Notice = TempData["SuperAdminLoginNotice"] as string;
            LoginRedirect.ApplyTo(this);
            if (ViewBag.Notice == null) ViewBag.Notice = ViewBag.LoginNotice as string;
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

            var check = await authService.CheckAnyAsync(cred, password ?? string.Empty);
            await LoginRedirect.AuditLocksAsync(this, _context, check, "super admin sign-in");
            if (check.Outcome != LoginOutcome.Ok)
            {
                await LogSecurityEventAsync(string.IsNullOrEmpty(cred) ? "Unknown" : cred, "Failed Login Attempt", $"Attempted Credential: '{cred}' | Method: super admin login /nanosec | IP: {GetClientIp()} | Reason: {FailReason(check)}", "Failed");
                TempData["SuperAdminLoginError"] = check.Outcome == LoginOutcome.Locked ? LoginRedirect.LockedMessage : GenericCompanyError;
                return Redirect(CompanyUrls.SuperAdminLogin);
            }

            var user = check.Users.FirstOrDefault(u => string.Equals(u.Role, "SuperAdmin", StringComparison.OrdinalIgnoreCase));
            if (user == null)
            {
                // Valid account, wrong door: nobody is signed in; send them to their own sign-in page, prefilled.
                return await LoginRedirect.SendAsync(this, _context, check.Users, cred, "super admin sign-in");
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
            LoginRedirect.ApplyTo(this);
            if (ViewBag.Notice == null) ViewBag.Notice = ViewBag.LoginNotice as string;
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

            var check = await authService.CheckAnyAsync(cred, password ?? string.Empty);
            await LoginRedirect.AuditLocksAsync(this, _context, check, $"{org.Name} operations sign-in");

            // Wrong, unknown, disabled details: the same generic message. Locked: the lock message.
            if (check.Outcome != LoginOutcome.Ok)
            {
                await LogSecurityEventAsync(string.IsNullOrEmpty(cred) ? "Unknown" : cred, "Failed Login Attempt",
                    $"Attempted Credential: '{cred}' | Method: company staff login | IP: {GetClientIp()} | Reason: {FailReason(check)}", "Failed", org.Id);
                TempData["CompanyLoginError"] = check.Outcome == LoginOutcome.Locked ? LoginRedirect.LockedMessage : GenericCompanyError;
                return Redirect(CompanyUrls.Login(org.Slug));
            }

            var user = check.Users.FirstOrDefault(u => u.OrganizationId == org.Id && string.Equals(u.Role, "OpsAdmin", StringComparison.OrdinalIgnoreCase));
            if (user == null)
            {
                // Verified, but not this company's Operations Admin (another role, another company, the super admin):
                // nobody is signed in here; they go to their own sign-in page, prefilled. This page shows nothing about them.
                return await LoginRedirect.SendAsync(this, _context, check.Users, cred, $"{org.Name} operations sign-in");
            }

            await LogSecurityEventAsync(user.Username ?? cred, "User Login", $"Credential: {cred} | Role: {user.Role} | Company: {org.CompanyCode} | IP: {GetClientIp()}", "Success", org.Id);
            return await SignInAndRedirectUser(user, rememberMe, null, password);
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
            // Same check (and lockout) as a sign-in. Verified guards go to their own sign-in page, prefilled; several get a list.
            var wid = workId?.Trim() ?? string.Empty;
            var check = await authService.CheckGuardAsync(null, wid, phone ?? string.Empty);
            await LoginRedirect.AuditLocksAsync(this, _context, check, "guard finder");
            if (check.Outcome != LoginOutcome.Ok)
            {
                await LogSecurityEventAsync(wid.Length == 0 ? "Unknown Guard" : wid, "Failed Guard Lookup", $"Work ID lookup at /nanosec/guard | IP: {GetClientIp()} | Reason: {FailReason(check)}", "Failed");
                TempData["GuardFinderError"] = check.Outcome == LoginOutcome.Locked ? LoginRedirect.LockedMessage : "No sign-in was found for that work ID and phone number.";
                return Redirect(CompanyUrls.GuardFinder);
            }
            return await LoginRedirect.SendAsync(this, _context, check.Users, wid, "guard finder", "Guard Lookup", "Success");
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
            LoginRedirect.ApplyTo(this);
            if (ViewBag.GuardNote == null) ViewBag.GuardNote = ViewBag.LoginNotice as string;
            return View("CompanyGuardLogin");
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

            // Guards of every company plus password accounts (an admin who typed email + password here), one check, one lockout.
            var check = await authService.CheckAnyAsync(wid, phone ?? string.Empty);
            await LoginRedirect.AuditLocksAsync(this, _context, check, $"{org.Name} guard sign-in");
            if (check.Outcome != LoginOutcome.Ok)
            {
                await LogSecurityEventAsync(string.IsNullOrEmpty(wid) ? "Unknown Guard" : wid, "Failed Guard Login", $"Work ID: '{wid}' | Method: company guard login | IP: {GetClientIp()} | Reason: {FailReason(check)}", "Failed", org.Id);
                TempData["CompanyLoginError"] = check.Outcome == LoginOutcome.Locked ? LoginRedirect.LockedMessage : "Invalid work ID or phone number.";
                return Redirect(CompanyUrls.GuardLogin(org.Slug));
            }

            var user = check.Users.FirstOrDefault(u => u.OrganizationId == org.Id && string.Equals(u.Role, "Guard", StringComparison.OrdinalIgnoreCase));
            if (user == null)
                return await LoginRedirect.SendAsync(this, _context, check.Users, wid, $"{org.Name} guard sign-in");

            await LogSecurityEventAsync(user.Username ?? wid, "Guard Login", $"Work ID: {wid} | Company: {org.CompanyCode} | IP: {GetClientIp()}", "Success", org.Id, user.AssignedPropertyId);
            return await SignInAndRedirectUser(user, rememberMe, null);
        }

        private static string FailReason(LoginCheck check) =>
            check.Outcome == LoginOutcome.Locked ? "Locked (too many failed attempts)" : "Invalid credentials";

        /// <summary>
        /// NAN-24: verified details matched several accounts. Lists each account's own sign-in page; a link opens it prefilled
        /// (nobody is signed in). The list is only reachable right after a verified attempt; each link expires after 5 minutes.
        /// </summary>
        [HttpGet("/nanosec/choose")]
        public IActionResult LoginChoose(string? t = null)
        {
            if (!string.IsNullOrEmpty(t))
            {
                var d = LoginRedirect.OpenChoice(HttpContext, t);
                if (d == null)
                {
                    return Redirect(LoginPortals.ChooserPath);   // expired or altered: start again
                }
                TempData[LoginRedirect.PrefillKey] = d.Prefill;
                TempData[LoginRedirect.NoticeKey] = d.Notice;
                return Redirect(d.Url);
            }

            var json = TempData[LoginRedirect.ChoicesKey] as string;
            var choices = string.IsNullOrEmpty(json) ? null : System.Text.Json.JsonSerializer.Deserialize<List<LoginRedirect.Choice>>(json);
            if (choices == null || choices.Count == 0) return Redirect(LoginPortals.ChooserPath);
            return View("LoginChoose", choices);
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
