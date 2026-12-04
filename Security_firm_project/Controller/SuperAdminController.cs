using System;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Security_firm_project.Data;
using Security_firm_project.Models;
using Security_firm_project.Services;

namespace Security_firm_project.Controllers
{
    [Authorize(Roles = "SuperAdmin")]
    [Route("[controller]")]
    public class SuperAdminController : Controller
    {
        private readonly Security_firm_projectContext _context;
        private readonly Security_firm_project.Services.ISecretProvider _secretProvider;
        private readonly Security_firm_project.Services.IEmailSender _emailSender;
        private readonly Security_firm_project.Services.IPermissionService _permissions;
        private readonly Security_firm_project.Services.IUploadStorage _uploads;
        
        public SuperAdminController(Security_firm_projectContext context, Security_firm_project.Services.ISecretProvider secretProvider, Security_firm_project.Services.IEmailSender emailSender, Security_firm_project.Services.IPermissionService permissions, Security_firm_project.Services.IUploadStorage uploads)
        {
            _context = context;
            _secretProvider = secretProvider;
            _emailSender = emailSender;
            _permissions = permissions;
            _uploads = uploads;
        }

        public class OrgSummaryViewModel
        {
            public int Id { get; set; }
            public string Name { get; set; } = string.Empty;
            public string Slug { get; set; } = string.Empty;
            public string CompanyCode { get; set; } = string.Empty;
            public string BusinessRegistrationNumber { get; set; } = string.Empty;
            public string ContactEmail { get; set; } = string.Empty;
            public string Phone { get; set; } = string.Empty;
            public string? LogoPath { get; set; }
            public string AccountStatus { get; set; } = OrganizationAccountStatus.Active;
            public string SubscriptionStatus { get; set; } = OrganizationSubscriptionStatus.None;
            public DateTime? SubscriptionRenewsOn { get; set; }
            public int PropertiesCount { get; set; }
            public int UsersCount { get; set; }
            public bool IsActive { get; set; }
            public string TenantUrl => CompanyUrls.Portal(Slug);
            public string LoginUrl => CompanyUrls.Login(Slug);
        }

        public class CompanyForm
        {
            public int Id { get; set; }
            public string Name { get; set; } = string.Empty;
            public string ContactEmail { get; set; } = string.Empty;
            public string Phone { get; set; } = string.Empty;
            public string Address { get; set; } = string.Empty;
            public string? Slug { get; set; }
            public string? BusinessRegistrationNumber { get; set; }
            public string? OpsAdminEmail { get; set; }
            public string? OpsAdminPassword { get; set; }
            public string CompanyCode { get; set; } = string.Empty;
            public string? LogoPath { get; set; }
            public bool RemoveLogo { get; set; }
            public string SubscriptionStatus { get; set; } = OrganizationSubscriptionStatus.None;
            public DateTime? SubscriptionRenewsOn { get; set; }
            public string AccountStatus { get; set; } = OrganizationAccountStatus.Active;
        }

        public class OrganizationDetailsViewModel
        {
            public Organization Organization { get; set; } = default!;
            public List<Property> AssignedProperties { get; set; } = new();
            public List<Property> AvailableProperties { get; set; } = new();
            public List<string> AssignedAdmins { get; set; } = new();
            public List<string> AssignedGuards { get; set; } = new();
            /// <summary>Company admins who have not set a password yet.</summary>
            public List<(int UserId, string Email, string Role, DateTime? LinkExpiresUtc, bool LinkActive)> AwaitingPassword { get; set; } = new();
            public List<string> AssignedOpsAdmins { get; set; } = new();
        }

        [HttpGet("SecurityLog")]
        public async Task<IActionResult> SecurityLog(DateTime? from, DateTime? to, string? q, int page = 1)
        {
            var vm = await AuditTrail.LoadAsync(_context, true, null, null, "Security log", "/SuperAdmin/SecurityLog", from, to, q, page);
            return View("LogList", vm);
        }

        [HttpGet("ActivityLog")]
        public async Task<IActionResult> ActivityLog(DateTime? from, DateTime? to, string? q, int page = 1)
        {
            var vm = await AuditTrail.LoadAsync(_context, false, null, null, "Activity log", "/SuperAdmin/ActivityLog", from, to, q, page);
            return View("LogList", vm);
        }

