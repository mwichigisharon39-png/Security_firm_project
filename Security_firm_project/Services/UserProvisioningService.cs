using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Security_firm_project.Controllers;
using Security_firm_project.Data;
using Security_firm_project.Models;

namespace Security_firm_project.Services
{
    public class UserProvisioningService : IUserProvisioningService
    {
        private readonly Security_firm_projectContext _db;
        private static readonly PasswordHasher<User> Hasher = new();

        public UserProvisioningService(Security_firm_projectContext db)
        {
            _db = db;
        }

        public string? NormalizeRole(string? role)
        {
            if (string.IsNullOrWhiteSpace(role)) return null;
            var r = role.Trim();
            if (r.Equals("Guard", StringComparison.OrdinalIgnoreCase)) return "Guard";
            if (r.Equals("Supervisor", StringComparison.OrdinalIgnoreCase)) return "Supervisor";
            if (r.Equals("Client", StringComparison.OrdinalIgnoreCase)) return "Client";
            if (r.Equals("Admin", StringComparison.OrdinalIgnoreCase)) return "Admin";
            if (r.Equals("Office", StringComparison.OrdinalIgnoreCase) || r.Equals("Admin / Office", StringComparison.OrdinalIgnoreCase))
                return "Office";
            if (r.Equals("SuperAdmin", StringComparison.OrdinalIgnoreCase)) return "SuperAdmin";
            if (r.Equals("OpsAdmin", StringComparison.OrdinalIgnoreCase)) return "OpsAdmin";
            if (r.Equals("PropertyAdmin", StringComparison.OrdinalIgnoreCase)) return "PropertyAdmin";
            return null;
        }

        public async Task<UserProvisionResult> CreateAsync(
            int organizationId,
            UserProvisionRequest request,
            UserProvisionOptions options,
            string actor)
        {
            var result = new UserProvisionResult();
            request ??= new UserProvisionRequest();
            if (organizationId <= 0)
            {
                result.Errors.Add("Your account is not linked to an organisation.");
                return result;
            }

            var role = NormalizeRole(request.Role);
            result.Role = role ?? "";
            if (role == null || !options.AllowedRoles.Contains(role, StringComparer.OrdinalIgnoreCase))
            {
                result.Errors.Add("You are not allowed to create that role.");
                return result;
            }

            return role switch
            {
                "Guard" => await CreateGuardAsync(organizationId, request, options, actor, result),
                "Supervisor" => await CreateSupervisorAsync(organizationId, request, options, actor, result),
                "Client" => await CreateClientAsync(organizationId, request, options, actor, result),
                "Admin" => await CreateStaffRoleAsync(organizationId, request, "Admin", actor, result,
                    "Administration", "Admin Created",
                    $"Admin account {{0}} created",
                    "Admin {0} created. They must change the temporary password on first login at /staff/login.",
                    "admin",
                    "Your staff admin account has been created. Click the button below to set your own password and sign in at the Staff & Admin login."),
                "Office" => await CreateStaffRoleAsync(organizationId, request, "Office", actor, result,
                    "Administration", "Office User Created",
                    $"Office account {{0}} created",
                    "Office user {0} created. They must change the temporary password on first login at /staff/login. Access follows the Roles & permissions grid.",
                    "office",
                    "Your nanosec office account has been created. Click the button below to set your own password and sign in at the Staff & Admin login."),
                _ => Fail(result, "You are not allowed to create that role.")
            };
        }

        public async Task<string?> ScopePreviewTextAsync(int organizationId, string? kind, int? regionId, int? zoneId, int? siteId)
        {
            kind = (kind ?? "region").Trim().ToLowerInvariant();
            if (kind == "none" || kind == "") return "No sites assigned yet. You can add scope later.";
            if (kind == "region" && regionId is int rid && rid > 0)
            {
                var region = await _db.Regions.AsNoTracking().FirstOrDefaultAsync(r => r.Id == rid && r.OrganizationId == organizationId);
                if (region == null) return null;
                var zoneCount = await _db.Zones.CountAsync(z => z.RegionId == rid && z.OrganizationId == organizationId);
                var siteCount = await _db.Site.CountAsync(s => s.OrganizationId == organizationId && s.Zone != null && s.Zone.RegionId == rid);
                return $"{zoneCount} zone(s) — {siteCount} site(s) under {region.Name} are covered automatically.";
            }
            if (kind == "zone" && zoneId is int zid && zid > 0)
            {
                var zone = await _db.Zones.AsNoTracking().FirstOrDefaultAsync(z => z.Id == zid && z.OrganizationId == organizationId);
                if (zone == null) return null;
                var siteCount = await _db.Site.CountAsync(s => s.ZoneId == zid && s.OrganizationId == organizationId);
                return $"{siteCount} site(s) in {zone.Name} are covered automatically.";
            }
            if (kind == "site" && siteId is int sid && sid > 0)
            {
                var site = await _db.Site.AsNoTracking().FirstOrDefaultAsync(s => s.Id == sid && s.OrganizationId == organizationId);
                if (site == null) return null;
                return $"This supervisor will head {site.Name} only.";
            }
            return "";
        }

