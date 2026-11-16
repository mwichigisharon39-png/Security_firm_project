using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Security_firm_project.Data;
using Security_firm_project.Models;
using System;
using System.Threading.Tasks;

namespace Security_firm_project.Controllers
{
    /// <summary>
    /// Handles the client self-registration flow triggered by an invitation link.
    /// This controller is intentionally AllowAnonymous so that a new client can
    /// access the registration page without being logged in.
    /// </summary>
    [Route("[controller]")]
    public class ClientController : Controller
    {
        private readonly Security_firm_projectContext _context;
        public ClientController(Security_firm_projectContext context) => _context = context;

        // ── GET /Client/Register?token=<token> ───────────────────────────────
        [HttpGet("Register")]
        public async Task<IActionResult> Register(string? token)
        {
            if (string.IsNullOrWhiteSpace(token))
                return BadRequest("Missing registration token.");

            var invite = await ValidInviteAsync(token);
            if (invite == null)
                return View("InvalidToken");

            await PrepareRegisterViewAsync(invite, invite.DayGuardsRequired, invite.NightGuardsRequired, invite.SiteId);
            return View();
        }

        /// <summary>A site the client may pick on the (anonymous) registration page: name and zone only.</summary>
        public sealed record RegisterSiteOption(int Id, string Name, string? Zone);

        private Task<ClientInvitation?> ValidInviteAsync(string token) =>
            _context.ClientInvitations.IgnoreQueryFilters()
                .FirstOrDefaultAsync(i => i.Token == token && !i.IsUsed && i.ExpiresAt > DateTime.UtcNow);

        /// <summary>The invite's organization: stored on the invite (new invites), else the sending admin's org (older invites).</summary>
        private async Task<int?> InviteOrgIdAsync(ClientInvitation invite)
        {
            if (invite.OrganizationId is int stored && stored > 0) return stored;
            if (string.IsNullOrWhiteSpace(invite.SentByEmail)) return null;
            var senderEmail = invite.SentByEmail.Trim().ToLower();
            var inviter = await _context.Users.IgnoreQueryFilters()
                .FirstOrDefaultAsync(u => u.Email != null && u.Email.ToLower() == senderEmail);
            if (inviter?.OrganizationId is int org) return org;
            return AccountController.UserOrganizations.TryGetValue(senderEmail, out var mapped) ? mapped : null;
        }

        /// <summary>
        /// Sites of the invite's org that no client holds yet (Site has a single ClientUserId, so taken sites are left out;
        /// a client who needs a taken site asks the admin). Explicitly scoped to the org because this page is anonymous.
        /// </summary>
        private async Task<List<RegisterSiteOption>> FreeSitesAsync(int orgId)
        {
            var clients = await _context.Users.IgnoreQueryFilters()
                .Where(u => u.Role == "Client" && u.OrganizationId == orgId)
                .Select(u => new { u.Id, u.AssignedSite }).ToListAsync();
            var clientIds = clients.Select(c => c.Id).ToHashSet();
            var takenNames = clients.Where(c => !string.IsNullOrWhiteSpace(c.AssignedSite))
                .Select(c => c.AssignedSite!.Trim().ToLower()).ToHashSet();
            var sites = await _context.Site.IgnoreQueryFilters().Where(s => s.OrganizationId == orgId)
                .OrderBy(s => s.Name)
                .Select(s => new { s.Id, s.Name, s.ClientUserId, Zone = s.Zone != null ? s.Zone.Name : null })
                .ToListAsync();
            return sites.Where(s => !(s.ClientUserId > 0 && clientIds.Contains(s.ClientUserId)) && !takenNames.Contains(s.Name.Trim().ToLower()))
                .Select(s => new RegisterSiteOption(s.Id, s.Name, s.Zone)).ToList();
        }

        private async Task PrepareRegisterViewAsync(ClientInvitation invite, int day, int night, int? siteId)
        {
            var orgId = await InviteOrgIdAsync(invite);
            ViewBag.Token        = invite.Token;
            ViewBag.InvitedEmail = invite.InvitedEmail;
            ViewBag.DayGuards    = day;
            ViewBag.NightGuards  = night;
            ViewBag.OrgName      = orgId is int o
                ? await _context.Organizations.IgnoreQueryFilters().Where(x => x.Id == o).Select(x => x.Name).FirstOrDefaultAsync()
                : null;
            ViewBag.SiteOptions  = orgId is int o2 ? await FreeSitesAsync(o2) : new List<RegisterSiteOption>();
            ViewBag.SelectedSiteId = siteId;
        }

