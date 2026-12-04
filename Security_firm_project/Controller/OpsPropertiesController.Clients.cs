using System.ComponentModel.DataAnnotations;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Security_firm_project.Models;
using Security_firm_project.Services;

namespace Security_firm_project.Controllers
{
    /// <summary>
    /// NAN-28 step 2 of the Add property wizard (and "+ Add client" on the list): who the property's client is.
    /// The client IS the property's contact person: a Client user linked through Property.ClientUserId, whose
    /// name / phone / email are copied into Property.ContactName / ContactPhone / ContactEmail so older pages keep working.
    /// </summary>
    public class OpsClientPart
    {
        /// <summary>"existing", "new" or "none" (Client: not set).</summary>
        public string? ClientMode { get; set; }
        public int? ExistingClientId { get; set; }
        public string? NewClientName { get; set; }
        public string? NewClientPhone { get; set; }
        public string? NewClientPhone2 { get; set; }
        public string? NewClientEmail { get; set; }
        /// <summary>"link" (default: email a set-password link), "invite" (registration invite) or "none" (account switched off).</summary>
        public string? NewClientAccess { get; set; }
    }

    public class OpsClientEditInput
    {
        public string? Name { get; set; }
        public string? Phone { get; set; }
        public string? Phone2 { get; set; }
        public string? Email { get; set; }
    }

    public partial class OpsPropertiesController
    {
        private sealed class ClientOutcome
        {
            public string Mode { get; set; } = "none";
            public string Access { get; set; } = "";
            public User? User { get; set; }
            public ClientInvitation? Invitation { get; set; }
            public string? Email { get; set; }
            public string? Name { get; set; }
        }

        private static string? Cut(string? v, int max)
        {
            if (string.IsNullOrWhiteSpace(v)) return null;
            v = v.Trim();
            return v.Length > max ? v[..max] : v;
        }

        /// <summary>The client is the contact person: copy their name, phone and email onto the property.</summary>
        internal static void CopyContact(User u, Property p)
        {
            p.ContactName = Cut(Label(u), 150);
            p.ContactPhone = Cut(u.PhoneNumber, 30);
            p.ContactEmail = Cut(u.Email, 150);
        }

        private async Task SyncContactFromClientAsync(Property p)
        {
            if (p.ClientUserId is not int id || id <= 0) return;
            var orgId = OrgId;
            var u = await _db.Users.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id && x.OrganizationId == orgId && x.Role == "Client");
            if (u != null) CopyContact(u, p);
        }

        private async Task<bool> EmailInUseAsync(string email, int? exceptUserId = null)
        {
            var lower = email.Trim().ToLower();
            if (exceptUserId == null && AccountController.Users.ContainsKey(lower)) return true;
            return await _db.Users.IgnoreQueryFilters().AnyAsync(u => u.Email != null && u.Email.ToLower() == lower && u.Id != (exceptUserId ?? 0));
        }

        private async Task<bool> NameInUseAsync(string name, int? exceptUserId = null)
        {
            var lower = name.Trim().ToLower();
            return await _db.Users.IgnoreQueryFilters().AnyAsync(u => u.Username != null && u.Username.ToLower() == lower && u.Id != (exceptUserId ?? 0));
        }