        // NAN10: "" and "Index" are the organizations dashboard (the SuperAdmin landing page). Commit 23b37ac had inserted
        // SecurityLog/ActivityLog between these attributes and Index(), so /SuperAdmin and /SuperAdmin/Index showed the Security log.
        [HttpGet("")]
        [HttpGet("Index")]
        public async Task<IActionResult> Index()
        {
            var orgs = await _context.Organizations
                .OrderBy(o => o.Id)
                .Select(o => new OrgSummaryViewModel
                {
                    Id = o.Id,
                    Name = o.Name,
                    Slug = o.Slug,
                    CompanyCode = o.CompanyCode,
                    BusinessRegistrationNumber = o.BusinessRegistrationNumber,
                    ContactEmail = o.ContactEmail,
                    Phone = o.Phone,
                    LogoPath = o.LogoPath,
                    AccountStatus = o.AccountStatus,
                    SubscriptionStatus = o.SubscriptionStatus,
                    SubscriptionRenewsOn = o.SubscriptionRenewsOn,
                    PropertiesCount = _context.Properties.Count(s => s.OrganizationId == o.Id),
                    UsersCount = 0,
                    IsActive = o.IsActive
                })
                .ToListAsync();

            // Count users per organization from DB (not static AccountController demo registry)
            foreach (var o in orgs)
            {
                o.UsersCount = await _context.Users.CountAsync(u => u.OrganizationId == o.Id);
            }

            ViewBag.TotalOrganizations = await _context.Organizations.CountAsync();
            ViewBag.TotalUsers = await _context.Users.CountAsync();
            ViewBag.ActiveProperties = await _context.Properties.CountAsync();

            return View(orgs);
        }

        [HttpGet("Organization/{id:int}")]
        public async Task<IActionResult> OrganizationDetails(int id)
        {
            var org = await _context.Organizations
                .Include(o => o.Properties)
                .FirstOrDefaultAsync(o => o.Id == id);

            if (org == null)
            {
                TempData["Error"] = "That organization was not found (it may have been removed).";
                return RedirectToAction(nameof(Index));
            }

            var assignedProperties = await _context.Properties
                .Where(s => s.OrganizationId == org.Id)
                .ToListAsync();

            // Properties always belong to an organisation now, so there is no unassigned pool to pick from.
            var availableProperties = new List<Property>();

            var dbOrgUsers = await _context.Users
                .Where(u => u.OrganizationId == org.Id)
                .ToListAsync();

            var assignedEmails = AccountController.UserOrganizations
                .Where(kvp => kvp.Value == org.Id)
                .Select(kvp => kvp.Key)
                .Union(dbOrgUsers.Where(u => !string.IsNullOrEmpty(u.Email)).Select(u => u.Email!))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();

            var assignedAdmins = assignedEmails
                .Where(e => (AccountController.Users.TryGetValue(e, out var u) && u.Role == "Admin") ||
                            dbOrgUsers.Any(u => string.Equals(u.Email, e, StringComparison.OrdinalIgnoreCase) && u.Role == "Admin"))
                .ToList();

            var assignedOpsAdmins = dbOrgUsers
                .Where(u => u.Role == "OpsAdmin" && !string.IsNullOrEmpty(u.Email))
                .Select(u => u.Email!)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();

            var assignedGuards = assignedEmails
                .Where(e => (AccountController.Users.TryGetValue(e, out var u) && u.Role == "Guard") ||
                            dbOrgUsers.Any(u => string.Equals(u.Email, e, StringComparison.OrdinalIgnoreCase) && u.Role == "Guard"))
                .ToList();

            var awaiting = dbOrgUsers.Where(u => (u.Role == "Admin" || u.Role == "OpsAdmin") && u.PasswordHash == "" && !string.IsNullOrEmpty(u.Email)).ToList();
            var awaitingEmails = awaiting.Select(u => u.Email!.ToLower()).ToList();
            var tokens = await _context.PasswordResetTokens.Where(t => awaitingEmails.Contains(t.Email.ToLower())).ToListAsync();

            var viewModel = new OrganizationDetailsViewModel
            {
                Organization = org,
                AssignedProperties = assignedProperties,
                AvailableProperties = availableProperties,
                AssignedAdmins = assignedAdmins,
                AssignedOpsAdmins = assignedOpsAdmins,
                AssignedGuards = assignedGuards,
                AwaitingPassword = awaiting.Select(u =>
                {
                    var mine = tokens.Where(t => string.Equals(t.Email, u.Email, StringComparison.OrdinalIgnoreCase)).ToList();
                    return (u.Id, u.Email!, u.Role, mine.Count > 0 ? mine.Max(t => t.ExpiresAt) : (DateTime?)null,
                        mine.Any(t => !t.IsUsed && t.ExpiresAt > DateTime.UtcNow));
                }).ToList()
            };

            // NAN-24: account state for the disable / enable / unlock buttons on each listed person (keyed by email).
            ViewBag.UserStates = dbOrgUsers.Where(u => !string.IsNullOrEmpty(u.Email))
                .GroupBy(u => u.Email!.ToLowerInvariant()).ToDictionary(g => g.Key, g => g.First());
            return View("OrganizationDetails", viewModel);
        }