        private static UserProvisionResult Fail(UserProvisionResult result, string error)
        {
            result.Errors.Add(error);
            return result;
        }

        private async Task<UserProvisionResult> CreateGuardAsync(
            int orgId, UserProvisionRequest input, UserProvisionOptions options, string actor, UserProvisionResult result)
        {
            var gname = (input.GuardName ?? input.FullName)?.Trim() ?? string.Empty;
            var wid = input.WorkId?.Trim();
            var phoneNorm = NormalizeGuardPhone(input.Phone);
            var mail = OptionalEmail(input.GuardEmail ?? input.Email);

            if (gname.Length == 0 || !Regex.IsMatch(gname, "^[A-Za-z0-9_-]+$"))
                result.Errors.Add("Guard name is required and may only contain letters, numbers, '-' or '_' (no spaces or dots).");
            var widErr = await ValidateWorkIdAsync(orgId, wid, null);
            if (widErr != null) result.Errors.Add(widErr);
            if (phoneNorm == null)
                result.Errors.Add("A valid phone number is required. Use digits (optional +); a leading letter O is corrected to 0.");
            if (mail != null && mail.StartsWith("invalid:", StringComparison.Ordinal))
                result.Errors.Add("Enter a valid email address, or leave Email empty.");

            if (input.SiteId.HasValue && input.SiteId.Value > 0
                && options.SiteAllowedAsync != null && !await options.SiteAllowedAsync(input.SiteId.Value))
                result.Errors.Add("You can only assign a guard to a site within your scope.");

            var password = input.Password;
            if (!string.IsNullOrWhiteSpace(password))
            {
                var pwError = PasswordPolicy.Validate(password);
                if (pwError != null) result.Errors.Add(pwError);
            }

            if (!result.Succeeded) return result;

            var uName = gname + "." + wid;
            var email = mail != null && !mail.StartsWith("invalid:") ? mail : null;
            if (await UsernameOrEmailTakenAsync(uName, email))
            {
                result.Errors.Add("A user with this username or email already exists.");
                return result;
            }

            string? assignedSite = null;
            var regionName = string.Empty;
            if (input.SiteId.HasValue && input.SiteId.Value > 0)
            {
                var site = await _db.Site.Include(s => s.Zone).ThenInclude(z => z!.Region)
                    .FirstOrDefaultAsync(s => s.Id == input.SiteId.Value && s.OrganizationId == orgId);
                if (site == null || !_db.IsInCurrentTenant(site))
                {
                    result.Errors.Add("Selected site does not exist.");
                    return result;
                }

                assignedSite = site.Name;
                regionName = site.Zone?.Region?.Name ?? string.Empty;
                if (string.IsNullOrWhiteSpace(regionName) && input.RegionId is int rid && rid > 0)
                {
                    regionName = await _db.Regions.Where(r => r.Id == rid && r.OrganizationId == orgId)
                        .Select(r => r.Name).FirstOrDefaultAsync() ?? string.Empty;
                }
            }

            var pwd = !string.IsNullOrWhiteSpace(password) ? password : phoneNorm!;
            var newUser = new User
            {
                Username = uName,
                PhoneNumber = phoneNorm,
                Email = email,
                PasswordHash = Hasher.HashPassword(null!, pwd),
                Role = "Guard",
                AssignedSite = assignedSite,
                Region = string.IsNullOrWhiteSpace(regionName) ? null : regionName,
                WorkId = wid,
                OrganizationId = orgId,
                MustChangePassword = input.MustChangePassword ?? true
            };
            _db.Users.Add(newUser);
            await _db.SaveChangesAsync();

            RememberUser(newUser, phoneNorm!, "Guard", assignedSite ?? string.Empty, regionName);
            var siteNote = assignedSite != null
                ? $"created for site {assignedSite}"
                : "created with no site assigned yet";
            await LogAuditAsync(actor, "Administration", "Guard Created",
                $"Guard {uName} {siteNote} (must change password on first login)");

            result.User = newUser;
            result.Email = email;
            result.Role = "Guard";
            var assignLater = assignedSite == null
                ? " No property or site has been assigned yet; you can assign one later."
                : "";
            result.SuccessMessage = "Guard '" + uName + "' created successfully. Login: Username '" + uName + "' and Phone '" + phoneNorm + "'." + assignLater + (newUser.MustChangePassword ? " They must change their password on first login." : "");
            return result;
        }