        private async Task<List<string>> ValidateClientPartAsync(OpsClientPart c)
        {
            var errors = new List<string>();
            var mode = (c.ClientMode ?? "none").Trim().ToLowerInvariant();
            if (mode == "existing")
            {
                if (c.ExistingClientId is not > 0 || !await IsOrgUserInRoleAsync(c.ExistingClientId.Value, "Client"))
                    errors.Add("Pick a client from the list.");
            }
            else if (mode == "new")
            {
                var name = c.NewClientName?.Trim() ?? "";
                var phone = c.NewClientPhone?.Trim() ?? "";
                var phone2 = c.NewClientPhone2?.Trim() ?? "";
                var email = c.NewClientEmail?.Trim() ?? "";
                var access = (c.NewClientAccess ?? "link").Trim().ToLowerInvariant();
                if (name.Length == 0) errors.Add("Enter the client's full name.");
                else if (name.Length > 150) errors.Add("The client's name is too long (150 characters at most).");
                else if (access != "invite" && await NameInUseAsync(name)) errors.Add($"There is already a user called '{name}'. Add something to tell them apart (for example a surname or the property).");
                var (_, pErr) = await PhoneNumbers.ValidateAsync(_db, phone, null, required: true, label: "Phone");
                if (pErr != null) errors.Add(pErr);
                var (_, p2Err) = await PhoneNumbers.ValidateAsync(_db, phone2, null, label: "Another contact number", sameAs: phone);
                if (p2Err != null) errors.Add(p2Err);
                if (email.Length == 0) errors.Add("Enter the client's email. They sign in with it.");
                else if (email.Length > 150 || !new EmailAddressAttribute().IsValid(email)) errors.Add("Enter a valid email address.");
                else if (await EmailInUseAsync(email)) errors.Add("An account with this email already exists. Pick that client from the list instead.");
                if (access is not ("link" or "invite" or "none")) errors.Add("Choose how the client gets access.");
            }
            else if (mode != "none" && mode != "")
                errors.Add("Choose a client, create a new one, or leave the client for later.");
            return errors;
        }

        /// <summary>Links the client part to a saved property. Throws <see cref="InvalidOperationException"/> with a user message when provisioning fails.</summary>
        private async Task<ClientOutcome> ApplyClientPartAsync(Property p, OpsClientPart c)
        {
            var mode = (c.ClientMode ?? "none").Trim().ToLowerInvariant();
            var outcome = new ClientOutcome { Mode = mode };
            if (mode == "existing")
            {
                var u = await _db.Users.FirstAsync(x => x.Id == c.ExistingClientId!.Value && x.OrganizationId == OrgId && x.Role == "Client");
                p.ClientUserId = u.Id;
                CopyContact(u, p);
                if (u.AssignedPropertyId == null) { u.AssignedPropertyId = p.Id; u.AssignedProperty = p.Name; }
                await _db.SaveChangesAsync();
                outcome.User = u; outcome.Name = Label(u); outcome.Email = u.Email;
                return outcome;
            }
            if (mode != "new") return outcome;

            var access = (c.NewClientAccess ?? "link").Trim().ToLowerInvariant();
            outcome.Access = access;
            var req = new UserProvisionRequest
            {
                Role = "Client",
                Email = c.NewClientEmail!.Trim().ToLowerInvariant(),
                Phone = c.NewClientPhone!.Trim(),
                Company = c.NewClientName!.Trim(),
                FullName = c.NewClientName!.Trim(),
                PropertyIds = new List<int> { p.Id },
                InviteClient = access == "invite",
                DayGuardsRequired = p.DayGuardsRequired,
                NightGuardsRequired = p.NightGuardsRequired,
                SentByEmail = Actor
            };
            var options = new UserProvisionOptions
            {
                AllowedRoles = new[] { "Client" },
                SupervisorScopeRequired = false,
                ClientPropertiesRequired = false,
                AllowClientInvitation = true
            };
            var result = await _provisioning.CreateAsync(OrgId, req, options, Actor);
            if (!result.Succeeded) throw new InvalidOperationException(string.Join(" ", result.Errors));
            outcome.Email = req.Email; outcome.Name = req.Company;
            if (access == "invite")
            {
                // No account until the client registers; the property shows them as its contact meanwhile.
                outcome.Invitation = result.Invitation;
                p.ContactName = Cut(req.Company, 150);
                p.ContactPhone = Cut(req.Phone, 30);
                p.ContactEmail = Cut(req.Email, 150);
                await _db.SaveChangesAsync();
                return outcome;
            }
            var user = await _db.Users.FirstAsync(x => x.Id == result.User!.Id);
            user.SecondaryPhoneNumber = PhoneNumbers.Normalize(c.NewClientPhone2);
            if (access == "none") user.IsDisabled = true;
            p.ClientUserId = user.Id;
            CopyContact(user, p);
            await _db.SaveChangesAsync();
            outcome.User = user;
            return outcome;
        }