        // ── POST /Client/Register ────────────────────────────────────────────
        [HttpPost("Register")]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Register(
            string token,
            string? companyName,
            string contactEmail,
            string phone,
            string password,
            string confirmPassword,
            int? dayGuards = null,
            int? nightGuards = null,
            int? siteId = null)
        {
            if (string.IsNullOrWhiteSpace(token))
                return BadRequest("Missing registration token.");

            var invite = await ValidInviteAsync(token);
            if (invite == null)
                return View("InvalidToken");

            // Organization always comes from the invite; nothing posted can change it.
            var orgId = await InviteOrgIdAsync(invite);
            if (orgId == null)
                ModelState.AddModelError("", "This invitation is not linked to a security company. Ask your administrator to send a new invitation.");

            var day = dayGuards ?? invite.DayGuardsRequired;
            var night = nightGuards ?? invite.NightGuardsRequired;
            if (day < Services.GuardCoverage.MinGuards || day > Services.GuardCoverage.MaxGuards ||
                night < Services.GuardCoverage.MinGuards || night > Services.GuardCoverage.MaxGuards)
                ModelState.AddModelError("", $"Guards on site must be between {Services.GuardCoverage.MinGuards} and {Services.GuardCoverage.MaxGuards} for each shift.");
            var pwError = Services.ClientOnboarding.ValidatePassword(password, confirmPassword);
            if (pwError != null)
                ModelState.AddModelError("", pwError);

            // Site: must be one of the invite org's free sites (zone is derived from the site, never posted).
            Site? site = null;
            if (orgId is int org)
            {
                var free = await FreeSitesAsync(org);
                if (siteId is int sid && sid > 0)
                {
                    if (free.Any(f => f.Id == sid))
                        site = await _context.Site.IgnoreQueryFilters().Include(s => s.Zone).FirstOrDefaultAsync(s => s.Id == sid && s.OrganizationId == org);
                    if (site == null)
                        ModelState.AddModelError("", "That site is not available. Pick another site, or ask your security company.");
                }
                else if (free.Count > 0)
                    ModelState.AddModelError("", "Select your site.");
            }

            var email = (contactEmail?.Trim() ?? invite.InvitedEmail).ToLower();
            // Client / company name is never taken from the form: it is the inviting organization's name (posted companyName is ignored).
            var inviteOrgName = orgId is int onm
                ? await _context.Organizations.IgnoreQueryFilters().Where(x => x.Id == onm).Select(x => x.Name).FirstOrDefaultAsync()
                : null;
            var displayName = !string.IsNullOrWhiteSpace(inviteOrgName) ? inviteOrgName.Trim() : email;
            var phoneNumber = phone?.Trim() ?? string.Empty;

            var hasher = new Microsoft.AspNetCore.Identity.PasswordHasher<User>();
            var existingUser = ModelState.ErrorCount > 0 ? null
                : await _context.Users.IgnoreQueryFilters().FirstOrDefaultAsync(u => u.Email != null && u.Email.ToLower() == email);

            if (existingUser != null && !string.Equals(existingUser.Role, "Client", StringComparison.OrdinalIgnoreCase))
                // Never let an invite link take over a staff account.
                ModelState.AddModelError("", "This e-mail address already belongs to a staff account. Use a different contact e-mail or ask your administrator.");

            if (ModelState.ErrorCount > 0)
            {
                await PrepareRegisterViewAsync(invite, day, night, siteId);
                return View();
            }

            User client;
            if (existingUser != null)
            {
                client = existingUser;
                client.PasswordHash = hasher.HashPassword(null!, password);
                client.MustChangePassword = false;
                client.Role = "Client";
                client.Username = displayName;
                client.PhoneNumber = phoneNumber;
                client.OrganizationId = orgId;
            }
            else
            {
                client = new User
                {
                    Email = email,
                    Username = displayName,
                    PhoneNumber = phoneNumber,
                    PasswordHash = hasher.HashPassword(null!, password),
                    Role = "Client",
                    MustChangePassword = false,
                    OrganizationId = orgId
                };
                _context.Users.Add(client);
            }
            if (site != null) client.AssignedSite = site.Name;

            // Sync in-memory user registries
            AccountController.Users[email] = (string.Empty, "Client", site?.Name ?? "", "");
            AccountController.UserOrganizations[email] = orgId!.Value;

            // Mark invitation as used
            invite.IsUsed = true;
            await _context.SaveChangesAsync();

            // Link the site directly: it was free and the invite came from that org (admin trusted this e-mail).
            if (site != null)
            {
                site.ClientUserId = client.Id;
                _context.AuditLogs.Add(new AuditLog
                {
                    Actor = email, Category = "Client", Action = "Client Linked To Site",
                    Detail = $"{displayName} chose site {site.Name} ({(site.Zone != null ? "zone " + site.Zone.Name : "standalone")}) at registration (invitation #{invite.Id}, org {orgId})",
                    Status = "Success", Timestamp = DateTime.UtcNow
                });
            }

            // Guard numbers still need admin approval.
            _context.GuardRequirementRequests.Add(new GuardRequirementRequest
            {
                ClientUserId = displayName, ClientUserPk = client.Id, OrganizationId = orgId,
                SiteId = site?.Id, PreviousDayGuards = site?.DayGuardsRequired, PreviousNightGuards = site?.NightGuardsRequired,
                DayGuards = day, NightGuards = night, Source = "Registration", Status = "Pending",
                Reason = "Requested at registration", CreatedAt = DateTime.UtcNow
            });
            _context.AuditLogs.Add(new AuditLog
            {
                Actor = email, Category = "Client", Action = "Guard Requirements Requested",
                Detail = $"{displayName} registered and requested {day} day / {night} night guard(s) on site" + (site != null ? $" at {site.Name}" : " (no site chosen yet)") + " (pending admin approval)",
                Status = "Success", Timestamp = DateTime.UtcNow
            });
            _context.AuditLogs.Add(new AuditLog { Actor = email, Category = "Client", Action = "Client Registered",
                Detail = $"{displayName} completed registration via invitation #{invite.Id} and set their own password", Status = "Success", Timestamp = DateTime.UtcNow });
            await _context.SaveChangesAsync();

            TempData["SuccessMessage"] = "Registration complete! You can now log in.";
            return RedirectToAction("Login", "Account");
        }

