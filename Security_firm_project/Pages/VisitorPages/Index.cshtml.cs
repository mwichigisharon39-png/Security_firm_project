using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.AspNetCore.Mvc.Rendering;
using Microsoft.EntityFrameworkCore;
using Security_firm_project.Data;
using Security_firm_project.Models;
using Security_firm_project.Services;
using System.Security.Claims;

namespace Security_firm_project.Pages.VisitorPages
{
    /// <summary>
    /// Guard (and supervisor) visitor log. Visitor credentials are captured here only;
    /// admins view them read-only under /Admin/Visitors.
    /// Scope: a guard sees only their assigned property (or all of their org's properties if none assigned);
    /// a supervisor sees their org's properties. Enforced server-side on every handler.
    /// </summary>
    [Authorize(Roles = "Guard,Supervisor")]
    public class IndexModel : PageModel
    {
        private readonly Security_firm_projectContext _context;
        private readonly IUploadStorage _uploads;
        private readonly IEmailSender _email;
        private readonly ILogger<IndexModel> _logger;
        private readonly ITimeLimitedDataProtector _notifyProtector;

        /// <summary>How long a "host emailed" proof stays valid for logging the visitor.</summary>
        private static readonly TimeSpan NotifyTokenLifetime = TimeSpan.FromMinutes(30);

        /// <summary>Nonces of notify tokens already used to log a visit (single use). In-memory: a restart
        /// forgets them, but the 30-minute token lifetime still bounds any replay.</summary>
        private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, DateTime> UsedNotifyNonces = new();

        public IndexModel(Security_firm_projectContext context, IUploadStorage uploads, IEmailSender email, ILogger<IndexModel> logger,
            IDataProtectionProvider dataProtection)
        {
            _context = context;
            _uploads = uploads;
            _email = email;
            _logger = logger;
            _notifyProtector = dataProtection.CreateProtector("VisitorHostNotify.v1").ToTimeLimitedDataProtector();
        }

        /// <summary>Protected proof (issued by OnPostSendHostEmailAsync) that the host was emailed for these details.</summary>
        [BindProperty] public string? NotifyToken { get; set; }

        /// <summary>Active staff-directory hosts the guard may pick (serialised to the page for the linked dropdowns).</summary>
        public record HostOption(int Id, string Name, string Position, string? Office, int? PropertyId, int? ZoneId, bool HasEmail);
        /// <summary>Property id -> zone id (null = standalone) for the caller's properties, so the page can apply the zone rule.</summary>
        public Dictionary<int, int?> PropertyZones { get; set; } = new();
        public List<HostOption> Hosts { get; set; } = new();
        public bool EmailConfigured => _email.IsConfigured;

        public class VisitorInput
        {
            [Required(ErrorMessage = "Full name is required.")]
            [StringLength(120, MinimumLength = 2, ErrorMessage = "Full name must be 2-120 characters.")]
            public string VisitorName { get; set; } = string.Empty;

            [Required(ErrorMessage = "ID / passport number is required.")]
            [StringLength(60, MinimumLength = 3, ErrorMessage = "ID / passport number must be 3-60 characters.")]
            public string IdNumber { get; set; } = string.Empty;

            [Required(ErrorMessage = "Phone is required.")]
            [StringLength(30, ErrorMessage = "Phone must be at most 30 characters.")]
            [RegularExpression(@"^\+?[0-9 ()\-]{7,30}$", ErrorMessage = "Enter a valid phone number.")]
            public string Phone { get; set; } = string.Empty;

            [StringLength(120, ErrorMessage = "Company must be at most 120 characters.")]
            public string? Company { get; set; }

            [Required(ErrorMessage = "Purpose of visit is required.")]
            [StringLength(300, ErrorMessage = "Purpose must be at most 300 characters.")]
            public string Purpose { get; set; } = string.Empty;

            /// <summary>Staff directory host id; null when "Other" (manual entry) is used.</summary>
            public int? HostStaffId { get; set; }