        /// <summary>After the save: email the set-password link or invitation. Returns the link only when it could not be emailed.</summary>
        private async Task<(string? Link, bool Emailed, string Message)> SendClientAccessAsync(ClientOutcome o)
        {
            if (o.Mode != "new") return (null, false, "");
            var orgName = OpsAccess.OrgName(User);
            if (o.Access == "invite" && o.Invitation != null && o.Email != null)
            {
                var link = Url.Action("Register", "Client", new { token = o.Invitation.Token }, Request.Scheme)!;
                var html = ClientOnboarding.BuildEmail($"{orgName} invited you",
                    $"{orgName} has invited you to the client portal. Click the button below to enter your details, confirm how many guards you want on site, and set your own password.",
                    "Complete your registration", link, o.Invitation.ExpiresAt, orgName);
                var sent = await TrySendAsync(o.Email, $"{orgName}: your client invitation", html);
                return (sent ? null : link, sent, sent ? $"Invitation emailed to {o.Email}." : "Email isn't set up, so send the client this registration link yourself.");
            }
            if (o.Access == "link" && o.Email != null)
            {
                var (link, expires) = await IssueClientLinkAsync(o.Email);
                var html = ClientOnboarding.BuildEmail("Set your password",
                    "Your client account has been created. Click the button below to set your own password and sign in.", "Set your password", link, expires);
                var sent = await TrySendAsync(o.Email, "Set your password", html);
                return (sent ? null : link, sent, sent ? $"A set-password link was emailed to {o.Email}." : "Email isn't set up, so send the client this set-password link yourself.");
            }
            if (o.Access == "none") return (null, false, "The client's account is switched off. Give them access later from the client pop-up.");
            return (null, false, "");
        }

        private async Task<(string Link, DateTime Expires)> IssueClientLinkAsync(string email)
        {
            var tok = await ClientOnboarding.IssueSetPasswordTokenAsync(_db, email);
            return (Url.Action("SetPassword", "Client", new { token = tok.Token }, Request.Scheme)!, tok.ExpiresAt);
        }

        private async Task<bool> TrySendAsync(string to, string subject, string html)
        {
            if (!_emailSender.IsConfigured) return false;
            try { await _emailSender.SendAsync(to, subject, html); return true; }
            catch (Exception ex) { _logger.LogWarning(ex, "Failed to send client email to {Recipient}", to); return false; }
        }

        private JsonResult Fail(IEnumerable<string> errors) => Json(new { ok = false, errors = errors.Distinct().ToList() });

        private List<string> ModelErrors() =>
            ModelState.Values.SelectMany(v => v.Errors).Select(e => string.IsNullOrWhiteSpace(e.ErrorMessage) ? "Check the highlighted values." : e.ErrorMessage).ToList();

        // ---- wizard data for the list page ------------------------------------------------------