        [HttpGet("Org/{slug}")]
        public async Task<IActionResult> OrganizationDetailsBySlug(string slug)
        {
            var org = await _context.Organizations.FirstOrDefaultAsync(o => o.Slug == slug.Trim().ToLower());
            if (org == null)
                return NotFound();

            return RedirectToAction(nameof(OrganizationDetails), new { id = org.Id });
        }

        [HttpGet("Register")]
        public IActionResult Register()
        {
            return View(new CompanyForm());
        }

        [HttpPost("Register")]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Register(CompanyForm input, IFormFile? logo)
        {
            input ??= new CompanyForm();
            var error = await ValidateCompanyAsync(input, logo, excludeId: null);
            if (error != null)
            {
                ViewBag.Error = error;
                return View(input);
            }

            var slug = await AllocateSlugAsync(input.Slug, input.Name, excludeId: null);
            var code = await NewCompanyCodeAsync();
            var (logoPath, logoError) = await SaveLogoAsync(logo, code);
            if (logoError != null)
            {
                ViewBag.Error = logoError;
                return View(input);
            }

            var org = new Organization
            {
                Name = input.Name.Trim(),
                Slug = slug,
                CompanyCode = code,
                BusinessRegistrationNumber = input.BusinessRegistrationNumber?.Trim() ?? string.Empty,
                ContactEmail = input.ContactEmail.Trim(),
                Phone = input.Phone.Trim(),
                Address = input.Address.Trim(),
                LogoPath = logoPath,
                AccountStatus = OrganizationAccountStatus.Active,
                IsActive = true,
                SubscriptionStatus = OrganizationSubscriptionStatus.None,
                CreatedAt = DateTime.UtcNow
            };

            _context.Organizations.Add(org);
            await _context.SaveChangesAsync();
            await _permissions.EnsureDefaultsAsync(org.Id);
            AddAudit("Company Registered", $"{org.Name} registered as {org.CompanyCode} at {CompanyUrls.Portal(org.Slug)}");
            await _context.SaveChangesAsync();

            if (!string.IsNullOrWhiteSpace(input.OpsAdminEmail))
            {
                var opsError = await CreateOpsAdminCoreAsync(org, input.OpsAdminEmail, input.OpsAdminPassword);
                if (opsError != null)
                    TempData["Error"] = "Company was registered. The operations admin was not created: " + opsError;
            }

            TempData["Success"] = $"{org.Name} is registered. Company ID {org.CompanyCode}. URL {CompanyUrls.Portal(org.Slug)}."
                + (_issuedOpsPw != null ? " Operations admin temporary password (shown once, copy it now): " + _issuedOpsPw : "");
            return RedirectToAction(nameof(OrganizationDetails), new { id = org.Id });
        }

        [HttpGet("Edit/{id:int}")]
        public async Task<IActionResult> Edit(int id)
        {
            var org = await _context.Organizations.FirstOrDefaultAsync(o => o.Id == id);
            if (org == null)
            {
                TempData["Error"] = "That company was not found.";
                return RedirectToAction(nameof(Index));
            }
            return View(ToForm(org));
        }