            // Manual ("Other") host entry. Required only when no directory host is selected (checked in OnPostAddAsync).
            [StringLength(120, ErrorMessage = "Host must be at most 120 characters.")]
            public string? HostName { get; set; }

            [StringLength(100, ErrorMessage = "Host position must be at most 100 characters.")]
            public string? HostPosition { get; set; }

            [StringLength(200, ErrorMessage = "Host office must be at most 200 characters.")]
            public string? HostOffice { get; set; }

            /// <summary>Host email for this visit: required for "Other" hosts and for directory hosts with no email on file.</summary>
            [StringLength(256, ErrorMessage = "Host email must be at most 256 characters.")]
            public string? HostEmail { get; set; }

            [Required(ErrorMessage = "Property is required.")]
            [Range(1, int.MaxValue, ErrorMessage = "Select a property.")]
            public int? PropertyId { get; set; }

            [StringLength(20, ErrorMessage = "Vehicle reg must be at most 20 characters.")]
            public string? VehicleReg { get; set; }

            public DateTime? TimeIn { get; set; }

            [StringLength(500, ErrorMessage = "Notes must be at most 500 characters.")]
            public string? Notes { get; set; }
        }

        [BindProperty] public VisitorInput NewEntry { get; set; } = new();
        [BindProperty] public IFormFile? Photo { get; set; }

        /// <summary>Camera capture fallback (data URL / base64 JPEG) when the browser can't put the Blob into the Photo input.</summary>
        [BindProperty] public string? PhotoBase64 { get; set; }

        public const int MaxPhotoBytes = 2 * 1024 * 1024;

        /// <summary>Optional 'Upload existing photo' (gallery/file picker). Normally the browser compresses it into Photo/PhotoBase64 and clears this; it is only posted raw when that fails.</summary>
        [BindProperty] public IFormFile? PhotoUpload { get; set; }
        public const int MaxUploadBytes = 10 * 1024 * 1024;

        /// <summary>Extension from real image bytes (JPEG/PNG/WebP), else null.</summary>
        private static string? SniffImage(byte[] b)
        {
            if (b.Length > 3 && b[0] == 0xFF && b[1] == 0xD8 && b[2] == 0xFF) return ".jpg";
            if (b.Length > 8 && b[0] == 0x89 && b[1] == 0x50 && b[2] == 0x4E && b[3] == 0x47) return ".png";
            if (b.Length > 12 && b[0] == 0x52 && b[1] == 0x49 && b[2] == 0x46 && b[3] == 0x46 && b[8] == 0x57 && b[9] == 0x45 && b[10] == 0x42 && b[11] == 0x50) return ".webp";
            return null;
        }

        public SelectList PropertyList { get; set; } = default!;
        public List<Visitor> Entries { get; set; } = new();

        [BindProperty(SupportsGet = true)] public DateTime? FilterFrom { get; set; }
        [BindProperty(SupportsGet = true)] public DateTime? FilterTo { get; set; }
        [BindProperty(SupportsGet = true)] public string? Search { get; set; }

        [TempData] public string StatusMessage { get; set; } = string.Empty;
        [TempData] public bool IsSuccess { get; set; }

        private List<int> _allowedPropertyIds = new();

        /// <summary>Guards only: the property they log visitors for (open check-in property, else assigned property). Null = none.</summary>
        public Property? GuardProperty { get; set; }
        public bool IsGuard => User.IsInRole("Guard");
        public const string NoGuardPropertyMessage = "You have no assigned property and are not checked in at a property, so you cannot log visitors. Check in at your property or ask your supervisor to assign you one.";