        private async Task FillAddPropertyWizardAsync()
        {
            var orgId = OrgId;
            var types = await OrgTypesAsync();
            var subs = (await OrgSubTypesAsync()).Where(s => s.IsActive).ToList();
            var defType = types.FirstOrDefault(t => t.Name == "Residential") ?? types.FirstOrDefault();
            var defSub = defType == null ? null : (subs.FirstOrDefault(s => s.PropertyTypeId == defType.Id && s.Name == GeneralSubType) ?? subs.FirstOrDefault(s => s.PropertyTypeId == defType.Id));
            var regions = await _db.Regions.AsNoTracking().Where(r => r.OrganizationId == orgId && r.IsActive).OrderBy(r => r.Name).ToListAsync();
            var allZones = await _db.Zones.AsNoTracking().Where(z => z.OrganizationId == orgId && z.RegionId != null).ToListAsync();
            var zones = allZones.Where(z => z.ParentZoneId == null).OrderBy(z => z.Name).ToList();
            var clusters = allZones.Where(z => z.ParentZoneId != null).OrderBy(z => z.Name).ToList();
            var props = await _db.Properties.AsNoTracking().Include(p => p.Zone).Include(p => p.Region).Where(p => p.OrganizationId == orgId).OrderBy(p => p.Name).ToListAsync();
            var clients = await _db.Users.AsNoTracking().Where(u => u.OrganizationId == orgId && u.Role == "Client").ToListAsync();
            var located = props.FirstOrDefault(p => Math.Abs(p.Latitude) > 0.000001 || Math.Abs(p.Longitude) > 0.000001);
            var data = new
            {
                types = types.Select(t => new { id = t.Id, name = t.Name }),
                subTypes = subs.Select(s => new { id = s.Id, typeId = s.PropertyTypeId, name = s.Name }),
                defaultTypeId = defType?.Id,
                defaultSubTypeId = defSub?.Id,
                regions = regions.Select(r => new { id = r.Id, name = r.Name }),
                zones = zones.Select(z => new { id = z.Id, regionId = z.RegionId, name = z.Name }),
                clusters = clusters.Select(c => new { id = c.Id, zoneId = c.ParentZoneId, regionId = c.RegionId, name = c.Name }),
                emailConfigured = _emailSender.IsConfigured,
                mapCenter = located != null ? new[] { located.Latitude, located.Longitude } : new[] { -1.2864, 36.8172 },
                clients = clients.Select(u => ClientCard(u, props)).OrderBy(c => c.name, StringComparer.OrdinalIgnoreCase)
            };
            ViewBag.AddWizardJson = JsonSerializer.Serialize(data);
        }

        private sealed record ClientCardProp(int id, string name, string? area, int day, int night, bool geo, bool active);
        private sealed record ClientCardVm(int id, string name, string? email, string? phone, string? phone2, bool disabled, bool locked, bool mustChange, List<ClientCardProp> properties);

        private static ClientCardVm ClientCard(User u, List<Property> props) => new(
            u.Id, Label(u), u.Email, u.PhoneNumber, u.SecondaryPhoneNumber, u.IsDisabled, UserAuthService.IsLockedOut(u), u.MustChangePassword,
            props.Where(p => p.ClientUserId == u.Id).Select(p => new ClientCardProp(p.Id, p.Name,
                p.Zone != null ? (p.Region != null ? $"{p.Zone.Name}, {p.Region.Name}" : p.Zone.Name) : p.Region?.Name,
                p.DayGuardsRequired, p.NightGuardsRequired, Math.Abs(p.Latitude) > 0.000001 || Math.Abs(p.Longitude) > 0.000001, p.IsActive)).ToList());

        // ---- actions ----------------------------------------------------------------------------

        /// <summary>NAN-28 Add property wizard: creates the property (step 1) and its client (step 2) in one save after the confirm step.</summary>
        [HttpPost("Properties/Add")]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Add(OpsPropertyInput input, OpsClientPart client)
        {
            if (!CanMapSite) return Fail(new[] { "Only an operations admin can add properties." });
            await EnsureDefaultTypesAsync();
            if (input.PropertyTypeId is not > 0 || input.PropertySubTypeId is not > 0)
            {
                var (t, st) = await PropertyDefaults.EnsureTypeAsync(_db, OrgId);
                input.PropertyTypeId = t; input.PropertySubTypeId = st;
                ModelState.Remove(nameof(input.PropertyTypeId));
                ModelState.Remove(nameof(input.PropertySubTypeId));
            }
            input.ClientUserId = null; input.ContactName = null; input.ContactPhone = null; input.ContactEmail = null;
            input.IsActive = true;
            await ValidatePropertyAsync(input);
            var errors = ModelState.IsValid ? new List<string>() : ModelErrors();
            errors.AddRange(await ValidateClientPartAsync(client));
            if (errors.Count > 0) return Fail(errors);

            Property p;
            ClientOutcome outcome;
            await using (var tx = await _db.Database.BeginTransactionAsync())
            {
                try
                {
                    p = new Property { OrganizationId = OrgId, CreatedAt = DateTime.UtcNow };
                    Apply(input, p);
                    var createdAreas = ApplyArea(input, p);
                    p.IsLoginEnabled = true;   // every new property gets its own sign-in page; Ops can switch it off later
                    _db.Properties.Add(p);
                    await _db.SaveChangesAsync();
                    foreach (var z in createdAreas) await LogNewZoneAsync(z, p);
                    await PropertyPortal.EnsureSlugAsync(_db, p);
                    outcome = await ApplyClientPartAsync(p, client);
                    var geo = Math.Abs(p.Latitude) > 0.000001 || Math.Abs(p.Longitude) > 0.000001 ? $"geofence {p.GeofenceRadiusMeters:0} m + {p.GeofenceBufferMeters:0} m" : "geofence not set";
                    var who = outcome.Mode == "none" ? "client not set" : $"client {outcome.Name} ({(outcome.Mode == "new" ? "new, access: " + outcome.Access : "existing")})";
                    await OpsSupport.LogAuditAsync(_db, Actor, "Property", "Property created", $"New property: {p.Name} (ID {p.Id}) from the Add property wizard; {geo}; {who}", organizationId: p.OrganizationId, propertyId: p.Id);
                    await tx.CommitAsync();
                }
                catch (InvalidOperationException ex)
                {
                    await tx.RollbackAsync();
                    _db.ChangeTracker.Clear();
                    return Fail(new[] { ex.Message });
                }
            }
            var (link, emailed, msg) = await SendClientAccessAsync(outcome);
            TempData["Success"] = $"Property '{p.Name}' created." + (outcome.Mode == "none" ? " Client: not set yet." : $" Client: {outcome.Name}.");
            return Json(new { ok = true, id = p.Id, name = p.Name, client = outcome.Name, message = msg, link, emailed });
        }