        [HttpPost("Edit/{id:int}")]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Edit(int id, CompanyForm input, IFormFile? logo)
        {
            var org = await _context.Organizations.FirstOrDefaultAsync(o => o.Id == id);
            if (org == null)
            {
                TempData["Error"] = "That company was not found.";
                return RedirectToAction(nameof(Index));
            }

            input.Id = id;
            input.CompanyCode = org.CompanyCode;
            input.LogoPath = org.LogoPath;
            input.AccountStatus = org.AccountStatus;
            var error = await ValidateCompanyAsync(input, logo, excludeId: id);
            if (error != null)
            {
                ViewBag.Error = error;
                return View(input);
            }

            if (!OrganizationSubscriptionStatus.IsKnown(input.SubscriptionStatus))
            {
                ViewBag.Error = "Choose a subscription status.";
                return View(input);
            }

            org.Name = input.Name.Trim();
            org.ContactEmail = input.ContactEmail.Trim();
            org.Phone = input.Phone.Trim();
            org.Address = input.Address.Trim();
            org.BusinessRegistrationNumber = input.BusinessRegistrationNumber?.Trim() ?? string.Empty;
            org.Slug = await AllocateSlugAsync(input.Slug, input.Name, excludeId: id);
            org.SubscriptionStatus = input.SubscriptionStatus;
            org.SubscriptionRenewsOn = input.SubscriptionRenewsOn;

            if (input.RemoveLogo && !string.IsNullOrEmpty(org.LogoPath))
            {
                DeleteLogoFile(org.LogoPath);
                org.LogoPath = null;
            }

            if (logo != null && logo.Length > 0)
            {
                var (logoPath, logoError) = await SaveLogoAsync(logo, org.CompanyCode);
                if (logoError != null)
                {
                    ViewBag.Error = logoError;
                    input.LogoPath = org.LogoPath;
                    return View(input);
                }
                if (!string.IsNullOrEmpty(org.LogoPath) && !string.Equals(org.LogoPath, logoPath, StringComparison.OrdinalIgnoreCase))
                    DeleteLogoFile(org.LogoPath);
                org.LogoPath = logoPath;
            }

            AddAudit("Company Updated", $"{org.CompanyCode} {org.Name} details updated. URL {CompanyUrls.Portal(org.Slug)}");
            await _context.SaveChangesAsync();
            TempData["Success"] = "Company details saved.";
            return RedirectToAction(nameof(OrganizationDetails), new { id = org.Id });
        }

        [HttpPost("SetAccountStatus")]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> SetAccountStatus(int organizationId, string status)
        {
            if (!OrganizationAccountStatus.IsKnown(status))
            {
                TempData["Error"] = "Unknown account status.";
                return RedirectToAction(nameof(OrganizationDetails), new { id = organizationId });
            }

            var org = await _context.Organizations.FindAsync(organizationId);
            if (org == null)
            {
                TempData["Error"] = "Company was not found.";
                return RedirectToAction(nameof(Index));
            }

            org.ApplyAccountStatus(status);
            AddAudit("Company Status", $"{org.CompanyCode} {org.Name} set to {status}", "Success", AuditTrail.Security, org.Id);
            await _context.SaveChangesAsync();
            TempData["Success"] = status switch
            {
                OrganizationAccountStatus.Active => $"{org.Name} is active. Staff can sign in at {CompanyUrls.Login(org.Slug)}.",
                OrganizationAccountStatus.Suspended => $"{org.Name} is suspended. Sign-in is blocked until you activate it.",
                _ => $"{org.Name} is deactivated. Sign-in is blocked until you activate it."
            };
            return RedirectToAction(nameof(OrganizationDetails), new { id = organizationId });
        }

        [HttpPost("AssignPropertyToOrganization")]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> AssignPropertyToOrganization(int organizationId, int propertyId)
        {
            // A property now belongs to exactly one organisation from the day it is created (it is also the site, with its
            // own guards, rosters and patrol data), so it can no longer be moved between organisations.
            TempData["Error"] = "A property belongs to the organisation it was created in and cannot be moved.";
            return RedirectToAction(nameof(OrganizationDetails), new { id = organizationId });
        }

        [HttpPost("RemovePropertyFromOrganization")]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> RemovePropertyFromOrganization(int organizationId, int propertyId)
        {
            TempData["Error"] = "A property belongs to the organisation it was created in and cannot be removed from it.";
            return RedirectToAction(nameof(OrganizationDetails), new { id = organizationId });
        }

        // ---- NAN-24: disable / enable any account, clear a sign-in lock -----------------------------------------

        [HttpPost("SetUserDisabled")]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> SetUserDisabled(int organizationId, int userId, bool disable)
        {
            var me = int.TryParse(User.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)?.Value, out var mine) ? mine : 0;
            var user = await _context.Users.IgnoreQueryFilters().FirstOrDefaultAsync(u => u.Id == userId && u.Id != me);
            if (user == null || string.Equals(user.Role, "SuperAdmin", StringComparison.OrdinalIgnoreCase))
            {
                TempData["Error"] = "That account cannot be changed here.";
                return RedirectToAction(nameof(OrganizationDetails), new { id = organizationId });
            }
            var who = user.Username ?? user.Email ?? RefLabels.NoName;
            if (user.IsDisabled != disable)
            {
                user.IsDisabled = disable;
                AddAudit(disable ? "User Disabled" : "User Enabled",
                    $"{user.Role} {who} {(disable ? "disabled: cannot sign in" : "enabled: can sign in again")} | By: super admin",
                    "Success", AuditTrail.Security, user.OrganizationId);
                await _context.SaveChangesAsync();
            }
            TempData["Success"] = disable ? $"{who} is disabled and can no longer sign in." : $"{who} is enabled and can sign in again.";
            return RedirectToAction(nameof(OrganizationDetails), new { id = user.OrganizationId ?? organizationId });
        }