        // ── GET /Client/SetPassword?token=<token> (admin-created client accounts) ──
        [HttpGet("SetPassword")]
        public async Task<IActionResult> SetPassword(string? token)
        {
            var t = await ValidSetPasswordTokenAsync(token);
            if (t == null) return View("InvalidToken");
            ViewBag.Token = token;
            ViewBag.InvitedEmail = t.Value.Email;
            ViewBag.SetPasswordOnly = true;
            return View("Register");
        }

        // ── POST /Client/SetPassword ─────────────────────────────────────────
        [HttpPost("SetPassword")]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> SetPassword(string token, string password, string confirmPassword)
        {
            var t = await ValidSetPasswordTokenAsync(token);
            if (t == null) return View("InvalidToken");
            var pwError = Services.ClientOnboarding.ValidatePassword(password, confirmPassword);
            if (pwError != null)
            {
                ModelState.AddModelError("", pwError);
                ViewBag.Token = token;
                ViewBag.InvitedEmail = t.Value.Email;
                ViewBag.SetPasswordOnly = true;
                return View("Register");
            }

            var (row, user) = t.Value.Pair;
            var hasher = new Microsoft.AspNetCore.Identity.PasswordHasher<User>();
            user.PasswordHash = hasher.HashPassword(user, password);
            user.MustChangePassword = false;
            row.IsUsed = true;
            _context.AuditLogs.Add(new AuditLog { Actor = user.Email ?? "client", Category = "Client", Action = "Client Password Set",
                Detail = $"{user.Email} set their own password via the emailed link", Status = "Success", Timestamp = DateTime.UtcNow });
            await _context.SaveChangesAsync();

            TempData["SuccessMessage"] = "Your password is set. You can now log in.";
            return RedirectToAction("Login", "Account");
        }

        /// <summary>Unused, unexpired token for an existing client account (single use, 72h).</summary>
        private async Task<(string Email, (PasswordResetToken Row, User User) Pair)?> ValidSetPasswordTokenAsync(string? token)
        {
            if (string.IsNullOrWhiteSpace(token)) return null;
            var row = await _context.PasswordResetTokens.FirstOrDefaultAsync(x => x.Token == token && !x.IsUsed && x.ExpiresAt > DateTime.UtcNow);
            if (row == null) return null;
            var email = row.Email.ToLower();
            var user = await _context.Users.IgnoreQueryFilters().FirstOrDefaultAsync(u => u.Email != null && u.Email.ToLower() == email && u.Role == "Client");
            if (user == null) return null;
            return (row.Email, (row, user));
        }
    }
}