        /// <summary>Resolves the caller's org and the property ids they may use. Empty list = no access.</summary>
        private async Task<List<Property>> ResolveScopeAsync()
        {
            var name = User.FindFirstValue(ClaimTypes.Name) ?? User.Identity?.Name ?? string.Empty;
            User? me;
            if (User.IsInRole("Guard"))
                me = await GuardIdentity.FindGuardAsync(_context, name);
            else
            {
                var key = name.Trim().ToLower();
                me = await _context.Users.FirstOrDefaultAsync(u => u.Role == "Supervisor" &&
                        ((u.Email != null && u.Email.ToLower() == key) || (u.Username != null && u.Username.ToLower() == key)));
            }

            if (me?.OrganizationId == null) { _allowedPropertyIds = new(); return new(); }
            var orgProperties = await _context.Properties.Where(s => s.OrganizationId == me.OrganizationId).OrderBy(s => s.Name).ToListAsync();
            var properties = orgProperties;
            if (User.IsInRole("Guard"))
            {
                // Guard property = current open check-in property, else assigned property. Never a free choice.
                var keys = new List<string> { name.Trim().ToLower(), GuardIdentity.CanonicalId(me).ToLower() };
                if (!string.IsNullOrWhiteSpace(me.Email)) keys.Add(me.Email.Trim().ToLower());
                if (!string.IsNullOrWhiteSpace(me.Username)) { keys.Add(me.Username.Trim().ToLower()); keys.Add(me.Username.Trim().ToLower() + "@security.com"); }
                var orgIds = orgProperties.Select(s => s.Id).ToList();
                var since = DateTime.UtcNow.AddHours(-24);
                var openPropertyId = await _context.Attendance
                    .Where(a => a.CheckOutTimestamp == null && a.Timestamp >= since && a.PropertyId != null && orgIds.Contains(a.PropertyId.Value) && keys.Contains(a.GuardId.ToLower()))
                    .OrderByDescending(a => a.Timestamp).Select(a => a.PropertyId).FirstOrDefaultAsync();
                GuardProperty = openPropertyId != null ? orgProperties.FirstOrDefault(s => s.Id == openPropertyId)
                    : me.AssignedPropertyId == null ? null
                    : orgProperties.FirstOrDefault(s => s.Id == me.AssignedPropertyId);
                properties = GuardProperty != null ? new List<Property> { GuardProperty } : new List<Property>();
            }
            else
            {
                // NAN-27: supervisors see only their scoped properties, narrowed by the "Viewing" switcher (was every org property).
                var visible = await SupervisorScope.VisiblePropertyIdsAsync(_context, User);
                if (visible != null) properties = orgProperties.Where(s => visible.Contains(s.Id)).ToList();
                DefaultPropertyId = properties.Count == 1 ? properties[0].Id
                    : properties.FirstOrDefault(s => s.Id == me.AssignedPropertyId)?.Id;
            }
            _allowedPropertyIds = properties.Select(s => s.Id).ToList();
            return properties;
        }

        private int? DefaultPropertyId;

        /// <summary>Guards: ignore any posted PropertyId and use the resolved property. Returns false when the guard has none.</summary>
        private bool ApplyGuardProperty()
        {
            if (!IsGuard) return true;
            ModelState.Remove("NewEntry.PropertyId");
            NewEntry.PropertyId = GuardProperty?.Id;
            if (GuardProperty == null) { ModelState.AddModelError("NewEntry.PropertyId", NoGuardPropertyMessage); return false; }
            return true;
        }

        private async Task<string> LoggerIdAsync()
        {
            var name = User.FindFirstValue(ClaimTypes.Name) ?? string.Empty;
            return User.IsInRole("Guard") ? await GuardIdentity.ResolveCanonicalGuardIdAsync(_context, name) : name;
        }

        public async Task OnGetAsync()
        {
            await LoadAsync();
            NewEntry.TimeIn = KenyaTime.NowMinute();
            if (IsGuard) NewEntry.PropertyId = GuardProperty?.Id;
            else if (PropertyList.Count() == 1) NewEntry.PropertyId = _allowedPropertyIds.FirstOrDefault();
            else if (DefaultPropertyId.HasValue && _allowedPropertyIds.Contains(DefaultPropertyId.Value)) NewEntry.PropertyId = DefaultPropertyId;
            PropertyList = new SelectList(PropertyList.Items, "Id", "Name", NewEntry.PropertyId);
        }