        [HttpPost("UnlockUser")]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> UnlockUser(int organizationId, int userId)
        {
            var user = await _context.Users.IgnoreQueryFilters().FirstOrDefaultAsync(u => u.Id == userId);
            if (user == null) return RedirectToAction(nameof(OrganizationDetails), new { id = organizationId });
            var who = user.Username ?? user.Email ?? RefLabels.NoName;
            user.LockoutEndUtc = null;
            user.FailedLoginCount = 0;
            AddAudit("Account Unlocked", $"{user.Role} {who} sign-in lock cleared | By: super admin", "Success", AuditTrail.Security, user.OrganizationId);
            await _context.SaveChangesAsync();
            TempData["Success"] = $"{who} is unlocked and can try to sign in again.";
            return RedirectToAction(nameof(OrganizationDetails), new { id = user.OrganizationId ?? organizationId });
        }

        [HttpPost("ToggleStatus")]
        [ValidateAntiForgeryToken]
        public Task<IActionResult> ToggleStatus(int organizationId)
        {
            return SetAccountStatus(organizationId, OrganizationAccountStatus.Suspended);
        }

        [HttpPost("CreateOpsAdmin")]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> CreateOpsAdmin(int organizationId, string adminEmail, string? temporaryPassword = null)
        {
            var org = await _context.Organizations.FirstOrDefaultAsync(o => o.Id == organizationId);
            if (org == null)
            {
                TempData["Error"] = "Company was not found.";
                return RedirectToAction(nameof(Index));
            }

            var error = await CreateOpsAdminCoreAsync(org, adminEmail, temporaryPassword);
            if (error != null)
                TempData["Error"] = error;
            else if (_issuedOpsPw != null)
                TempData["Success"] = "Operations admin created. They must change the temporary password on first login." + PasswordPolicy.ShownOnce(_issuedOpsPw);
            return RedirectToAction(nameof(OrganizationDetails), new { id = organizationId });
        }

        [HttpPost("AssignTenantAdmin")]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> AssignTenantAdmin(int organizationId, string adminEmail, string? temporaryPassword = null, string? returnUrl = null)
        {
            if (string.IsNullOrWhiteSpace(adminEmail))
                return RedirectToAction(nameof(Index));

            var email = adminEmail.Trim().ToLower();
            var dbUser = await _context.Users.IgnoreQueryFilters().FirstOrDefaultAsync(u => u.Email != null && u.Email.ToLower() == email);
            var memoryRole = AccountController.Users.TryGetValue(email, out var existingMem) ? existingMem.Role : null;
            var currentRole = dbUser?.Role ?? memoryRole;
            if (!string.IsNullOrEmpty(currentRole) && !string.Equals(currentRole, "Admin", StringComparison.OrdinalIgnoreCase))
            {
                TempData["Error"] = "Cannot assign '" + email + "' as a tenant admin because that email already belongs to a " + currentRole + " account. Choose a different email. Existing roles, including SuperAdmin, are not converted.";
                if (!string.IsNullOrEmpty(returnUrl) && Url.IsLocalUrl(returnUrl))
                    return Redirect(returnUrl);
                return RedirectToAction(nameof(OrganizationDetails), new { id = organizationId });
            }

            if (AccountController.Users.ContainsKey(email))
            {
                var existing = AccountController.Users[email];
                AccountController.Users[email] = (existing.Password, "Admin", existing.AssignedProperty, existing.Region);
            }
            // New emails are NOT added to the in-memory demo store; they live in the DB only.

            // Persist in-memory map
            AccountController.UserOrganizations[email] = organizationId;

            var isNew = dbUser == null;
            string? shownPw = null;
            if (dbUser != null)
            {
                // Existing Admin: organisation updated, password and role untouched.
                dbUser.OrganizationId = organizationId;
                dbUser.Role = "Admin";
            }
            else
            {
                var (issued, mustChange, pwErr) = PasswordPolicy.ResolveIssuedPassword(temporaryPassword, mustChangeIfCustom: true);
                if (pwErr != null)
                {
                    TempData["Error"] = pwErr;
                    if (!string.IsNullOrEmpty(returnUrl) && Url.IsLocalUrl(returnUrl))
                        return Redirect(returnUrl);
                    return RedirectToAction(nameof(OrganizationDetails), new { id = organizationId });
                }
                if (PasswordPolicy.WantsGenerated(temporaryPassword)) shownPw = issued;
                var hasher = new Microsoft.AspNetCore.Identity.PasswordHasher<User>();
                dbUser = new User
                {
                    Email = email,
                    Role = "Admin",
                    OrganizationId = organizationId,
                    PasswordHash = hasher.HashPassword(null!, issued),
                    MustChangePassword = mustChange
                };
                _context.Users.Add(dbUser);
            }
            await _context.SaveChangesAsync();
            if (shownPw != null)
                TempData["Success"] = $"{email} is now an Admin of this company. They must change the temporary password on first login." + PasswordPolicy.ShownOnce(shownPw);
            AddAudit("Role Changed", $"{email} set to Admin" + (isNew ? " (new account, temporary password assigned; must change on first login)" : " (existing account)"), "Success", AuditTrail.Security, organizationId);
            if (!isNew)
                await _context.SaveChangesAsync();

            if (!string.IsNullOrEmpty(returnUrl) && Url.IsLocalUrl(returnUrl))
                return Redirect(returnUrl);

            return RedirectToAction(nameof(OrganizationDetails), new { id = organizationId });
        }

