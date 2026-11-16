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
            { "PropertyAdmin", "/Ops/ComingSoon" }
        };

        public static Dictionary<string, (string Password, string Role, string AssignedSite, string Region)> Users = new(System.StringComparer.OrdinalIgnoreCase)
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
            var user = await authService.ValidateAsync(trimmedEmail, password);
            if (user != null)
            {
                await LogSecurityEventAsync(trimmedEmail, "User Login", $"Credential: {trimmedEmail} | Role: {user.Role} | Login Type: Staff Credentials | IP: {GetClientIp()}", "Success");
                return await SignInAndRedirectUser(user, rememberMe, returnUrl);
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
            var user = await authService.ValidateGuardAsync(trimmedUser, trimmedPhone);
            if (user != null)
            {
                await LogSecurityEventAsync(user.Username ?? trimmedUser, "Guard Login", $"Credential: {trimmedUser} | Role: Guard | Phone: {trimmedPhone} | Site: {user.AssignedSite ?? "N/A"} | IP: {GetClientIp()}", "Success");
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
        /// to another portal is NOT signed in; it is told which portal to use.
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
                await HttpContext.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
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
                await LogSecurityEventAsync(cred, "Wrong Portal Login", $"Credential: {cred} | Role: {user.Role} | Tried: {p.Title} | Correct: {right.Title} | IP: {GetClientIp()}", "Failed");
                TempData["RoleLoginError"] = $"This account is not a {p.Short} account. Use the {right.Title} login.";
                TempData["RoleLoginCorrect"] = right.Key;
                return Redirect(PortalUrl(p.Path, safeReturn));
            }

            await LogSecurityEventAsync(user.Username ?? cred, user.Role == "Guard" ? "Guard Login" : "User Login", $"Credential: {cred} | Role: {user.Role} | Login Type: {p.Title} | IP: {GetClientIp()}", "Success");
            return await SignInAndRedirectUser(user, rememberMe, safeReturn);
        }

        private async Task<IActionResult> SignInAndRedirectUser(User user, bool rememberMe, string? returnUrl)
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

            string? orgName = null;
            if (resolvedOrgId > 0)
            {
                var org = await _context.Organizations.FindAsync(resolvedOrgId);
                orgName = org?.Name;
            }
            if (!string.IsNullOrEmpty(orgName))
            {
                claims.Add(new Claim("OrganizationName", orgName));
            }

            if (!string.IsNullOrEmpty(user.AssignedSite))
                claims.Add(new Claim("AssignedSite", user.AssignedSite));
            if (!string.IsNullOrEmpty(user.Region))
                claims.Add(new Claim("Region", user.Region));

            if (user.MustChangePassword)
                claims.Add(new Claim("MustChangePassword", "true"));

            var identity = new ClaimsIdentity(claims, CookieAuthenticationDefaults.AuthenticationScheme);
            var principal = new ClaimsPrincipal(identity);
            var authProps = new AuthenticationProperties
            {
                IsPersistent = rememberMe,
                ExpiresUtc = DateTimeOffset.UtcNow.AddHours(8)
            };

            await HttpContext.SignInAsync(CookieAuthenticationDefaults.AuthenticationScheme, principal, authProps);
            if (user.MustChangePassword)
            {
                return RedirectToAction(nameof(ChangePassword));
            }

            if (!string.IsNullOrEmpty(returnUrl) && Url.IsLocalUrl(returnUrl) && returnUrl != "/" && returnUrl != Url.Content("~/"))
            {
                return Redirect(returnUrl);
            }

            // Guards: first landing after login goes through the dashboard's check-in-first rule (may forward to Check-in).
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
            await LogSecurityEventAsync(userName, "User Logout", $"Credential: {userName} | Role: {userRole} | IP: {GetClientIp()}", "Success");

            await HttpContext.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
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

        private async Task LogSecurityEventAsync(string actor, string action, string detail, string status)
        {
            try
            {
                _context.AuditLogs.Add(new AuditLog
                {
                    Timestamp = DateTime.UtcNow,
                    Actor = actor,
                    Category = "Security",
                    Action = action,
                    Detail = detail,
                    Status = status
                });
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
            if (User.IsInRole("PropertyAdmin")) return "/Ops/ComingSoon";
            return "/";
        }

        // â”€â”€â”€ FORGOT PASSWORD â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€

        /// <summary>
        /// Authenticated users who hit a role gate land here (see Cookie AccessDeniedPath).
        /// Unauthenticated callers are sent to Login instead.
        /// </summary>
        [HttpGet("AccessDenied")]
        public IActionResult AccessDenied()
        {
            if (User?.Identity?.IsAuthenticated != true)
                return Redirect(LoginPortals.ChooserPath);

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

        
        // ---- Forced / voluntary password change (authenticated) ----
        [Authorize]
        [HttpGet("ChangePassword")]
        public IActionResult ChangePassword()
        {
            if (User?.Identity?.IsAuthenticated != true)
                return Redirect(LoginPortals.ChooserPath);
            ViewBag.MustChange = User.HasClaim("MustChangePassword", "true");
            return View();
        }

        [Authorize]
        [HttpPost("ChangePassword")]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> ChangePassword(string currentPassword, string newPassword, string confirmPassword)
        {
            if (User?.Identity?.IsAuthenticated != true)
                return Redirect(LoginPortals.ChooserPath);
            ViewBag.MustChange = User.HasClaim("MustChangePassword", "true");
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

            user.PasswordHash = hasher.HashPassword(user, newPassword);
            user.MustChangePassword = false;
            await _context.SaveChangesAsync();

            await LogSecurityEventAsync(user.Email ?? user.Username ?? user.Id.ToString(), "Password Changed",
                $"{user.Role} changed their password | IP: {GetClientIp()}", "Success");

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
                // Persist role/site metadata only — never mirror the new password into the in-memory map.
                Users[resetToken.Email] = (string.Empty, demoUser.Role, demoUser.AssignedSite, demoUser.Region);
            }

            // Mark the token as used
            resetToken.IsUsed = true;
            await _context.SaveChangesAsync();

            await LogSecurityEventAsync(resetToken.Email, "Password Reset Completed",
                $"Password successfully reset for {resetToken.Email} | IP: {GetClientIp()}", "Success");

            ViewBag.Success = "Your password has been reset successfully. You can now log in with your new password.";
            return View();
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
            await LogSecurityEventAsync(row.Email, "Password Set", $"{user.Role} {row.Email} set their own password via the emailed link | IP: {GetClientIp()}", "Success");
            TempData["SuccessMessage"] = "Your password is set. You can now log in.";
            return RedirectToAction("Login");
        }

        private IActionResult SetPasswordView(string token, string email, string role)
        {
            ViewBag.Token = token;
            ViewBag.InvitedEmail = email;
            ViewBag.SetPasswordOnly = true;
            ViewBag.SetPasswordAction = "/Account/SetPassword";
            ViewBag.AccountKind = role == "Admin" ? "company admin account" : "account";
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