        public async Task<IActionResult> OnPostAddAsync()
        {
            await ResolveScopeAsync();
            ApplyGuardProperty();
            if (NewEntry.PropertyId.HasValue && !_allowedPropertyIds.Contains(NewEntry.PropertyId.Value))
                ModelState.AddModelError("NewEntry.PropertyId", "You can only log visitors for your own properties.");

            var timeIn = NewEntry.TimeIn ?? KenyaTime.NowMinute();
            var eatNow = KenyaTime.Now();
            if (timeIn > eatNow.AddMinutes(5)) ModelState.AddModelError("NewEntry.TimeIn", "Time in cannot be in the future (Kenya time).");
            if (timeIn < eatNow.AddDays(-7)) ModelState.AddModelError("NewEntry.TimeIn", "Time in cannot be more than 7 days ago (Kenya time).");

            var resolved = await ResolveHostAsync();
            var host = resolved?.Staff;

            // Optional photo (camera capture or file fallback): real image bytes only (JPEG/PNG/WebP), <= 2 MB.
            string? ext = null; byte[]? photoBytes = null; var photoLimit = MaxPhotoBytes;
            if (Photo != null && Photo.Length > 0)
            {
                if (Photo.Length > MaxPhotoBytes) ModelState.AddModelError("Photo", "Photo must be 2 MB or smaller.");
                else
                {
                    using var ms = new MemoryStream();
                    await Photo.CopyToAsync(ms);
                    photoBytes = ms.ToArray();
                }
            }
            else if (!string.IsNullOrWhiteSpace(PhotoBase64))
            {
                var b64 = PhotoBase64.Trim();
                var comma = b64.IndexOf(',');
                if (comma >= 0) b64 = b64[(comma + 1)..];
                if (b64.Length > (MaxPhotoBytes / 3 + 1) * 4) ModelState.AddModelError("Photo", "Photo must be 2 MB or smaller.");
                else
                {
                    try { photoBytes = Convert.FromBase64String(b64); }
                    catch (FormatException) { ModelState.AddModelError("Photo", "The captured photo could not be read. Retake it or log without a photo."); }
                }
            }
            else if (PhotoUpload != null && PhotoUpload.Length > 0)
            {
                photoLimit = MaxUploadBytes; // uncompressed upload (browser could not compress it)
                if (PhotoUpload.Length > MaxUploadBytes) ModelState.AddModelError("Photo", "Uploaded photo must be 10 MB or smaller.");
                else if (PhotoUpload.ContentType != null && !PhotoUpload.ContentType.StartsWith("image/", StringComparison.OrdinalIgnoreCase)) ModelState.AddModelError("Photo", "Uploaded file must be an image.");
                else
                {
                    using var ms = new MemoryStream();
                    await PhotoUpload.CopyToAsync(ms);
                    photoBytes = ms.ToArray();
                }
            }
            if (photoBytes != null)
            {
                ext = SniffImage(photoBytes);
                if (photoBytes.Length > photoLimit) ModelState.AddModelError("Photo", photoLimit == MaxPhotoBytes ? "Photo must be 2 MB or smaller." : "Uploaded photo must be 10 MB or smaller.");
                else if (ext == null) ModelState.AddModelError("Photo", "Photo must be a JPG, PNG or WEBP image.");
            }

            // The host must have been emailed (via "Send email to host") for exactly these details before logging.
            DateTime? notifiedAt = null; string? nonce = null; string loggerId = await LoggerIdAsync();
            if (ModelState.IsValid && resolved != null)
            {
                var tokenError = ValidateNotifyToken(NotifyKey(loggerId, NewEntry.PropertyId!.Value, resolved, NewEntry.VisitorName), out notifiedAt, out nonce);
                if (tokenError == null && !UsedNotifyNonces.TryAdd(nonce!, DateTime.UtcNow))
                    tokenError = "This host email was already used to log a visitor. Send the email to the host again.";
                if (tokenError != null) { ModelState.AddModelError("NotifyToken", tokenError); NotifyToken = null; }
            }

            if (!ModelState.IsValid)
            {
                await LoadAsync();
                IsSuccess = false;
                StatusMessage = ModelState.TryGetValue("NotifyToken", out var te) && te.Errors.Count > 0
                    ? te.Errors[0].ErrorMessage : "Please fix the highlighted fields.";
                Response.StatusCode = 400;
                return Page();
            }

            string? photoPath = null;
            if (photoBytes != null && ext != null)
            {
                var dir = _uploads.GetSubdirectory("visitors");
                var file = $"visitor_{KenyaTime.Now():yyyyMMddHHmmss}_{Guid.NewGuid():N}{ext}";
                await System.IO.File.WriteAllBytesAsync(Path.Combine(dir, file), photoBytes);
                photoPath = "/uploads/visitors/" + file;
            }

            var v = new Visitor
            {
                GuardId = loggerId,
                PropertyId = NewEntry.PropertyId!.Value,
                VisitorName = NewEntry.VisitorName.Trim(),
                IdNumber = NewEntry.IdNumber.Trim(),
                Phone = NewEntry.Phone.Trim(),
                Company = string.IsNullOrWhiteSpace(NewEntry.Company) ? null : NewEntry.Company.Trim(),
                Purpose = NewEntry.Purpose.Trim(),
                HostStaffId = host?.Id,
                HostName = resolved!.Name,
                HostPosition = resolved.Position,
                HostOffice = resolved.Office,
                HostNotifiedAt = notifiedAt,
                HostNotifiedBy = loggerId,
                VehicleReg = string.IsNullOrWhiteSpace(NewEntry.VehicleReg) ? null : NewEntry.VehicleReg.Trim().ToUpperInvariant(),
                Notes = string.IsNullOrWhiteSpace(NewEntry.Notes) ? null : NewEntry.Notes.Trim(),
                TimeIn = timeIn,
                PhotoPath = photoPath,
                LoggedAt = DateTime.UtcNow
            };
            _context.Visitors.Add(v);
            try { await _context.SaveChangesAsync(); }
            catch { UsedNotifyNonces.TryRemove(nonce!, out _); throw; }

            IsSuccess = true;
            StatusMessage = $"Visitor {v.VisitorName} logged in at {v.TimeIn:dd MMM HH:mm} EAT."
                + (string.IsNullOrEmpty(v.HostOffice) ? "" : $" Direct them to {v.HostName}: {v.HostOffice}.");
            return RedirectToPage();
        }

