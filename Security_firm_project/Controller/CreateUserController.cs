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
    /// Unified Create User page (Option B) and the Admin Roles &amp; permissions grid.
    /// Lives in its own controller so Supervisors can reach Create User without opening the rest of AdminController.
    /// Allowed roles are unchanged: Admin/Office can create Guard, Supervisor, Client, Office; Supervisors can create Guards only.
    /// Shared persistence lives in <see cref="IUserProvisioningService"/>.
    /// </summary>
    [Authorize(Roles = "Admin,Supervisor,Office")]
    [Route("Admin")]
    public class CreateUserController : Controller
    {
        private readonly Security_firm_projectContext _context;
        private readonly IEmailSender _emailSender;
        private readonly IPermissionService _permissions;
        private readonly IUserProvisioningService _provisioning;
        private readonly ILogger<CreateUserController> _logger;

        public CreateUserController(
            Security_firm_projectContext context,
            IEmailSender emailSender,
            IPermissionService permissions,
            IUserProvisioningService provisioning,
            ILogger<CreateUserController> logger)
        {
            _context = context;
            _emailSender = emailSender;
            _permissions = permissions;
            _provisioning = provisioning;
            _logger = logger;
        }

        private int CurrentOrgId
        {
            get
            {
                var claim = User.Claims.FirstOrDefault(c => c.Type == "OrganizationId");
                return claim != null && int.TryParse(claim.Value, out var orgId) ? orgId : -1;
            }
        }

        // The views live in Views/Admin (the URL is /Admin/...), but this controller is named CreateUser, so MVC would look in Views/CreateUser.
        private const string CreateUserViewPath = "~/Views/Admin/CreateUser.cshtml";

        private bool IsSupervisorOnly => User.IsInRole("Supervisor") && !User.IsInRole("Admin") && !User.IsInRole("SuperAdmin");

        public class CreateUserInput
        {
            public string? Role { get; set; }
            public string? FullName { get; set; }
            public string? Email { get; set; }
            public string? Phone { get; set; }
            public string? TemporaryPassword { get; set; }
            public bool SendSetPasswordEmail { get; set; }

            public string? GuardName { get; set; }
            public string? WorkId { get; set; }
            public string? GuardEmail { get; set; }
            public string? Password { get; set; }
            public int? RegionId { get; set; }
            public int? ZoneId { get; set; }
            public int? PropertyId { get; set; }

            public string? ScopeKind { get; set; }
            public int? ScopeRegionId { get; set; }
            public int? ScopeZoneId { get; set; }
            public int? ScopePropertyId { get; set; }

            public string? Company { get; set; }
            public bool InviteClient { get; set; }
            public List<int>? PropertyIds { get; set; }
            public int DayGuardsRequired { get; set; } = 1;
            public int NightGuardsRequired { get; set; } = 1;
        }

        [HttpGet("CreateUser")]
        [HasPermission(PermissionKeys.UsersCreate)]
        public async Task<IActionResult> CreateUser(string? role = null)
        {
            if (!CanAccessCreateUser()) return Forbid();
            await PopulateCreateUserLookupsAsync();
            var allowed = AllowedCreateRoles();
            var selected = _provisioning.NormalizeRole(role);
            if (selected != null && !allowed.Contains(selected)) selected = allowed.FirstOrDefault();
            ViewBag.SelectedRole = selected ?? allowed.FirstOrDefault() ?? "Guard";
            ViewBag.AllowedRoles = allowed;
            ViewBag.EmailConfigured = _emailSender.IsConfigured;
            return View(CreateUserViewPath);
        }

        [HttpPost("CreateUser")]
        [ValidateAntiForgeryToken]
        [HasPermission(PermissionKeys.UsersCreate)]
        public async Task<IActionResult> CreateUser(CreateUserInput input, IFormFile? GuardPhotoFile = null, string? GuardPhotoBase64 = null, IFormFile? GuardPhotoUpload = null, string? GuardPhotoKeep = null)
        {
            if (!CanAccessCreateUser()) return Forbid();
            input ??= new CreateUserInput();
            var allowed = AllowedCreateRoles();
            var request = ToRequest(input);
            if (string.Equals(_provisioning.NormalizeRole(request.Role), "Guard", StringComparison.Ordinal))
            {
                // Guard photos: optional registered photo from the camera box on the guard card.
                var (photo, photoErr) = await GuardProfilePhotos.ReadOrKeptAsync(GuardPhotoFile, GuardPhotoBase64, GuardPhotoUpload, GuardPhotoKeep, User.Identity?.Name);
                if (photoErr != null)
                {
                    ModelState.AddModelError("", photoErr + " Take the photo again before creating the guard.");
                    return await RedisplayAsync(input);
                }
                request.GuardPhoto = photo;
            }
            request.SentByEmail = User.FindFirstValue(ClaimTypes.Name) ?? User.Identity?.Name ?? "admin@security.com";

            var options = new UserProvisionOptions
            {
                AllowedRoles = allowed,
                SupervisorScopeRequired = true,
                ClientPropertiesRequired = true,
                AllowClientInvitation = true,
                PropertyAllowedAsync = PropertyAllowedAsync
            };
            var result = await _provisioning.CreateAsync(CurrentOrgId, request, options,
                User.Identity?.Name ?? "user");

            if (!result.Succeeded)
            {
                foreach (var err in result.Errors)
                    ModelState.AddModelError("", err);
                // Guard photos: keep the checked photo so it survives the error round trip.
                if (request.GuardPhoto != null)
                    (ViewData["GuardPhotoKeepToken"], ViewData["GuardPhotoKeepPreview"]) = GuardProfilePhotos.Hold(request.GuardPhoto, User.Identity?.Name);
                return await RedisplayAsync(input);
            }

            if (result.Invitation != null && result.Email != null)
            {
                var token = result.Invitation.Token;
                var link = Url.Action("Register", "Client", new { token }, Request.Scheme)!;
                var orgName = await OrgNameAsync(CurrentOrgId);
                var subject = string.IsNullOrWhiteSpace(orgName) ? "Your nanosec client invitation" : $"{orgName}: your nanosec client invitation";
                var html = ClientOnboarding.BuildEmail(
                    string.IsNullOrWhiteSpace(orgName) ? "You're invited to nanosec" : $"{orgName} invited you to nanosec",
                    (string.IsNullOrWhiteSpace(orgName) ? "You have" : $"{orgName} has") + " invited you to the nanosec client portal. Click the button below to enter your details, choose how many guards you want on site, and set your own password.",
                    "Complete your registration", link, result.Invitation.ExpiresAt, orgName);
                var (emailed, error) = await SendEmailAsync(result.Email, subject, html);
                ShowLinkResult(result.Email, link, emailed, error, "invite");
                if (emailed) TempData["Success"] = $"Invitation emailed to {result.Email}.";
                return RedirectToAction(nameof(CreateUser), new { role = "Client" });
            }

            if (result.SendSetPasswordLink && result.Email != null)
            {
                if (result.ClientPortal)
                {
                    var (link, expiresUtc) = await IssueSetPasswordTokenAsync(result.Email, clientPortal: true);
                    var html = ClientOnboarding.BuildEmail("Set your nanosec password",
                        "Your nanosec client account has been created. Click the button below to set your own password and sign in.",
                        "Set your password", link, expiresUtc);
                    var (emailed, error) = await SendEmailAsync(result.Email, "Set your nanosec password", html);
                    ShowLinkResult(result.Email, link, emailed, error, "password");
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

            if (result.Role == "Guard" && IsSupervisorOnly) return Redirect("/Supervisor/Dashboard");
            return result.Role switch
            {
                "Guard" => RedirectToAction("Index", "Admin"),
                "Supervisor" => RedirectToAction("Supervisors", "Admin"),
                "Client" => RedirectToAction("Clients", "Admin"),
                "Office" => RedirectToAction("Dashboard", "Admin"),
                _ => RedirectToAction("Dashboard", "Admin")
            };
        }

        [HttpGet("CreateUser/scope-preview")]
        public async Task<IActionResult> ScopePreview(string? kind, int? regionId, int? zoneId, int? propertyId)
        {
            if (!CanAccessCreateUser()) return Forbid();
            var text = await _provisioning.ScopePreviewTextAsync(CurrentOrgId, kind, regionId, zoneId, propertyId);
            if (text == null) return Json(new { ok = false });
            return Json(new { ok = true, text });
        }

        [HttpGet("RolePermissions")]
        [Authorize(Roles = "Admin")]
        public async Task<IActionResult> RolePermissions()
        {
            var orgId = CurrentOrgId;
            if (orgId <= 0)
            {
                TempData["Error"] = "Your account is not linked to an organisation.";
                return RedirectToAction("Dashboard", "Admin");
            }
            var grid = await _permissions.GetGridAsync(orgId);
            ViewBag.Grid = grid;
            ViewBag.Catalog = PermissionKeys.Catalog;
            ViewBag.GridRoles = PermissionKeys.GridRoles;
            return View("~/Views/Admin/RolePermissions.cshtml");
        }

        [HttpPost("RolePermissions")]
        [Authorize(Roles = "Admin")]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> RolePermissionsSave()
        {
            var orgId = CurrentOrgId;
            if (orgId <= 0)
            {
                TempData["Error"] = "Your account is not linked to an organisation.";
                return RedirectToAction(nameof(RolePermissions));
            }

            var grid = new Dictionary<string, IReadOnlyDictionary<string, bool>>(StringComparer.OrdinalIgnoreCase);
            foreach (var role in PermissionKeys.GridRoles)
            {
                var inner = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);
                foreach (var key in PermissionKeys.All)
                {
                    var field = $"perm_{role}_{key.Replace('.', '_')}";
                    inner[key] = Request.Form[field].Any(v =>
                        string.Equals(v, "true", StringComparison.OrdinalIgnoreCase)
                        || string.Equals(v, "on", StringComparison.OrdinalIgnoreCase));
                }
                grid[role] = inner;
            }
            await _permissions.SaveGridAsync(orgId, grid);
            await LogAuditAsync(AuditTrail.Security, "Role Permissions Updated", $"Permissions grid saved");
            TempData["Success"] = "Permissions saved for your organisation.";
            return RedirectToAction(nameof(RolePermissions));
        }

        private bool CanAccessCreateUser() => AllowedCreateRoles().Count > 0;

        private List<string> AllowedCreateRoles()
        {
            if (User.IsInRole("Admin") || User.IsInRole("Office"))
                return new List<string> { "Guard", "Supervisor", "Client", "Office" };
            if (IsSupervisorOnly)
                return new List<string> { "Guard" };
            return new List<string>();
        }

        private async Task<IActionResult> RedisplayAsync(CreateUserInput input)
        {
            await PopulateCreateUserLookupsAsync();
            var selected = _provisioning.NormalizeRole(input.Role);
            var allowed = AllowedCreateRoles();
            if (selected != null && !allowed.Contains(selected)) selected = allowed.FirstOrDefault();
            ViewBag.SelectedRole = selected ?? allowed.FirstOrDefault() ?? "Guard";
            ViewBag.AllowedRoles = allowed;
            ViewBag.EmailConfigured = _emailSender.IsConfigured;
            ViewBag.Input = input;
            return View(CreateUserViewPath);
        }

        private async Task PopulateCreateUserLookupsAsync()
        {
            var orgId = CurrentOrgId;
            var regionsQ = _context.Regions.Where(r => r.OrganizationId == orgId && r.IsActive).OrderBy(r => r.Name);
            var zonesQ = _context.Zones.Where(z => z.OrganizationId == orgId).OrderBy(z => z.Name);
            var propertiesQ = _context.Properties.Include(s => s.Zone).Where(s => s.OrganizationId == orgId).OrderBy(s => s.Name);

            if (IsSupervisorOnly)
            {
                if (await SupervisorScope.VisibleRegionIdsAsync(_context, User) is { Count: > 0 } regionIds)
                    regionsQ = regionsQ.Where(r => regionIds.Contains(r.Id)).OrderBy(r => r.Name);
                if (await SupervisorScope.VisibleZoneIdsAsync(_context, User) is { Count: > 0 } zoneIds)
                    zonesQ = zonesQ.Where(z => zoneIds.Contains(z.Id)).OrderBy(z => z.Name);
                if (await SupervisorScope.VisiblePropertyIdsAsync(_context, User) is { } propertyIds)
                    propertiesQ = propertiesQ.Where(s => propertyIds.Contains(s.Id)).OrderBy(s => s.Name);
            }

            ViewBag.AvailableRegions = await regionsQ.ToListAsync();
            ViewBag.AvailableZones = await zonesQ.ToListAsync();
            ViewBag.AvailableProperties = await propertiesQ.ToListAsync();
            ViewBag.IsSupervisor = IsSupervisorOnly;
        }

        private static UserProvisionRequest ToRequest(CreateUserInput input) => new()
        {
            Role = input.Role,
            FullName = input.FullName,
            Email = input.Email,
            Phone = input.Phone,
            TemporaryPassword = input.TemporaryPassword,
            GuardName = input.GuardName,
            WorkId = input.WorkId,
            GuardEmail = input.GuardEmail,
            Password = input.Password,
            RegionId = input.RegionId,
            ZoneId = input.ZoneId,
            PropertyId = input.PropertyId,
            ScopeKind = input.ScopeKind,
            ScopeRegionId = input.ScopeRegionId,
            ScopeZoneId = input.ScopeZoneId,
            ScopePropertyId = input.ScopePropertyId,
            Company = input.Company,
            InviteClient = input.InviteClient,
            PropertyIds = input.PropertyIds,
            DayGuardsRequired = input.DayGuardsRequired,
            NightGuardsRequired = input.NightGuardsRequired
        };

        private async Task IssueAndSendSetPasswordAsync(string email, string kind, string intro)
        {
            var (link, expiresUtc) = await IssueSetPasswordTokenAsync(email, clientPortal: false);
            var html = ClientOnboarding.BuildEmail("Set your nanosec password", intro, "Set your password", link, expiresUtc);
            var (emailed, error) = await SendEmailAsync(email, "Set your nanosec password", html);
            await LogAuditAsync("Administration", emailed ? "Set-Password Link Emailed" : "Set-Password Link Generated",
                $"Set-password link for {kind} {email} {(emailed ? "emailed" : "shown to admin")}");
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
            var tok = await ClientOnboarding.IssueSetPasswordTokenAsync(_context, email);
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

        private async Task<string?> OrgNameAsync(int orgId)
        {
            if (orgId <= 0) return null;
            var name = await _context.Organizations.IgnoreQueryFilters().Where(x => x.Id == orgId).Select(x => x.Name).FirstOrDefaultAsync();
            return string.IsNullOrWhiteSpace(name) ? null : name.Trim();
        }

        private async Task<bool> PropertyAllowedAsync(int propertyId)
        {
            var orgId = CurrentOrgId;
            var property = await _context.Properties.AsNoTracking().FirstOrDefaultAsync(s => s.Id == propertyId && s.OrganizationId == orgId);
            if (property == null) return false;
            if (!IsSupervisorOnly) return true;
            return await SupervisorScope.CanSeePropertyAsync(_context, User, propertyId);
        }

        private async Task LogAuditAsync(string category, string action, string detail, string status = "Success")
        {
            try
            {
                AuditTrail.Add(_context, category, action, User.Identity?.Name, detail, status, CurrentOrgId > 0 ? CurrentOrgId : null);
                await _context.SaveChangesAsync();
            }
            catch { }
        }
    }
}