        private async Task<UserProvisionResult> CreateSupervisorAsync(
            int orgId, UserProvisionRequest input, UserProvisionOptions options, string actor, UserProvisionResult result)
        {
            var name = (input.FullName ?? "").Trim();
            var email = RequiredEmail(input.Email, out var emailError);
            if (emailError != null) result.Errors.Add(emailError);

            var kind = (input.ScopeKind ?? (options.SupervisorScopeRequired ? "region" : "none")).Trim().ToLowerInvariant();
            if (kind is not ("region" or "zone" or "site" or "multi" or "none" or ""))
                kind = options.SupervisorScopeRequired ? "region" : "none";
            if (kind == "") kind = "none";

            int? regionId = kind == "region" ? input.ScopeRegionId : null;
            int? zoneId = kind == "zone" ? input.ScopeZoneId : null;
            int? siteId = kind == "site" ? input.ScopeSiteId : null;
            if (kind == "region" && (regionId is null or <= 0))
                result.Errors.Add("Pick the region this supervisor heads.");
            if (kind == "zone" && (zoneId is null or <= 0))
                result.Errors.Add("Pick the zone this supervisor heads.");
            if (kind == "site" && (siteId is null or <= 0))
                result.Errors.Add("Pick the site this supervisor heads.");
            if (kind == "none" && options.SupervisorScopeRequired)
                result.Errors.Add("Pick the region, zone or site this supervisor heads.");
            var multiRegionIds = (input.ScopeRegionIds ?? new()).Where(i => i > 0).Distinct().ToList();
            var multiZoneIds = (input.ScopeZoneIds ?? new()).Where(i => i > 0).Distinct().ToList();
            var multiSiteIds = (input.ScopeSiteIds ?? new()).Where(i => i > 0).Distinct().ToList();
            if (kind == "multi" && options.SupervisorScopeRequired && multiRegionIds.Count + multiZoneIds.Count + multiSiteIds.Count == 0)
                result.Errors.Add("Pick at least one region, zone or site this supervisor heads.");

            var (password, sendLink, credError) = ResolveStaffCredentials(input.TemporaryPassword);
            if (credError != null) result.Errors.Add(credError);
            if (!result.Succeeded) return result;

            if (await EmailTakenAsync(email!))
            {
                result.Errors.Add("A user with this email already exists.");
                return result;
            }
            if (!string.IsNullOrEmpty(name) && await UsernameTakenAsync(name))
            {
                result.Errors.Add("A user with this username already exists.");
                return result;
            }

            string assignedSite = string.Empty;
            string regionName = string.Empty;
            Region? region = null;
            Zone? zone = null;
            Site? site = null;
            if (kind == "region")
            {
                region = await _db.Regions.FirstOrDefaultAsync(r => r.Id == regionId && r.OrganizationId == orgId);
                if (region == null) return Fail(result, "Selected region does not exist.");
                regionName = region.Name;
            }
            else if (kind == "zone")
            {
                zone = await _db.Zones.Include(z => z.Region).FirstOrDefaultAsync(z => z.Id == zoneId && z.OrganizationId == orgId);
                if (zone == null) return Fail(result, "Selected zone does not exist.");
                regionName = zone.Region?.Name ?? string.Empty;
            }
            else if (kind == "site")
            {
                site = await _db.Site.Include(s => s.Zone).ThenInclude(z => z!.Region)
                    .FirstOrDefaultAsync(s => s.Id == siteId && s.OrganizationId == orgId);
                if (site == null || !_db.IsInCurrentTenant(site))
                    return Fail(result, "Selected site does not exist.");
                assignedSite = site.Name;
                regionName = site.Zone?.Region?.Name ?? string.Empty;
            }
            List<Region> multiRegions = new();
            List<Zone> multiZones = new();
            List<Site> multiSites = new();
            if (kind == "multi")
            {
                multiRegions = multiRegionIds.Count == 0 ? new() : await _db.Regions.Where(r => multiRegionIds.Contains(r.Id) && r.OrganizationId == orgId).ToListAsync();
                multiZones = multiZoneIds.Count == 0 ? new() : await _db.Zones.Include(z => z.Region).Where(z => multiZoneIds.Contains(z.Id) && z.OrganizationId == orgId).ToListAsync();
                multiSites = multiSiteIds.Count == 0 ? new() : await _db.Site.Include(s => s.Zone).ThenInclude(z => z!.Region)
                    .Where(s => multiSiteIds.Contains(s.Id) && s.OrganizationId == orgId).ToListAsync();
                if (multiRegions.Count != multiRegionIds.Count || multiZones.Count != multiZoneIds.Count || multiSites.Count != multiSiteIds.Count)
                    return Fail(result, "One of the selected regions, zones or sites does not exist.");
                if (multiSites.Any(x => !_db.IsInCurrentTenant(x)))
                    return Fail(result, "Selected site does not exist.");
                assignedSite = multiSites.FirstOrDefault()?.Name ?? string.Empty;
                regionName = multiRegions.FirstOrDefault()?.Name
                    ?? multiZones.Select(z => z.Region?.Name).FirstOrDefault(n => !string.IsNullOrEmpty(n))
                    ?? multiSites.Select(x => x.Zone?.Region?.Name).FirstOrDefault(n => !string.IsNullOrEmpty(n))
                    ?? string.Empty;
            }

            var user = new User
            {
                Username = string.IsNullOrEmpty(name) ? null : name,
                Email = email,
                PhoneNumber = string.IsNullOrWhiteSpace(input.Phone) ? null : input.Phone.Trim(),
                PasswordHash = sendLink ? string.Empty : Hasher.HashPassword(null!, password!),
                Role = "Supervisor",
                AssignedSite = assignedSite,
                Region = regionName,
                OrganizationId = orgId,
                MustChangePassword = !sendLink && (input.MustChangePassword ?? true)
            };
            _db.Users.Add(user);
            await _db.SaveChangesAsync();

            if (kind == "region" && region != null)
                _db.SupervisorRegions.Add(new SupervisorRegion { UserId = user.Id, RegionId = region.Id, AssignedAt = DateTime.UtcNow });
            else if (kind == "zone" && zone != null)
                _db.SupervisorZones.Add(new SupervisorZone { UserId = user.Id, ZoneId = zone.Id, AssignedAt = DateTime.UtcNow });
            else if (kind == "site" && site != null)
                site.SupervisorUserId = user.Id;
            else if (kind == "multi")
            {
                foreach (var r in multiRegions)
                    _db.SupervisorRegions.Add(new SupervisorRegion { UserId = user.Id, RegionId = r.Id, AssignedAt = DateTime.UtcNow });
                foreach (var z in multiZones)
                    _db.SupervisorZones.Add(new SupervisorZone { UserId = user.Id, ZoneId = z.Id, AssignedAt = DateTime.UtcNow });
                foreach (var x in multiSites)
                    x.SupervisorUserId = user.Id;
            }
            await _db.SaveChangesAsync();

            RememberUser(user, user.PhoneNumber ?? string.Empty, "Supervisor", assignedSite, regionName);
            await LogAuditAsync(actor, "Administration", "Supervisor Created",
                kind == "multi"
                    ? $"Supervisor {email} created heading {multiRegions.Count} region(s), {multiZones.Count} zone(s), {multiSites.Count} site(s)"
                    : $"Supervisor {email} created with {kind} scope");

            result.User = user;
            result.Email = email;
            result.Role = "Supervisor";
            result.SendSetPasswordLink = sendLink;
            result.SetPasswordKind = "supervisor";
            result.SetPasswordIntro = "Your nanosec supervisor account has been created. Click the button below to set your own password and sign in.";
            result.SuccessMessage = user.MustChangePassword || sendLink
                ? $"Supervisor {email} created. They must change the temporary password on first login at /supervisor/login."
                : $"Supervisor {email} created. They can sign in at /supervisor/login.";
            return result;
        }