        public async Task<IActionResult> OnPostCheckOutAsync(int id)
        {
            await ResolveScopeAsync();
            var entry = await _context.Visitors.FirstOrDefaultAsync(v => v.Id == id && _allowedPropertyIds.Contains(v.PropertyId));
            if (entry == null) { IsSuccess = false; StatusMessage = "Visitor record not found."; return RedirectToPage(); }
            if (entry.TimeOut.HasValue) { IsSuccess = false; StatusMessage = $"{entry.VisitorName} is already signed out ({entry.TimeOut:dd MMM HH:mm})."; return RedirectToPage(); }
            var now = KenyaTime.Now();
            if (now < entry.TimeIn) { IsSuccess = false; StatusMessage = $"Time out cannot be before time in ({entry.TimeIn:dd MMM HH:mm})."; return RedirectToPage(); }

            entry.TimeOut = now;
            entry.SignedOutBy = await LoggerIdAsync();
            await _context.SaveChangesAsync();
            IsSuccess = true;
            StatusMessage = $"{entry.VisitorName} signed out at {now:HH:mm}.";
            return RedirectToPage();
        }

        // ---- Pre-log host email (required before a visitor can be logged) ----

        private record HostResolution(StaffMember? Staff, string Name, string? Position, string? Office, string Email);

