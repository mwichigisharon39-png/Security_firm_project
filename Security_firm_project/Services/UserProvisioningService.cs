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
        private readonly IUploadStorage _uploads;
        private static readonly PasswordHasher<User> Hasher = new();

        public UserProvisioningService(Security_firm_projectContext db, IUploadStorage uploads)
        {
            _db = db;
            _uploads = uploads;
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
                    "Admin account {0} created",
                    "Admin {0} created. They must change the temporary password on first login at /staff/login."),
                "Office" => await CreateStaffRoleAsync(organizationId, request, "Office", actor, result,
                    "Administration", "Office User Created",
                    "Office account {0} created",
                    "Office user {0} created. They must change the temporary password on first login at /staff/login. Access follows the Roles & permissions grid."),
                _ => Fail(result, "You are not allowed to create that role.")
            };
        }

        public async Task<string?> ScopePreviewTextAsync(int organizationId, string? kind, int? regionId, int? zoneId, int? propertyId)
        {
            kind = (kind ?? "region").Trim().ToLowerInvariant();
            if (kind == "none" || kind == "") return "No properties assigned yet. You can add scope later.";
            if (kind == "region" && regionId is int rid && rid > 0)
            {
                var region = await _db.Regions.AsNoTracking().FirstOrDefaultAsync(r => r.Id == rid && r.OrganizationId == organizationId);
                if (region == null) return null;
                var zoneCount = await _db.Zones.CountAsync(z => z.RegionId == rid && z.OrganizationId == organizationId);
                var propertyCount = await _db.Properties.CountAsync(s => s.OrganizationId == organizationId && s.Zone != null && s.Zone.RegionId == rid);
                return $"{zoneCount} zone(s) — {propertyCount} properties under {region.Name} are covered automatically.";
            }
            if (kind == "zone" && zoneId is int zid && zid > 0)
            {
                var zone = await _db.Zones.AsNoTracking().FirstOrDefaultAsync(z => z.Id == zid && z.OrganizationId == organizationId);
                if (zone == null) return null;
                var propertyCount = await _db.Properties.CountAsync(s => s.ZoneId == zid && s.OrganizationId == organizationId);
                return $"{propertyCount} properties in {zone.Name} are covered automatically.";
            }
            if (kind == "property" && propertyId is int sid && sid > 0)
            {
                var property = await _db.Properties.AsNoTracking().FirstOrDefaultAsync(s => s.Id == sid && s.OrganizationId == organizationId);
                if (property == null) return null;
                return $"This supervisor will head {property.Name} only.";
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
            else if (await PhoneNumbers.TakenAsync(_db, phoneNorm))
                result.Errors.Add("This phone number is already used by another user.");
            if (mail != null && mail.StartsWith("invalid:", StringComparison.Ordinal))
                result.Errors.Add("Enter a valid email address, or leave Email empty.");

            if (input.PropertyId.HasValue && input.PropertyId.Value > 0
                && options.PropertyAllowedAsync != null && !await options.PropertyAllowedAsync(input.PropertyId.Value))
                result.Errors.Add("You can only assign a guard to a property within your scope.");

            var password = input.Password;
            if (PasswordPolicy.IsSharedDefault(password)) password = null;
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

            string? assignedProperty = null;
            int? assignedPropertyId = null;
            var regionName = string.Empty;
            if (input.PropertyId.HasValue && input.PropertyId.Value > 0)
            {
                var property = await _db.Properties.Include(s => s.Zone).ThenInclude(z => z!.Region)
                    .FirstOrDefaultAsync(s => s.Id == input.PropertyId.Value && s.OrganizationId == orgId);
                if (property == null || !_db.IsInCurrentTenant(property))
                {
                    result.Errors.Add("Selected property does not exist.");
                    return result;
                }

                assignedProperty = property.Name;
                assignedPropertyId = property.Id;
                regionName = property.Zone?.Region?.Name ?? string.Empty;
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
                AssignedProperty = assignedProperty,
                AssignedPropertyId = assignedPropertyId,
                Region = string.IsNullOrWhiteSpace(regionName) ? null : regionName,
                WorkId = wid,
                OrganizationId = orgId,
                MustChangePassword = false
            };
            _db.Users.Add(newUser);
            await _db.SaveChangesAsync();

            RememberUser(newUser, phoneNorm!, "Guard", assignedProperty ?? string.Empty, regionName);
            var propertyNote = assignedProperty != null
                ? $"created for property {assignedProperty}"
                : "created with no property assigned yet";
            await LogAuditAsync(actor, "Administration", "Guard Created",
                $"Guard {uName} {propertyNote}");

            // Guard photos: optional registered photo taken on the create form. The guard is kept even if the photo can't be saved.
            var photoNote = "";
            if (input.GuardPhoto != null)
            {
                try
                {
                    await GuardProfilePhotos.ApplyAsync(_db, _uploads, newUser, input.GuardPhoto, actor, "at guard creation");
                    await _db.SaveChangesAsync();
                    photoNote = " Guard photo saved.";
                }
                catch (Exception)
                {
                    photoNote = " The guard photo could not be saved; add it from the guard's profile.";
                }
            }

            result.User = newUser;
            result.Email = email;
            result.Role = "Guard";
            var assignLater = assignedProperty == null
                ? " No property or property has been assigned yet; you can assign one later."
                : "";
            result.SuccessMessage = "Guard '" + uName + "' created successfully. Login: Username '" + uName + "' and Phone '" + phoneNorm + "'." + assignLater + photoNote;
            return result;
        }

        private async Task<UserProvisionResult> CreateSupervisorAsync(
            int orgId, UserProvisionRequest input, UserProvisionOptions options, string actor, UserProvisionResult result)
        {
            var name = (input.FullName ?? "").Trim();
            var email = RequiredEmail(input.Email, out var emailError);
            if (emailError != null) result.Errors.Add(emailError);

            var kind = (input.ScopeKind ?? (options.SupervisorScopeRequired ? "region" : "none")).Trim().ToLowerInvariant();
            if (kind is not ("region" or "zone" or "property" or "multi" or "none" or ""))
                kind = options.SupervisorScopeRequired ? "region" : "none";
            if (kind == "") kind = "none";

            int? regionId = kind == "region" ? input.ScopeRegionId : null;
            int? zoneId = kind == "zone" ? input.ScopeZoneId : null;
            int? propertyId = kind == "property" ? input.ScopePropertyId : null;
            if (kind == "region" && (regionId is null or <= 0))
                result.Errors.Add("Pick the region this supervisor heads.");
            if (kind == "zone" && (zoneId is null or <= 0))
                result.Errors.Add("Pick the zone this supervisor heads.");
            if (kind == "property" && (propertyId is null or <= 0))
                result.Errors.Add("Pick the property this supervisor heads.");
            if (kind == "none" && options.SupervisorScopeRequired)
                result.Errors.Add("Pick the region, zone or property this supervisor heads.");
            var multiRegionIds = (input.ScopeRegionIds ?? new()).Where(i => i > 0).Distinct().ToList();
            var multiZoneIds = (input.ScopeZoneIds ?? new()).Where(i => i > 0).Distinct().ToList();
            var multiPropertyIds = (input.ScopePropertyIds ?? new()).Where(i => i > 0).Distinct().ToList();
            if (kind == "multi" && options.SupervisorScopeRequired && multiRegionIds.Count + multiZoneIds.Count + multiPropertyIds.Count == 0)
                result.Errors.Add("Pick at least one region, zone or property this supervisor heads.");

            var (password, mustChange, credError) = ResolveStaffCredentials(input.TemporaryPassword, input.MustChangePassword ?? true);
            var pwGenerated = PasswordPolicy.WantsGenerated(input.TemporaryPassword);
            if (credError != null) result.Errors.Add(credError);
            if (!result.Succeeded) return result;

            if (await EmailTakenAsync(email!))
            {
                result.Errors.Add("A user with this email already exists.");
                return result;
            }
            var supPhone = PhoneNumbers.Normalize(input.Phone);
            if (!string.IsNullOrWhiteSpace(input.Phone) && supPhone == null)
            {
                result.Errors.Add("Enter a valid phone number (digits, optional +).");
                return result;
            }
            if (supPhone != null && await PhoneNumbers.TakenAsync(_db, supPhone))
            {
                result.Errors.Add("This phone number is already used by another user.");
                return result;
            }
            if (!string.IsNullOrEmpty(name) && await UsernameTakenAsync(name))
            {
                result.Errors.Add("A user with this username already exists.");
                return result;
            }

            string assignedProperty = string.Empty;
            int? supervisorPropertyId = null;
            string regionName = string.Empty;
            Region? region = null;
            Zone? zone = null;
            Property? property = null;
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
            else if (kind == "property")
            {
                property = await _db.Properties.Include(s => s.Zone).ThenInclude(z => z!.Region)
                    .FirstOrDefaultAsync(s => s.Id == propertyId && s.OrganizationId == orgId);
                if (property == null || !_db.IsInCurrentTenant(property))
                    return Fail(result, "Selected property does not exist.");
                assignedProperty = property.Name;
                supervisorPropertyId = property.Id;
                regionName = property.Zone?.Region?.Name ?? string.Empty;
            }
            List<Region> multiRegions = new();
            List<Zone> multiZones = new();
            List<Property> multiProperties = new();
            if (kind == "multi")
            {
                multiRegions = multiRegionIds.Count == 0 ? new() : await _db.Regions.Where(r => multiRegionIds.Contains(r.Id) && r.OrganizationId == orgId).ToListAsync();
                multiZones = multiZoneIds.Count == 0 ? new() : await _db.Zones.Include(z => z.Region).Where(z => multiZoneIds.Contains(z.Id) && z.OrganizationId == orgId).ToListAsync();
                multiProperties = multiPropertyIds.Count == 0 ? new() : await _db.Properties.Include(s => s.Zone).ThenInclude(z => z!.Region)
                    .Where(s => multiPropertyIds.Contains(s.Id) && s.OrganizationId == orgId).ToListAsync();
                if (multiRegions.Count != multiRegionIds.Count || multiZones.Count != multiZoneIds.Count || multiProperties.Count != multiPropertyIds.Count)
                    return Fail(result, "One of the selected regions, zones or properties does not exist.");
                if (multiProperties.Any(x => !_db.IsInCurrentTenant(x)))
                    return Fail(result, "Selected property does not exist.");
                assignedProperty = multiProperties.FirstOrDefault()?.Name ?? string.Empty;
                supervisorPropertyId = multiProperties.FirstOrDefault()?.Id;
                regionName = multiRegions.FirstOrDefault()?.Name
                    ?? multiZones.Select(z => z.Region?.Name).FirstOrDefault(n => !string.IsNullOrEmpty(n))
                    ?? multiProperties.Select(x => x.Zone?.Region?.Name).FirstOrDefault(n => !string.IsNullOrEmpty(n))
                    ?? string.Empty;
            }

            var user = new User
            {
                Username = string.IsNullOrEmpty(name) ? null : name,
                Email = email,
                PhoneNumber = supPhone,
                PasswordHash = Hasher.HashPassword(null!, password!),
                Role = "Supervisor",
                AssignedProperty = string.Empty,
                AssignedPropertyId = null,
                Region = regionName,
                OrganizationId = orgId,
                MustChangePassword = mustChange
            };
            _db.Users.Add(user);
            await _db.SaveChangesAsync();

            // NAN-47: zones and regions give only the ticked properties (no tick list confirmed = all of them), as property links.
            var ticked = input.ScopeZoneTicksConfirmed ? (input.ScopeZonePropertyIds ?? new List<int>()) : null;
            if (kind == "region" && region != null)
                await ZoneCoverage.ApplyTickedAsync(_db, user, null, new[] { region.Id }, ticked, actor);
            else if (kind == "zone" && zone != null)
                await ZoneCoverage.ApplyTickedAsync(_db, user, new[] { zone.Id }, null, ticked, actor);
            else if (kind == "property" && property != null)
                await AllocateSupervisorAsync(user, property, actor);
            else if (kind == "multi")
            {
                if (multiRegions.Count + multiZones.Count > 0)
                    await ZoneCoverage.ApplyTickedAsync(_db, user, multiZones.Select(z => z.Id), multiRegions.Select(r => r.Id), ticked, actor);
                foreach (var x in multiProperties)
                    await AllocateSupervisorAsync(user, x, actor);
            }
            await _db.SaveChangesAsync();

            RememberUser(user, user.PhoneNumber ?? string.Empty, "Supervisor", assignedProperty, regionName);
            await LogAuditAsync(actor, "Administration", "Supervisor Created",
                kind == "multi"
                    ? $"Supervisor {email} created heading {multiRegions.Count} region(s), {multiZones.Count} zone(s), {multiProperties.Count} properties"
                    : $"Supervisor {email} created with {kind} scope");

            result.User = user;
            result.Email = email;
            result.Role = "Supervisor";
            result.SuccessMessage = user.MustChangePassword
                ? $"Supervisor {email} created. They must change the temporary password on first login on their property's sign-in page."
                : $"Supervisor {email} created. They can sign in on their property's sign-in page.";
            if (pwGenerated) result.SuccessMessage += PasswordPolicy.ShownOnce(password!);
            return result;
        }

        private async Task<UserProvisionResult> CreateClientAsync(
            int orgId, UserProvisionRequest input, UserProvisionOptions options, string actor, UserProvisionResult result)
        {
            var email = RequiredEmail(input.Email, out var emailError);
            if (emailError != null) result.Errors.Add(emailError);

            var propertyIds = (input.PropertyIds ?? new List<int>()).Where(id => id > 0).Distinct().ToList();
            if (propertyIds.Count == 0 && options.ClientPropertiesRequired && !input.InviteClient)
                result.Errors.Add("Pick at least one property this client owns, or send a registration invitation instead.");

            if (input.InviteClient)
            {
                if (!options.AllowClientInvitation)
                    return Fail(result, "Invitations cannot be sent from this page.");
                if (!result.Succeeded) return result;
                if (email != null && await EmailTakenAsync(email))
                    return Fail(result, "An account for this email already exists.");

                var token = ClientOnboarding.NewToken();
                var senderEmail = string.IsNullOrWhiteSpace(input.SentByEmail) ? "ops@local" : input.SentByEmail.Trim();
                var preProperty = propertyIds.Count > 0 && await _db.Properties.AnyAsync(s => s.Id == propertyIds[0] && s.OrganizationId == orgId)
                    ? propertyIds[0] : (int?)null;
                var invitation = new ClientInvitation
                {
                    Token = token,
                    InvitedEmail = email!,
                    SentByEmail = senderEmail,
                    CreatedAt = DateTime.UtcNow,
                    ExpiresAt = DateTime.UtcNow + ClientOnboarding.LinkLifetime,
                    IsUsed = false,
                    OrganizationId = orgId > 0 ? orgId : null,
                    PropertyId = preProperty,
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

            var (password, mustChange, credError) = ResolveStaffCredentials(input.TemporaryPassword, input.MustChangePassword ?? true);
            var pwGenerated = PasswordPolicy.WantsGenerated(input.TemporaryPassword);
            if (credError != null) result.Errors.Add(credError);
            if (!result.Succeeded) return result;

            if (await EmailTakenAsync(email!))
                return Fail(result, "An account for this email already exists.");
            var (clientPhone, clientPhoneErr) = await PhoneNumbers.ValidateAsync(_db, input.Phone, null);
            if (clientPhoneErr != null) return Fail(result, clientPhoneErr);

            var properties = propertyIds.Count == 0
                ? new List<Property>()
                : await _db.Properties.Where(s => propertyIds.Contains(s.Id) && s.OrganizationId == orgId).ToListAsync();
            if (options.ClientPropertiesRequired && properties.Count == 0)
                return Fail(result, "Pick at least one property this client owns.");

            var assignedName = properties.Count > 0 ? properties[0].Name : string.Empty;
            var user = new User
            {
                Email = email,
                Username = string.IsNullOrWhiteSpace(input.Company) ? null : input.Company.Trim(),
                PhoneNumber = clientPhone,
                PasswordHash = Hasher.HashPassword(null!, password!),
                Role = "Client",
                AssignedProperty = assignedName,
                AssignedPropertyId = properties.Count > 0 ? properties[0].Id : (int?)null,
                OrganizationId = orgId,
                MustChangePassword = mustChange
            };
            _db.Users.Add(user);
            await _db.SaveChangesAsync();

            foreach (var property in properties)
            {
                property.ClientUserId = user.Id;
                if (input.DayGuardsRequired > 0) property.DayGuardsRequired = GuardCoverage.Clamp(input.DayGuardsRequired);
                if (input.NightGuardsRequired > 0) property.NightGuardsRequired = GuardCoverage.Clamp(input.NightGuardsRequired);
            }
            if (properties.Count > 0) await _db.SaveChangesAsync();

            RememberUser(user, user.PhoneNumber ?? string.Empty, "Client", assignedName, "");
            await LogAuditAsync(actor, "Client", "Client Created",
                properties.Count > 0
                    ? $"Client {email} created and linked to {properties.Count} property(ies)"
                    : $"Client {email} created and linked to {properties.Count} property(ies)");

            result.User = user;
            result.Email = email;
            result.Role = "Client";
            result.ClientPortal = true;
            result.SuccessMessage = user.MustChangePassword
                ? $"Client {email} created. They must change the temporary password on first login on their property's sign-in page."
                : $"Client {email} created. They can sign in on their property's sign-in page.";
            if (pwGenerated) result.SuccessMessage += PasswordPolicy.ShownOnce(password!);
            return result;
        }

        private async Task<UserProvisionResult> CreateStaffRoleAsync(
            int orgId, UserProvisionRequest input, string role, string actor, UserProvisionResult result,
            string auditCategory, string auditAction, string auditDetailFmt, string successFmt)
        {
            var name = (input.FullName ?? "").Trim();
            var email = RequiredEmail(input.Email, out var emailError);
            if (emailError != null) result.Errors.Add(emailError);
            var (password, mustChange, credError) = ResolveStaffCredentials(input.TemporaryPassword, input.MustChangePassword ?? true);
            var pwGenerated = PasswordPolicy.WantsGenerated(input.TemporaryPassword);
            if (credError != null) result.Errors.Add(credError);
            if (!result.Succeeded) return result;

            if (await EmailTakenAsync(email!))
                return Fail(result, "A user with this email already exists.");
            if (!string.IsNullOrEmpty(name) && await UsernameTakenAsync(name))
                return Fail(result, "A user with this username already exists.");
            var (staffPhone, staffPhoneErr) = await PhoneNumbers.ValidateAsync(_db, input.Phone, null);
            if (staffPhoneErr != null) return Fail(result, staffPhoneErr);

            var user = new User
            {
                Username = string.IsNullOrEmpty(name) ? null : name,
                Email = email,
                PhoneNumber = staffPhone,
                PasswordHash = Hasher.HashPassword(null!, password!),
                Role = role,
                OrganizationId = orgId,
                MustChangePassword = mustChange
            };
            _db.Users.Add(user);
            await _db.SaveChangesAsync();
            RememberUser(user, user.PhoneNumber ?? string.Empty, role, "", "");
            await LogAuditAsync(actor, auditCategory, auditAction, string.Format(auditDetailFmt, email));

            result.User = user;
            result.Email = email;
            result.Role = role;
            result.SuccessMessage = user.MustChangePassword
                ? string.Format(successFmt, email)
                : $"{role} {email} created. They can sign in at /staff/login.";
            if (pwGenerated) result.SuccessMessage += PasswordPolicy.ShownOnce(password!);
            return result;
        }

        private static (string? Password, bool MustChange, string? Error) ResolveStaffCredentials(string? temporaryPassword, bool mustChangeIfCustom)
        {
            var (password, mustChange, error) = PasswordPolicy.ResolveIssuedPassword(temporaryPassword, mustChangeIfCustom);
            return error != null ? (null, false, error) : (password, mustChange, null);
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

        private static string? NormalizeGuardPhone(string? raw) => PhoneNumbers.Normalize(raw);

        private void RememberUser(User user, string phone, string role, string assignedProperty, string region)
        {
            var orgId = user.OrganizationId ?? 0;
            if (!string.IsNullOrEmpty(user.Username))
            {
                var key = user.Username.ToLower();
                AccountController.Users[key] = (string.Empty, role, assignedProperty, region);
                AccountController.UserOrganizations[key] = orgId;
            }
            if (!string.IsNullOrEmpty(user.Email))
            {
                var key = user.Email.ToLower();
                AccountController.Users[key] = (string.Empty, role, assignedProperty, region);
                AccountController.UserOrganizations[key] = orgId;
            }
            if (role == "Guard" && !string.IsNullOrEmpty(user.Username))
            {
                AccountData.Guards[user.Username.ToLower()] = new AccountData.GuardCredential
                {
                    Username = user.Username,
                    PhoneNumber = phone,
                    Email = user.Email ?? string.Empty,
                    AssignedProperty = assignedProperty,
                    Region = region
                };
            }
        }

        /// <summary>A new supervisor ticked against a property is added as one of its supervisors; all supervisors are equal and nobody is replaced.</summary>
        private async Task AllocateSupervisorAsync(User user, Property property, string actor)
        {
            await SupervisorManagement.AllocateAsync(_db, user, property, actor);
        }

        private async Task LogAuditAsync(string actor, string category, string action, string detail, string status = "Success")
        {
            try
            {
                AuditTrail.Add(_db, category, action, actor, detail, status);
                await _db.SaveChangesAsync();
            }
            catch { }
        }
    }
}