        private async Task<UserProvisionResult> CreateClientAsync(
            int orgId, UserProvisionRequest input, UserProvisionOptions options, string actor, UserProvisionResult result)
        {
            var email = RequiredEmail(input.Email, out var emailError);
            if (emailError != null) result.Errors.Add(emailError);

            var siteIds = (input.SiteIds ?? new List<int>()).Where(id => id > 0).Distinct().ToList();
            if (siteIds.Count == 0 && options.ClientSitesRequired && !input.InviteClient)
                result.Errors.Add("Pick at least one site this client owns, or send a registration invitation instead.");

            if (input.InviteClient)
            {
                if (!options.AllowClientInvitation)
                    return Fail(result, "Invitations cannot be sent from this page.");
                if (!result.Succeeded) return result;
                if (email != null && await EmailTakenAsync(email))
                    return Fail(result, "An account for this email already exists.");

                var token = ClientOnboarding.NewToken();
                var senderEmail = string.IsNullOrWhiteSpace(input.SentByEmail) ? "ops@local" : input.SentByEmail.Trim();
                var preSite = siteIds.Count > 0 && await _db.Site.AnyAsync(s => s.Id == siteIds[0] && s.OrganizationId == orgId)
                    ? siteIds[0] : (int?)null;
                var invitation = new ClientInvitation
                {
                    Token = token,
                    InvitedEmail = email!,
                    SentByEmail = senderEmail,
                    CreatedAt = DateTime.UtcNow,
                    ExpiresAt = DateTime.UtcNow + ClientOnboarding.LinkLifetime,
                    IsUsed = false,
                    OrganizationId = orgId > 0 ? orgId : null,
                    SiteId = preSite,
                    DayGuardsRequired = GuardCoverage.Clamp(input.DayGuardsRequired),
                    NightGuardsRequired = GuardCoverage.Clamp(input.NightGuardsRequired)
                };
                _db.ClientInvitations.Add(invitation);
                await _db.SaveChangesAsync();
                await LogAuditAsync(actor, "Client", "Client Registration Link Generated",
                    $"Invitation for {email} issued from Create User by {senderEmail}");

                result.Invitation = invitation;
                result.Email = email;
                result.Role = "Client";
                result.ClientPortal = true;
                return result;
            }

            var (password, sendLink, credError) = ResolveStaffCredentials(input.TemporaryPassword);
            if (credError != null) result.Errors.Add(credError);
            if (!result.Succeeded) return result;

            if (await EmailTakenAsync(email!))
                return Fail(result, "An account for this email already exists.");

            var sites = siteIds.Count == 0
                ? new List<Site>()
                : await _db.Site.Where(s => siteIds.Contains(s.Id) && s.OrganizationId == orgId).ToListAsync();
            if (options.ClientSitesRequired && sites.Count == 0)
                return Fail(result, "Pick at least one site this client owns.");

            var assignedName = sites.Count > 0 ? sites[0].Name : string.Empty;
            var user = new User
            {
                Email = email,
                Username = string.IsNullOrWhiteSpace(input.Company) ? null : input.Company.Trim(),
                PhoneNumber = string.IsNullOrWhiteSpace(input.Phone) ? null : input.Phone.Trim(),
                PasswordHash = sendLink ? string.Empty : Hasher.HashPassword(null!, password!),
                Role = "Client",
                AssignedSite = assignedName,
                OrganizationId = orgId,
                MustChangePassword = !sendLink && (input.MustChangePassword ?? true)
            };
            _db.Users.Add(user);
            await _db.SaveChangesAsync();

            foreach (var site in sites)
            {
                site.ClientUserId = user.Id;
                if (input.DayGuardsRequired > 0) site.DayGuardsRequired = GuardCoverage.Clamp(input.DayGuardsRequired);
                if (input.NightGuardsRequired > 0) site.NightGuardsRequired = GuardCoverage.Clamp(input.NightGuardsRequired);
            }
            if (sites.Count > 0) await _db.SaveChangesAsync();

            var propertyIds = (input.PropertyIds ?? new()).Where(i => i > 0).Distinct().ToList();
            var properties = propertyIds.Count == 0
                ? new List<Property>()
                : await _db.Properties.Where(pr => propertyIds.Contains(pr.Id) && pr.OrganizationId == orgId).ToListAsync();
            foreach (var pr in properties) pr.ClientUserId = user.Id;
            if (properties.Count > 0) await _db.SaveChangesAsync();

            RememberUser(user, user.PhoneNumber ?? string.Empty, "Client", assignedName, "");
            await LogAuditAsync(actor, "Client", "Client Created",
                properties.Count > 0
                    ? $"Client {email} created and linked to {sites.Count} site(s) and {properties.Count} propert(ies)"
                    : $"Client {email} created and linked to {sites.Count} site(s)");

            result.User = user;
            result.Email = email;
            result.Role = "Client";
            result.SendSetPasswordLink = sendLink;
            result.ClientPortal = true;
            result.SuccessMessage = $"Client {email} created. They must change the temporary password on first login at /client/login.";
            return result;
        }