        /// <summary>Resolves the host from the form (directory host or "Other") and the email to use.
        /// Adds ModelState errors and returns null when the host or their email is missing/invalid.</summary>
        private async Task<HostResolution?> ResolveHostAsync()
        {
            StaffMember? host = null;
            if (NewEntry.HostStaffId.HasValue)
            {
                var propertyInfo = await _context.Properties.Where(s => s.Id == NewEntry.PropertyId).Select(s => new { s.OrganizationId, s.ZoneId }).FirstOrDefaultAsync();
                var orgId = propertyInfo?.OrganizationId; var propertyZoneId = propertyInfo?.ZoneId;
                host = await _context.StaffMembers.FirstOrDefaultAsync(s => s.Id == NewEntry.HostStaffId.Value && s.IsActive
                    && s.OrganizationId == orgId && (s.PropertyId == NewEntry.PropertyId || (s.PropertyId == null && (s.ZoneId == null || s.ZoneId == propertyZoneId))));
                if (host == null || !_context.IsInCurrentTenant(host))
                {
                    ModelState.AddModelError("NewEntry.HostStaffId", "Select a host from the staff directory for this property, or choose Other.");
                    return null;
                }
            }
            else if (string.IsNullOrWhiteSpace(NewEntry.HostName))
            {
                ModelState.AddModelError("NewEntry.HostName", "Host / person visited is required (pick from the list or choose Other).");
                return null;
            }

            var typed = string.IsNullOrWhiteSpace(NewEntry.HostEmail) ? null : NewEntry.HostEmail.Trim().ToLowerInvariant();
            var email = !string.IsNullOrWhiteSpace(host?.Email) ? host!.Email!.Trim().ToLowerInvariant() : typed;
            if (email == null)
            {
                ModelState.AddModelError("NewEntry.HostEmail", host != null
                    ? $"{host.Name} has no email in the staff directory. Type an email for this visit; the visitor cannot be logged until the host is emailed."
                    : "Host email is required for a host who is not in the directory; the visitor cannot be logged until the host is emailed.");
                return null;
            }
            if (!new EmailAddressAttribute().IsValid(email) || email.Length > 256)
            {
                ModelState.AddModelError("NewEntry.HostEmail", $"'{email}' is not a valid email address.");
                return null;
            }
            return host != null
                ? new HostResolution(host, host.Name, host.Position, host.OfficeLocation, email)
                : new HostResolution(null, NewEntry.HostName!.Trim(),
                    string.IsNullOrWhiteSpace(NewEntry.HostPosition) ? null : NewEntry.HostPosition.Trim(),
                    string.IsNullOrWhiteSpace(NewEntry.HostOffice) ? null : NewEntry.HostOffice.Trim(), email);
        }

        /// <summary>What a notify token is bound to: guard, property, host (id/name/email) and visitor name.</summary>
        private static string NotifyKey(string guard, int propertyId, HostResolution h, string? visitorName) =>
            string.Join("\n", guard.Trim().ToLowerInvariant(), propertyId, h.Staff?.Id.ToString() ?? "other",
                h.Name.Trim().ToLowerInvariant(), h.Email, (visitorName ?? "").Trim().ToLowerInvariant());

        private string IssueNotifyToken(string key, DateTime notifiedAtEat) =>
            _notifyProtector.Protect($"{Guid.NewGuid():N}|{notifiedAtEat.Ticks}|{key}", NotifyTokenLifetime);

        /// <summary>Returns an error message, or null when the token is valid for this key.</summary>
        private string? ValidateNotifyToken(string key, out DateTime? notifiedAt, out string? nonce)
        {
            notifiedAt = null; nonce = null;
            if (string.IsNullOrWhiteSpace(NotifyToken))
                return "Send the email to the host (\"Send email to host\") before logging the visitor.";
            string payload;
            try { payload = _notifyProtector.Unprotect(NotifyToken, out _); }
            catch (System.Security.Cryptography.CryptographicException)
            {
                return "The host email confirmation has expired (30 minutes) or is invalid. Send the email to the host again.";
            }
            var parts = payload.Split('|', 3);
            if (parts.Length != 3 || !long.TryParse(parts[1], out var ticks))
                return "The host email confirmation is invalid. Send the email to the host again.";
            if (!string.Equals(parts[2], key, StringComparison.Ordinal))
                return "The visitor, host or property changed after the host was emailed. Send the email to the host again.";
            foreach (var old in UsedNotifyNonces.Where(kv => kv.Value < DateTime.UtcNow.AddHours(-1)).Select(kv => kv.Key).ToList())
                UsedNotifyNonces.TryRemove(old, out _);
            if (UsedNotifyNonces.ContainsKey(parts[0]))
                return "This host email was already used to log a visitor. Send the email to the host again.";
            nonce = parts[0];
            notifiedAt = new DateTime(ticks);
            return null;
        }

