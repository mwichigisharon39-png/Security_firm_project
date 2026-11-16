using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Security_firm_project.Data;
using Security_firm_project.Models;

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
        
        public SuperAdminController(Security_firm_projectContext context, Security_firm_project.Services.ISecretProvider secretProvider, Security_firm_project.Services.IEmailSender emailSender, Security_firm_project.Services.IPermissionService permissions)
        {
            _context = context;
            _secretProvider = secretProvider;
            _emailSender = emailSender;
            _permissions = permissions;
        }

        public class OrgSummaryViewModel
        {
            public int Id { get; set; }
            public string Name { get; set; } = string.Empty;
            public string Slug { get; set; } = string.Empty;
            public string BusinessRegistrationNumber { get; set; } = string.Empty;
            public string ContactEmail { get; set; } = string.Empty;
            public string Phone { get; set; } = string.Empty;
            public int SitesCount { get; set; }
            public int UsersCount { get; set; }
            public bool IsActive { get; set; }
            public string TenantUrl => $"/org/{Slug}";
        }

        public class OrganizationDetailsViewModel
        {
            public Organization Organization { get; set; } = default!;
            public List<Site> AssignedSites { get; set; } = new();
            public List<Site> AvailableSites { get; set; } = new();
            public List<string> AssignedAdmins { get; set; } = new();
            public List<string> AssignedGuards { get; set; } = new();
            /// <summary>Admins of this org who have not set their password yet: (UserId, Email, link expiry, link still valid).</summary>
            public List<(int UserId, string Email, DateTime? LinkExpiresUtc, bool LinkActive)> AwaitingPassword { get; set; } = new();
        }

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
                    BusinessRegistrationNumber = o.BusinessRegistrationNumber,
                    ContactEmail = o.ContactEmail,
                    Phone = o.Phone,
                    SitesCount = _context.Site.Count(s => s.OrganizationId == o.Id),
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
            ViewBag.ActiveSites = await _context.Site.CountAsync();

            return View(orgs);
        }

        [HttpGet("Organization/{id:int}")]
        public async Task<IActionResult> OrganizationDetails(int id)
        {
            var org = await _context.Organizations
                .Include(o => o.Sites)
                .FirstOrDefaultAsync(o => o.Id == id);

            if (org == null)
            {
                TempData["Error"] = $"Organization #{id} was not found (it may have been removed).";
                return RedirectToAction(nameof(Index));
            }

            var assignedSites = await _context.Site
                .Where(s => s.OrganizationId == org.Id)
                .ToListAsync();

            var availableSites = await _context.Site
                .Where(s => s.OrganizationId == null)
                .ToListAsync();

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

            var assignedGuards = assignedEmails
                .Where(e => (AccountController.Users.TryGetValue(e, out var u) && u.Role == "Guard") ||
                            dbOrgUsers.Any(u => string.Equals(u.Email, e, StringComparison.OrdinalIgnoreCase) && u.Role == "Guard"))
                .ToList();

            var awaiting = dbOrgUsers.Where(u => u.Role == "Admin" && u.PasswordHash == "" && !string.IsNullOrEmpty(u.Email)).ToList();
            var awaitingEmails = awaiting.Select(u => u.Email!.ToLower()).ToList();
            var tokens = await _context.PasswordResetTokens.Where(t => awaitingEmails.Contains(t.Email.ToLower())).ToListAsync();

            var viewModel = new OrganizationDetailsViewModel
            {
                Organization = org,
                AssignedSites = assignedSites,
                AvailableSites = availableSites,
                AssignedAdmins = assignedAdmins,
                AssignedGuards = assignedGuards,
                AwaitingPassword = awaiting.Select(u =>
                {
                    var mine = tokens.Where(t => string.Equals(t.Email, u.Email, StringComparison.OrdinalIgnoreCase)).ToList();
                    return (u.Id, u.Email!, mine.Count > 0 ? mine.Max(t => t.ExpiresAt) : (DateTime?)null,
                        mine.Any(t => !t.IsUsed && t.ExpiresAt > DateTime.UtcNow));
                }).ToList()
            };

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

        [HttpPost("CreateOrganization")]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> CreateOrganization(string name, string registrationNumber, string contactEmail, string phone)
        {
            if (string.IsNullOrWhiteSpace(name) || string.IsNullOrWhiteSpace(contactEmail))
                return RedirectToAction(nameof(Index));

            var trimmedName = name.Trim();
            var slug = Regex.Replace(trimmedName.ToLower(), @"[^a-z0-9]+", "-").Trim('-');
            if (string.IsNullOrEmpty(slug))
                slug = "firm-" + Guid.NewGuid().ToString("N")[..6];

            var baseSlug = slug;
            int counter = 1;
            while (await _context.Organizations.AnyAsync(o => o.Slug == slug))
            {
                slug = $"{baseSlug}-{counter++}";
            }

            var org = new Organization
            {
                Name = trimmedName,
                Slug = slug,
                BusinessRegistrationNumber = registrationNumber?.Trim() ?? string.Empty,
                ContactEmail = contactEmail.Trim(),
                Phone = phone?.Trim() ?? string.Empty,
                IsActive = true,
                CreatedAt = DateTime.UtcNow
            };

            _context.Organizations.Add(org);
            await _context.SaveChangesAsync();
            await _permissions.EnsureDefaultsAsync(org.Id);

            return RedirectToAction(nameof(Index));
        }

        [HttpPost("AssignSiteToOrganization")]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> AssignSiteToOrganization(int organizationId, int siteId)
        {
            var site = await _context.Site.FindAsync(siteId);
            if (site != null)
            {
                site.OrganizationId = organizationId;
                await _context.SaveChangesAsync();
            }

            return RedirectToAction(nameof(OrganizationDetails), new { id = organizationId });
        }

        [HttpPost("RemoveSiteFromOrganization")]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> RemoveSiteFromOrganization(int organizationId, int siteId)
        {
            var site = await _context.Site.FindAsync(siteId);
            if (site != null && site.OrganizationId == organizationId)
            {
                site.OrganizationId = null;
                await _context.SaveChangesAsync();
            }

            return RedirectToAction(nameof(OrganizationDetails), new { id = organizationId });
        }

        [HttpPost("ToggleStatus")]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> ToggleStatus(int organizationId)
        {
            var org = await _context.Organizations.FindAsync(organizationId);
            if (org != null)
            {
                org.IsActive = !org.IsActive;
                await _context.SaveChangesAsync();
            }

            return RedirectToAction(nameof(OrganizationDetails), new { id = organizationId });
        }

        [HttpPost("AssignTenantAdmin")]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> AssignTenantAdmin(int organizationId, string adminEmail, string? returnUrl = null)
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
                AccountController.Users[email] = (existing.Password, "Admin", existing.AssignedSite, existing.Region);
            }
            // New emails are NOT added to the in-memory demo store (no default password); they live in the DB only.

            // Persist in-memory map
            AccountController.UserOrganizations[email] = organizationId;

            var isNew = dbUser == null;
            if (dbUser != null)
            {
                // Existing Admin: organisation updated, password and role untouched.
                dbUser.OrganizationId = organizationId;
                dbUser.Role = "Admin";
            }
            else
            {
                // New admin: NO usable password ("" never verifies). They choose their own from the emailed link.
                dbUser = new User
                {
                    Email = email,
                    Role = "Admin",
                    OrganizationId = organizationId,
                    PasswordHash = string.Empty
                };
                _context.Users.Add(dbUser);
            }
            await _context.SaveChangesAsync();
            AddAudit("Tenant Admin Assigned", $"{email} assigned as admin of organization #{organizationId}" + (isNew ? " (new account, no password; awaiting set-password)" : " (existing account; password unchanged)"));
            if (isNew)
                await SendAdminSetPasswordAsync(email, organizationId, "Set-Password Link");
            else
                await _context.SaveChangesAsync();

            if (!string.IsNullOrEmpty(returnUrl) && Url.IsLocalUrl(returnUrl))
                return Redirect(returnUrl);

            return RedirectToAction(nameof(OrganizationDetails), new { id = organizationId });
        }

        [HttpPost("ResendAdminSetPassword")]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> ResendAdminSetPassword(int organizationId, int userId)
        {
            var user = await _context.Users.FirstOrDefaultAsync(u => u.Id == userId && u.OrganizationId == organizationId && u.Role == "Admin" && u.PasswordHash == "" && u.Email != null);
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
            var orgName = await _context.Organizations.Where(o => o.Id == organizationId).Select(o => o.Name).FirstOrDefaultAsync() ?? "your company";
            var html = Security_firm_project.Services.ClientOnboarding.BuildEmail(
                "Set your nanosec password",
                $"You have been made an administrator of {orgName} on nanosec. Click the button below to set your own password and sign in.",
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
                $"Set-password link for admin {email} (org #{organizationId}) {(emailed ? "emailed" : "shown to super admin (email not sent)")}{(error is null ? "" : ": " + error)}; previous links invalidated",
                error is null ? "Success" : "Warning");
            await _context.SaveChangesAsync();
        }

        private void AddAudit(string action, string detail, string status = "Success") =>
            _context.AuditLogs.Add(new AuditLog { Actor = User.Identity?.Name ?? "superadmin", Category = "Administration", Action = action, Detail = detail, Status = status, Timestamp = DateTime.UtcNow });

        // ── Public Tenant Landing / Portal Route ─────────────────────
        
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
            TempData["Error"] = "Open a tenant portal via its /org/{slug} URL from the organizations list.";
            return RedirectToAction(nameof(Index));
        }

[AllowAnonymous]
        [HttpGet("/org/{slug}")]
        public async Task<IActionResult> TenantPortal(string slug)
        {
            if (string.IsNullOrWhiteSpace(slug))
            {
                TempData["Error"] = "Tenant portal slug is required.";
                return RedirectToAction(nameof(Index));
            }

            var org = await _context.Organizations
                .Include(o => o.Sites)
                .FirstOrDefaultAsync(o => o.Slug == slug.Trim().ToLower());

            if (org == null)
            {
                TempData["Error"] = $"No organization found for slug '{slug}'.";
                return RedirectToAction(nameof(Index));
            }

            return View("TenantPortal", org);
        }
    }
}