        private async Task<UserProvisionResult> CreateStaffRoleAsync(
            int orgId, UserProvisionRequest input, string role, string actor, UserProvisionResult result,
            string auditCategory, string auditAction, string auditDetailFmt, string successFmt,
            string setPasswordKind, string setPasswordIntro)
        {
            var name = (input.FullName ?? "").Trim();
            var email = RequiredEmail(input.Email, out var emailError);
            if (emailError != null) result.Errors.Add(emailError);
            var (password, sendLink, credError) = ResolveStaffCredentials(input.TemporaryPassword);
            if (credError != null) result.Errors.Add(credError);
            if (!result.Succeeded) return result;

            if (await EmailTakenAsync(email!))
                return Fail(result, "A user with this email already exists.");
            if (!string.IsNullOrEmpty(name) && await UsernameTakenAsync(name))
                return Fail(result, "A user with this username already exists.");

            var user = new User
            {
                Username = string.IsNullOrEmpty(name) ? null : name,
                Email = email,
                PhoneNumber = string.IsNullOrWhiteSpace(input.Phone) ? null : input.Phone.Trim(),
                PasswordHash = sendLink ? string.Empty : Hasher.HashPassword(null!, password!),
                Role = role,
                OrganizationId = orgId,
                MustChangePassword = !sendLink && (input.MustChangePassword ?? true)
            };
            _db.Users.Add(user);
            await _db.SaveChangesAsync();
            RememberUser(user, user.PhoneNumber ?? string.Empty, role, "", "");
            await LogAuditAsync(actor, auditCategory, auditAction, string.Format(auditDetailFmt, email));

            result.User = user;
            result.Email = email;
            result.Role = role;
            result.SendSetPasswordLink = sendLink;
            result.SetPasswordKind = setPasswordKind;
            result.SetPasswordIntro = setPasswordIntro;
            result.SuccessMessage = string.Format(successFmt, email);
            return result;
        }