        [HttpPost("ResendAdminSetPassword")]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> ResendAdminSetPassword(int organizationId, int userId)
        {
            var user = await _context.Users.FirstOrDefaultAsync(u => u.Id == userId && u.OrganizationId == organizationId && (u.Role == "Admin" || u.Role == "OpsAdmin") && u.PasswordHash == "" && u.Email != null);
            if (user == null)
            {
                TempData["Error"] = "Admin not found, or they have already set a password.";
                return RedirectToAction(nameof(OrganizationDetails), new { id = organizationId });
            }
            await SendAdminSetPasswordAsync(user.Email!, organizationId, "Set-Password Link Resent");
            return RedirectToAction(nameof(OrganizationDetails), new { id = organizationId });
        }

        /// <summary>Issues a new 72h single-use link (old ones invalidated), emails it, and shows it to the super admin only if it could not be emailed.</summary>
        private async Task SendAdminSetPasswordAsync(string email, int organizationId, string auditAction)
        {
            var tok = await Security_firm_project.Services.ClientOnboarding.IssueSetPasswordTokenAsync(_context, email);
            var link = Url.Action("SetPassword", "Account", new { token = tok.Token }, Request.Scheme)!;
            var org = await _context.Organizations.Where(o => o.Id == organizationId).Select(o => new { o.Name, o.Slug }).FirstOrDefaultAsync();
            var orgName = org?.Name ?? "your company";
            var signIn = string.IsNullOrEmpty(org?.Slug) ? link : $"{Request.Scheme}://{Request.Host}{CompanyUrls.Login(org.Slug)}";
            var html = Security_firm_project.Services.ClientOnboarding.BuildEmail(
                "Set your nanosec password",
                $"You have been made an administrator of {orgName} on nanosec. Click the button below to set your own password, then sign in at {signIn}.",
                "Set your password", link, tok.ExpiresAt);
            bool emailed = false; string? error = null;
            if (_emailSender.IsConfigured)
            {
                try { await _emailSender.SendAsync(email, "Set your nanosec password", html); emailed = true; }
                catch (Exception ex) { error = ex.Message; }
            }
            TempData["AdminInviteEmail"] = email;
            TempData["AdminInviteEmailed"] = emailed;
            TempData["AdminInviteLink"] = emailed ? null : link;
            TempData["AdminInviteError"] = error;
            AddAudit(emailed ? auditAction + " Emailed" : auditAction + " Generated",
                $"Set-password link for admin {email} {(emailed ? "emailed" : "shown to super admin (email not sent)")}{(error is null ? "" : ": " + error)}; previous links invalidated",
                error is null ? "Success" : "Warning");
            await _context.SaveChangesAsync();
        }

        private void AddAudit(string action, string detail, string status = "Success", string category = "Administration", int? organizationId = null) =>
            AuditTrail.Add(_context, category, action, User.Identity?.Name ?? "superadmin", detail, status, organizationId);

        private static readonly HashSet<string> ReservedSlugs = new(StringComparer.OrdinalIgnoreCase)
        {
            "login", "admin", "ops", "api", "www", "app", "static", "uploads", "account",
            "superadmin", "portal", "guard", "supervisor", "client", "staff", "org", "choose"
        };