        /// <summary>"+ Add client" on the list: set (or change) the client of an existing property.</summary>
        [HttpPost("Properties/{id:int}/Client")]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> SetClient(int id, OpsClientPart client)
        {
            var p = await LoadPropertyAsync(id);
            if (p == null || p.OrganizationId != OrgId) return Fail(new[] { "Property not found." });
            var mode = (client.ClientMode ?? "").Trim().ToLowerInvariant();
            if (mode != "existing" && mode != "new") return Fail(new[] { "Pick a client or create a new one." });
            var errors = await ValidateClientPartAsync(client);
            if (errors.Count > 0) return Fail(errors);
            ClientOutcome outcome;
            await using (var tx = await _db.Database.BeginTransactionAsync())
            {
                try
                {
                    outcome = await ApplyClientPartAsync(p, client);
                    await OpsSupport.LogAuditAsync(_db, Actor, "Property", "Property client set", $"{p.Name} (ID {p.Id}): client {outcome.Name} ({(outcome.Mode == "new" ? "new, access: " + outcome.Access : "existing")})", organizationId: p.OrganizationId, propertyId: p.Id);
                    await tx.CommitAsync();
                }
                catch (InvalidOperationException ex)
                {
                    await tx.RollbackAsync();
                    _db.ChangeTracker.Clear();
                    return Fail(new[] { ex.Message });
                }
            }
            var (link, emailed, msg) = await SendClientAccessAsync(outcome);
            TempData["Success"] = $"{outcome.Name} is now the client of {p.Name}.";
            return Json(new { ok = true, id = p.Id, name = p.Name, client = outcome.Name, message = msg, link, emailed });
        }

        private Task<User?> LoadOrgClientAsync(int userId)
        {
            var orgId = OrgId;
            return _db.Users.FirstOrDefaultAsync(u => u.Id == userId && u.OrganizationId == orgId && u.Role == "Client");
        }