        private static (string? Password, bool SendLink, string? Error) ResolveStaffCredentials(string? temporaryPassword)
        {
            var temp = temporaryPassword?.Trim() ?? "";
            if (temp.Length > 0)
            {
                var pwErr = PasswordPolicy.Validate(temp);
                return pwErr != null ? (null, false, pwErr) : (temp, false, null);
            }
            return (null, true, null);
        }

        private async Task<bool> EmailTakenAsync(string email)
        {
            var lower = email.Trim().ToLower();
            if (AccountController.Users.ContainsKey(lower)) return true;
            return await _db.Users.IgnoreQueryFilters().AnyAsync(u => u.Email != null && u.Email.ToLower() == lower);
        }

        private async Task<bool> UsernameTakenAsync(string username)
        {
            var lower = username.Trim().ToLower();
            if (AccountController.Users.ContainsKey(lower)) return true;
            return await _db.Users.IgnoreQueryFilters().AnyAsync(u => u.Username != null && u.Username.ToLower() == lower);
        }

        private async Task<bool> UsernameOrEmailTakenAsync(string username, string? email)
        {
            var uLower = username.Trim().ToLower();
            var eLower = email?.Trim().ToLower();
            if (AccountController.Users.ContainsKey(uLower)) return true;
            if (!string.IsNullOrEmpty(eLower) && AccountController.Users.ContainsKey(eLower)) return true;
            return await _db.Users.IgnoreQueryFilters().FirstOrDefaultAsync(u =>
                (u.Username != null && u.Username.ToLower() == uLower) ||
                (eLower != null && u.Email != null && u.Email.ToLower() == eLower)) != null;
        }