        /// <summary>
        /// AJAX (form post with antiforgery): emails the host using the visitor details currently on the form and
        /// returns a protected token that OnPostAddAsync requires. No ID number, phone or photo is sent.
        /// </summary>
        public async Task<IActionResult> OnPostSendHostEmailAsync()
        {
            static JsonResult Fail(string m) => new(new { ok = false, message = m }) { StatusCode = 400 };
            await ResolveScopeAsync();
            ModelState.Clear(); // only the fields below matter for sending
            if (!ApplyGuardProperty()) return Fail(NoGuardPropertyMessage);
            if (!NewEntry.PropertyId.HasValue || !_allowedPropertyIds.Contains(NewEntry.PropertyId.Value)) return Fail("Select your property first.");
            if (string.IsNullOrWhiteSpace(NewEntry.VisitorName)) return Fail("Enter the visitor's name first.");
            var h = await ResolveHostAsync();
            if (h == null) return Fail(ModelState.Values.SelectMany(x => x.Errors).Select(e => e.ErrorMessage).FirstOrDefault() ?? "Select the host first.");
            if (!_email.IsConfigured)
                return Fail("Email is not configured on the server, so the host cannot be emailed and the visitor cannot be logged. Ask an admin to set up SMTP.");

            var property = await _context.Properties.FirstAsync(s => s.Id == NewEntry.PropertyId.Value);
            var now = KenyaTime.Now();
            var draft = new Visitor
            {
                VisitorName = NewEntry.VisitorName.Trim(),
                Company = string.IsNullOrWhiteSpace(NewEntry.Company) ? null : NewEntry.Company.Trim(),
                Purpose = NewEntry.Purpose?.Trim() ?? string.Empty,
                TimeIn = NewEntry.TimeIn ?? KenyaTime.NowMinute(),
                PropertyId = property.Id, Property = property, HostName = h.Name
            };
            try
            {
                var orgName = property.OrganizationId is int oid
                    ? await _context.Organizations.Where(o => o.Id == oid).Select(o => o.Name).FirstOrDefaultAsync() : null;
                await _email.SendAsync(h.Email, VisitorHostNotifier.Subject(draft), VisitorHostNotifier.Body(draft, orgName));
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Pre-log host email to staff {StaffId} at property {PropertyId} failed", h.Staff?.Id, property.Id);
                return Fail($"Could not send the email to {h.Name}. Check the address and try again; the visitor cannot be logged until the email is sent.");
            }

            var guard = await LoggerIdAsync();
            var token = IssueNotifyToken(NotifyKey(guard, property.Id, h, NewEntry.VisitorName), now);
            return new JsonResult(new { ok = true, token, host = h.Name, sentAt = now.ToString("HH:mm"),
                message = $"Email sent to {h.Name} at {now:HH:mm} EAT." });
        }

