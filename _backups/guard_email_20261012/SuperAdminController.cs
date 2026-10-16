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
        
        public SuperAdminController(Security_firm_projectContext context, Security_firm_project.Services.ISecretProvider secretProvider)
        {
            _context = context;
            _secretProvider = secretProvider;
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
                            dbOrgUsers.Any(u => u.Email.Equals(e, StringComparison.OrdinalIgnoreCase) && u.Role == "Admin"))
                .ToList();

            var assignedGuards = assignedEmails
                .Where(e => (AccountController.Users.TryGetValue(e, out var u) && u.Role == "Guard") ||
                            dbOrgUsers.Any(u => u.Email.Equals(e, StringComparison.OrdinalIgnoreCase) && u.Role == "Guard"))
                .ToList();

            var viewModel = new OrganizationDetailsViewModel
            {
                Organization = org,
                AssignedSites = assignedSites,
                AvailableSites = availableSites,
                AssignedAdmins = assignedAdmins,
                AssignedGuards = assignedGuards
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
            if (AccountController.Users.ContainsKey(email))
            {
                var existing = AccountController.Users[email];
                AccountController.Users[email] = (existing.Password, "Admin", existing.AssignedSite, existing.Region);
            }
            else
            {
                // TODO: secret moved to DB
                var defaultPassword = await _secretProvider.GetSecretAsync("DefaultAdminPassword") ?? "Admin@123";
                AccountController.Users[email] = (defaultPassword, "Admin", "", "");
            }

            // Persist in-memory map
            AccountController.UserOrganizations[email] = organizationId;

            // Also persist to DB Users table so the mapping survives restarts
            var dbUser = await _context.Users.FirstOrDefaultAsync(u => u.Email.ToLower() == email);
            if (dbUser != null)
            {
                dbUser.OrganizationId = organizationId;
                dbUser.Role = "Admin";
            }
            else
            {
                var hasher = new Microsoft.AspNetCore.Identity.PasswordHasher<User>();
                var defaultPassword = await _secretProvider.GetSecretAsync("DefaultAdminPassword") ?? "Admin@123";
                dbUser = new User
                {
                    Email = email,
                    Role = "Admin",
                    OrganizationId = organizationId,
                    PasswordHash = hasher.HashPassword(null!, defaultPassword)
                };
                _context.Users.Add(dbUser);
            }
            await _context.SaveChangesAsync();

            if (!string.IsNullOrEmpty(returnUrl) && Url.IsLocalUrl(returnUrl))
                return Redirect(returnUrl);

            return RedirectToAction(nameof(OrganizationDetails), new { id = organizationId });
        }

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