        private static CompanyForm ToForm(Organization org) => new()
        {
            Id = org.Id,
            Name = org.Name,
            ContactEmail = org.ContactEmail,
            Phone = org.Phone,
            Address = org.Address,
            Slug = org.Slug,
            BusinessRegistrationNumber = org.BusinessRegistrationNumber,
            CompanyCode = org.CompanyCode,
            LogoPath = org.LogoPath,
            SubscriptionStatus = string.IsNullOrEmpty(org.SubscriptionStatus) ? OrganizationSubscriptionStatus.None : org.SubscriptionStatus,
            SubscriptionRenewsOn = org.SubscriptionRenewsOn,
            AccountStatus = string.IsNullOrEmpty(org.AccountStatus) ? OrganizationAccountStatus.Active : org.AccountStatus
        };

        private async Task<string?> ValidateCompanyAsync(CompanyForm input, IFormFile? logo, int? excludeId)
        {
            if (string.IsNullOrWhiteSpace(input.Name)) return "Enter the company name.";
            if (input.Name.Trim().Length > 160) return "Company name must be 160 characters or fewer.";
            if (string.IsNullOrWhiteSpace(input.ContactEmail) || !new EmailAddressAttribute().IsValid(input.ContactEmail.Trim()))
                return "Enter a valid company email.";
            if (string.IsNullOrWhiteSpace(input.Phone)) return "Enter the phone number.";
            if (input.Phone.Trim().Length > 40) return "Phone number must be 40 characters or fewer.";
            if (string.IsNullOrWhiteSpace(input.Address)) return "Enter the company address.";
            if (input.Address.Trim().Length > 300) return "Address must be 300 characters or fewer.";
            if (!string.IsNullOrWhiteSpace(input.Slug))
            {
                var slug = NormalizeSlug(input.Slug);
                if (slug.Length < 2) return "The company URL needs at least 2 letters or numbers.";
                if (ReservedSlugs.Contains(slug)) return "That URL is reserved. Choose another.";
                if (await _context.Organizations.AnyAsync(o => o.Slug == slug && o.Id != excludeId))
                    return "That company URL is already used. Choose another.";
            }
            if (!string.IsNullOrWhiteSpace(input.OpsAdminEmail) && !new EmailAddressAttribute().IsValid(input.OpsAdminEmail.Trim()))
                return "Enter a valid operations admin email, or leave it blank.";
            if (logo != null && logo.Length > 0)
                return LogoError(logo);
            return null;
        }

        private async Task<string> AllocateSlugAsync(string? requested, string name, int? excludeId)
        {
            var slug = NormalizeSlug(string.IsNullOrWhiteSpace(requested) ? name : requested!);
            if (slug.Length < 2 || ReservedSlugs.Contains(slug))
                slug = "firm-" + Guid.NewGuid().ToString("N")[..6];
            var baseSlug = slug;
            var n = 1;
            while (await _context.Organizations.AnyAsync(o => o.Slug == slug && o.Id != excludeId))
                slug = baseSlug + "-" + n++;
            return slug;
        }

        private static string NormalizeSlug(string value)
        {
            var slug = Regex.Replace(value.Trim().ToLowerInvariant(), @"[^a-z0-9]+", "-").Trim('-');
            return slug.Length > 60 ? slug[..60].Trim('-') : slug;
        }

        private async Task<string> NewCompanyCodeAsync()
        {
            const string alphabet = "ABCDEFGHJKLMNPQRSTUVWXYZ23456789";
            for (var attempt = 0; attempt < 8; attempt++)
            {
                var chars = new char[6];
                for (var i = 0; i < chars.Length; i++)
                    chars[i] = alphabet[Random.Shared.Next(alphabet.Length)];
                var code = "SC-" + new string(chars);
                if (!await _context.Organizations.AnyAsync(o => o.CompanyCode == code))
                    return code;
            }
            return "SC-" + Guid.NewGuid().ToString("N")[..8].ToUpperInvariant();
        }

        private static string? LogoError(IFormFile file)
        {
            if (file.Length > 2 * 1024 * 1024) return "Logo must be 2 MB or smaller.";
            var ext = Path.GetExtension(file.FileName).ToLowerInvariant();
            if (ext is not (".png" or ".jpg" or ".jpeg" or ".webp" or ".gif"))
                return "Logo must be a PNG, JPG, WEBP, or GIF image.";
            return null;
        }