        /// <summary>
        /// Emails the selected directory host that their visitor has arrived. One send per visit:
        /// HostNotifiedAt is claimed atomically before sending and released again if the send fails.
        /// </summary>
        public async Task<IActionResult> OnPostNotifyHostAsync(int id)
        {
            await ResolveScopeAsync();
            var v = await _context.Visitors.Include(x => x.Property).Include(x => x.HostStaff)
                .FirstOrDefaultAsync(x => x.Id == id && _allowedPropertyIds.Contains(x.PropertyId));
            IsSuccess = false;
            if (v == null) { StatusMessage = "Visitor record not found."; return RedirectToPage(); }
            if (v.HostNotifiedAt.HasValue) { StatusMessage = $"{v.HostName} was already notified at {v.HostNotifiedAt:dd MMM HH:mm} EAT."; return RedirectToPage(); }
            var to = v.HostStaff?.Email;
            if (v.HostStaff == null || string.IsNullOrWhiteSpace(to)) { StatusMessage = "This host has no email in the staff directory, so they cannot be notified. Please call them."; return RedirectToPage(); }
            if (!_email.IsConfigured) { StatusMessage = "Email is not configured on the server; ask an admin to set up SMTP. Please call the host."; return RedirectToPage(); }

            var now = KenyaTime.Now();
            var by = await LoggerIdAsync();
            var claimed = await _context.Visitors.Where(x => x.Id == id && x.HostNotifiedAt == null)
                .ExecuteUpdateAsync(u => u.SetProperty(x => x.HostNotifiedAt, now).SetProperty(x => x.HostNotifiedBy, by));
            if (claimed == 0) { StatusMessage = $"{v.HostName} has already been notified."; return RedirectToPage(); }

            try
            {
                var orgName = v.Property?.OrganizationId is int oid
                    ? await _context.Organizations.Where(o => o.Id == oid).Select(o => o.Name).FirstOrDefaultAsync() : null;
                await _email.SendAsync(to, VisitorHostNotifier.Subject(v), VisitorHostNotifier.Body(v, orgName));
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Host notification for visit {VisitId} failed", id);
                await _context.Visitors.Where(x => x.Id == id)
                    .ExecuteUpdateAsync(u => u.SetProperty(x => x.HostNotifiedAt, (DateTime?)null).SetProperty(x => x.HostNotifiedBy, (string?)null));
                StatusMessage = $"Could not email {v.HostName}. Please call them, or try again shortly.";
                return RedirectToPage();
            }

            IsSuccess = true;
            StatusMessage = $"{v.HostName} was notified by email at {now:HH:mm} EAT.";
            return RedirectToPage();
        }

        // Deleting visitor records is intentionally not supported (audit trail).
        public IActionResult OnPostDelete() => NotFound();

        private async Task LoadAsync()
        {
            var properties = await ResolveScopeAsync();
            PropertyList = new SelectList(properties, "Id", "Name", NewEntry?.PropertyId);
            NewEntry ??= new VisitorInput();

            if (properties.Count > 0)
            {
                var orgId = properties[0].OrganizationId;
                PropertyZones = properties.ToDictionary(s => s.Id, s => s.ZoneId);
                var zoneIds = properties.Where(s => s.ZoneId != null).Select(s => s.ZoneId!.Value).Distinct().ToList();
                Hosts = await _context.StaffMembers
                    .Where(s => s.IsActive && s.OrganizationId == orgId && (s.PropertyId != null ? _allowedPropertyIds.Contains(s.PropertyId.Value) : (s.ZoneId == null || zoneIds.Contains(s.ZoneId.Value))))
                    .OrderBy(s => s.Name)
                    .Select(s => new HostOption(s.Id, s.Name, s.Position, s.OfficeLocation, s.PropertyId, s.ZoneId, s.Email != null && s.Email != ""))
                    .ToListAsync();
            }

            var q = _context.Visitors.Include(v => v.Property).Include(v => v.HostStaff).Where(v => _allowedPropertyIds.Contains(v.PropertyId));

            if (User.IsInRole("Guard"))
            {
                // Guards only see currently active (on-site) visitors; signed out visitors disappear and history is not accessible
                q = q.Where(v => !v.TimeOut.HasValue);
            }
            else
            {
                if (FilterFrom.HasValue) q = q.Where(v => v.TimeIn >= FilterFrom.Value);
                if (FilterTo.HasValue) { var to = FilterTo.Value.Date.AddDays(1); q = q.Where(v => v.TimeIn < to); }
            }

            if (!string.IsNullOrWhiteSpace(Search))
            {
                var s = Search.Trim().ToLower();
                q = q.Where(v => v.VisitorName.ToLower().Contains(s) || v.IdNumber.ToLower().Contains(s)
                               || v.Purpose.ToLower().Contains(s) || (v.Phone != null && v.Phone.Contains(s)));
            }
            Entries = await q.OrderByDescending(v => v.TimeIn).Take(200).ToListAsync();
        }
    }
}