        /// <summary>Client pop-up "Edit": the client's name, phone, other number and email; copied to every property they are the client of.</summary>
        [HttpPost("Properties/Clients/{userId:int}/Edit")]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> EditClient(int userId, OpsClientEditInput e)
        {
            var u = await LoadOrgClientAsync(userId);
            if (u == null) return Fail(new[] { "Client not found." });
            var name = e.Name?.Trim() ?? ""; var phone = e.Phone?.Trim() ?? ""; var phone2 = e.Phone2?.Trim() ?? ""; var email = e.Email?.Trim().ToLowerInvariant() ?? "";
            var errors = new List<string>();
            if (name.Length == 0 || name.Length > 150) errors.Add("Enter the client's full name (150 characters at most).");
            else if (await NameInUseAsync(name, u.Id)) errors.Add($"There is already a user called '{name}'.");
            var (phoneNorm, pErr) = await PhoneNumbers.ValidateAsync(_db, phone, u.Id, required: true, label: "Phone");
            if (pErr != null) errors.Add(pErr);
            var (phone2Norm, p2Err) = await PhoneNumbers.ValidateAsync(_db, phone2, u.Id, label: "Another contact number", sameAs: phone);
            if (p2Err != null) errors.Add(p2Err);
            if (email.Length == 0 || email.Length > 150 || !new EmailAddressAttribute().IsValid(email)) errors.Add("Enter a valid email address.");
            else if (await EmailInUseAsync(email, u.Id)) errors.Add("Another account already uses this email.");
            if (errors.Count > 0) return Fail(errors);

            var oldKeys = new[] { u.Username, u.Email }.Where(k => !string.IsNullOrWhiteSpace(k)).Select(k => k!.ToLower()).ToList();
            u.Username = name; u.Email = email; u.PhoneNumber = phoneNorm; u.SecondaryPhoneNumber = phone2Norm;
            var props = await _db.Properties.Where(p => p.OrganizationId == OrgId && p.ClientUserId == u.Id).ToListAsync();
            foreach (var p in props) CopyContact(u, p);
            await _db.SaveChangesAsync();
            // keep the in-memory sign-in lookup in step with the new name / email
            foreach (var k in oldKeys) { AccountController.Users.Remove(k); AccountController.UserOrganizations.Remove(k); }
            foreach (var k in new[] { name.ToLower(), email })
            {
                AccountController.Users[k] = (string.Empty, "Client", u.AssignedProperty ?? string.Empty, u.Region ?? string.Empty);
                AccountController.UserOrganizations[k] = u.OrganizationId ?? 0;
            }
            await OpsSupport.LogAuditAsync(_db, Actor, "Client", "Client Updated", $"Client ID {u.Id} name/phone/email updated from the properties page; {props.Count} property contact(s) updated", organizationId: OrgId);
            return Json(new { ok = true });
        }

        /// <summary>Client pop-up "Send reset link": a client-portal set-password link (emailed when email is set up, otherwise returned to show).</summary>
        [HttpPost("Properties/Clients/{userId:int}/SendLink")]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> SendClientLink(int userId)
        {
            var u = await LoadOrgClientAsync(userId);
            if (u == null || string.IsNullOrWhiteSpace(u.Email)) return Fail(new[] { "This client has no email to send a link to." });
            var (link, expires) = await IssueClientLinkAsync(u.Email);
            var html = ClientOnboarding.BuildEmail("Set your password", "Click the button below to set a new password for the client portal.", "Set your password", link, expires);
            var sent = await TrySendAsync(u.Email, "Set your password", html);
            await OpsSupport.LogAuditAsync(_db, Actor, "Client", "Client Set-Password Link", $"Set-password link issued for client ID {u.Id} ({(sent ? "emailed" : "shown to the operations admin")})", organizationId: OrgId);
            return Json(new { ok = true, emailed = sent, link = sent ? null : link, message = sent ? $"A set-password link was emailed to {u.Email}." : "Email isn't set up, so send the client this link yourself." });
        }

        /// <summary>Client pop-up "Disable / Enable" sign-in.</summary>
        [HttpPost("Properties/Clients/{userId:int}/Access")]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> SetClientAccess(int userId, bool disable)
        {
            var u = await LoadOrgClientAsync(userId);
            if (u == null) return Fail(new[] { "Client not found." });
            if (u.IsDisabled != disable)
            {
                u.IsDisabled = disable;
                AuditTrail.Add(_db, AuditTrail.Security, disable ? "User Disabled" : "User Enabled", Actor,
                    $"Client {Label(u)} {(disable ? "disabled: cannot sign in" : "enabled: can sign in again")} | By: Operations Admin (properties page)", "Success", OrgId);
                await _db.SaveChangesAsync();
            }
            return Json(new { ok = true, disabled = u.IsDisabled });
        }
    }
}