        private static string? RequiredEmail(string? raw, out string? error)
        {
            error = null;
            if (string.IsNullOrWhiteSpace(raw))
            {
                error = "Email is required.";
                return null;
            }
            var email = raw.Trim().ToLower();
            if (!new System.ComponentModel.DataAnnotations.EmailAddressAttribute().IsValid(email))
            {
                error = "Enter a valid email address.";
                return null;
            }
            return email;
        }

        private static string? OptionalEmail(string? raw)
        {
            if (string.IsNullOrWhiteSpace(raw)) return null;
            var email = raw.Trim().ToLower();
            if (!new System.ComponentModel.DataAnnotations.EmailAddressAttribute().IsValid(email))
                return "invalid:" + email;
            return email;
        }

        private async Task<string?> ValidateWorkIdAsync(int orgId, string? wid, int? excludeUserId)
        {
            if (string.IsNullOrEmpty(wid)) return "Work ID (guard number) is required.";
            if (wid.Length > 30 || !Regex.IsMatch(wid, "^[A-Za-z0-9_-]+$"))
                return "Work ID may only contain letters, numbers, '-' or '_' (max 30 characters).";
            var wl = wid.ToLower();
            var suffix = "." + wl;
            var taken = await _db.Users.AnyAsync(u => u.OrganizationId == orgId && (excludeUserId == null || u.Id != excludeUserId)
                && ((u.WorkId != null && u.WorkId.ToLower() == wl)
                    || (u.WorkId == null && u.Role == "Guard" && u.Username != null && u.Username.ToLower().EndsWith(suffix))));
            return taken ? $"Work ID {wid} is already used by another guard in your organisation." : null;
        }

        private static string? NormalizeGuardPhone(string? raw)
        {
            if (string.IsNullOrWhiteSpace(raw)) return null;
            var s = raw.Trim();
            if (s.Length > 0 && (s[0] == 'O' || s[0] == 'o'))
                s = '0' + s.Substring(1);
            var chars = new System.Text.StringBuilder();
            for (int i = 0; i < s.Length; i++)
            {
                char c = s[i];
                if (char.IsDigit(c)) chars.Append(c);
                else if (c == '+' && chars.Length == 0) chars.Append(c);
                else if (c == ' ' || c == '-' || c == '(' || c == ')') continue;
                else return null;
            }
            var normalized = chars.ToString();
            var digits = normalized.StartsWith("+") ? normalized.Substring(1) : normalized;
            if (digits.Length < 9 || digits.Length > 15) return null;
            return normalized;
        }

        private void RememberUser(User user, string phone, string role, string assignedSite, string region)
        {
            var orgId = user.OrganizationId ?? 0;
            if (!string.IsNullOrEmpty(user.Username))
            {
                var key = user.Username.ToLower();
                AccountController.Users[key] = (string.Empty, role, assignedSite, region);
                AccountController.UserOrganizations[key] = orgId;
            }
            if (!string.IsNullOrEmpty(user.Email))
            {
                var key = user.Email.ToLower();
                AccountController.Users[key] = (string.Empty, role, assignedSite, region);
                AccountController.UserOrganizations[key] = orgId;
            }
            if (role == "Guard" && !string.IsNullOrEmpty(user.Username))
            {
                AccountData.Guards[user.Username.ToLower()] = new AccountData.GuardCredential
                {
                    Username = user.Username,
                    PhoneNumber = phone,
                    Email = user.Email ?? string.Empty,
                    AssignedSite = assignedSite,
                    Region = region
                };
            }
        }

        private async Task LogAuditAsync(string actor, string category, string action, string detail, string status = "Success")
        {
            try
            {
                _db.AuditLogs.Add(new AuditLog
                {
                    Timestamp = DateTime.UtcNow,
                    Actor = string.IsNullOrWhiteSpace(actor) ? "user" : actor,
                    Category = category,
                    Action = action,
                    Detail = detail,
                    Status = status
                });
                await _db.SaveChangesAsync();
            }
            catch { }
        }
    }
}