        private async Task<(string? Path, string? Error)> SaveLogoAsync(IFormFile? file, string companyCode)
        {
            if (file == null || file.Length == 0) return (null, null);
            var error = LogoError(file);
            if (error != null) return (null, error);
            var ext = Path.GetExtension(file.FileName).ToLowerInvariant();
            if (ext == ".jpeg") ext = ".jpg";
            var safeCode = Regex.Replace(companyCode.ToLowerInvariant(), @"[^a-z0-9]+", "");
            var dir = _uploads.GetSubdirectory("company-logos");
            foreach (var old in Directory.EnumerateFiles(dir, safeCode + ".*"))
            {
                try { System.IO.File.Delete(old); } catch { /* a replaced logo can be removed on the next save */ }
            }
            var full = System.IO.Path.Combine(dir, safeCode + ext);
            await using var stream = System.IO.File.Create(full);
            await file.CopyToAsync(stream);
            return ("/uploads/company-logos/" + safeCode + ext, null);
        }

        private void DeleteLogoFile(string? webPath)
        {
            if (string.IsNullOrWhiteSpace(webPath) || !_uploads.Exists(webPath)) return;
            var relative = webPath.Trim().Replace('\\', '/');
            const string prefix = "/uploads/";
            if (!relative.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) return;
            var full = System.IO.Path.Combine(_uploads.UploadsRoot, relative[prefix.Length..].Replace('/', System.IO.Path.DirectorySeparatorChar));
            try { if (System.IO.File.Exists(full)) System.IO.File.Delete(full); } catch { /* leave the file if it is locked */ }
        }

        /// <returns>An error message, or null when the operations admin was created and the set-password link was issued.</returns>
        /// <summary>NAN-42: set by CreateOpsAdminCoreAsync when the system issued the temporary password; the caller shows it once.</summary>
        private string? _issuedOpsPw;

        private async Task<string?> CreateOpsAdminCoreAsync(Organization org, string? adminEmail, string? temporaryPassword = null)
        {
            if (string.IsNullOrWhiteSpace(adminEmail))
                return "Enter the operations admin email.";
            var email = adminEmail.Trim().ToLowerInvariant();
            if (!new EmailAddressAttribute().IsValid(email))
                return "Enter a valid operations admin email.";
            var (issued, mustChange, pwErr) = PasswordPolicy.ResolveIssuedPassword(temporaryPassword, mustChangeIfCustom: true);
            if (pwErr != null) return pwErr;

            var dbUser = await _context.Users.IgnoreQueryFilters()
                .FirstOrDefaultAsync(u => u.Email != null && u.Email.ToLower() == email);
            if (dbUser != null)
            {
                if (!string.Equals(dbUser.Role, "OpsAdmin", StringComparison.OrdinalIgnoreCase))
                    return "That email already belongs to a " + dbUser.Role + " account. Use a different email.";
                if (dbUser.OrganizationId != org.Id)
                    return "That operations admin already belongs to another company.";
                return "That operations admin is already on this company.";
            }

            var hasher = new Microsoft.AspNetCore.Identity.PasswordHasher<User>();
            _context.Users.Add(new User
            {
                Email = email,
                Username = email,
                Role = "OpsAdmin",
                OrganizationId = org.Id,
                PasswordHash = hasher.HashPassword(null!, issued),
                MustChangePassword = mustChange
            });
            AccountController.UserOrganizations[email] = org.Id;
            AddAudit("Operations Admin Created", $"{email} created as operations admin of {org.CompanyCode} {org.Name} (temporary password assigned; must change on first login)");
            await _context.SaveChangesAsync();
            if (PasswordPolicy.WantsGenerated(temporaryPassword)) _issuedOpsPw = issued;
            return null;
        }

        // ── Legacy company addresses (the company page /nanosec/{slug} is now the Operations Admin sign-in, see AccountController) ──
        
        // Soft landings for bare paths (no id/slug) so users are not left on raw 404s
        [HttpGet("OrganizationDetails")]
        public IActionResult OrganizationDetailsBare()
        {
            TempData["Error"] = "Select an organization from the list to manage it.";
            return RedirectToAction(nameof(Index));
        }

        [HttpGet("TenantPortal")]
        public IActionResult TenantPortalBare()
        {
            TempData["Error"] = "Open a company from the list. Its address is /nanosec/{slug}.";
            return RedirectToAction(nameof(Index));
        }

        [AllowAnonymous]
        [HttpGet("/org/{slug}")]
        public IActionResult TenantPortalLegacy(string slug) =>
            RedirectPermanent(CompanyUrls.Portal(slug));


    }
}
