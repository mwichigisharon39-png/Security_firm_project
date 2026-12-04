using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.AspNetCore.Mvc.Rendering;
using Microsoft.EntityFrameworkCore;
using Security_firm_project.Data;
using Security_firm_project.Models;
using Security_firm_project.Services;
using System.Security.Claims;

namespace Security_firm_project.Pages.DigitalOBPages
{
    [Authorize(Roles = "Admin,Supervisor,Guard,Office")]
[HasPermission(PermissionKeys.ObView)]
    public class IndexModel : PageModel
    {
        private readonly Security_firm_projectContext _context;
        private readonly IUploadStorage _uploads;
        private readonly IEmailSender _email;
        private readonly ILogger<IndexModel> _logger;

        public IndexModel(Security_firm_projectContext context, IUploadStorage uploads, IEmailSender email, ILogger<IndexModel> logger)
        {
            _context = context;
            _uploads = uploads;
            _email = email;
            _logger = logger;
        }

        [BindProperty(SupportsGet = true)] public bool Log { get; set; }
        [BindProperty] public DigitalOB NewEntry { get; set; } = default!;

        /// <summary>Optional voice-note recording attached by the guard.</summary>
        [BindProperty] public IFormFile? VoiceNote { get; set; }

        /// <summary>Optional incident photo uploaded or captured by the guard.</summary>
        [BindProperty] public IFormFile? IncidentPhoto { get; set; }

        /// <summary>Optional base64 image captured via camera video stream.</summary>
        [BindProperty] public string? IncidentPhotoBase64 { get; set; }

        public SelectList PropertyList { get; set; } = default!;
        public List<Property> FilterProperties { get; set; } = new();
        public List<Zone> Zones { get; set; } = new();
        public List<Region> Regions { get; set; } = new();

        /// <summary>Assignable Supervisor accounts within the current organization.</summary>
        public SelectList SupervisorOptions { get; set; } = default!;

        /// <summary>Assignable Admin accounts within the current organization.</summary>
        public SelectList AdminOptions { get; set; } = default!;

        public List<DigitalOB> Entries { get; set; } = new();

        [BindProperty(SupportsGet = true)] public string? FilterPriority { get; set; }
        [BindProperty(SupportsGet = true)] public int? FilterPropertyId { get; set; }
        [BindProperty(SupportsGet = true)] public string? FilterEntryType { get; set; }

        [BindProperty] public int AssignId { get; set; }
        [BindProperty] public string? AssignSupervisor { get; set; }
        [BindProperty] public string? AssignAdmin { get; set; }
        [BindProperty] public int ResolveId { get; set; }
        [BindProperty] public string? ResolutionNotes { get; set; }

        [TempData] public string StatusMessage { get; set; } = string.Empty;
        [TempData] public bool IsSuccess { get; set; }

        public string CurrentGuardId => User.FindFirstValue(ClaimTypes.Name) ?? string.Empty;
        public bool IsGuardUser => User.IsInRole("Guard");
        public bool CanManage => User.IsInRole("Admin") || User.IsInRole("Supervisor");

        public async Task<IActionResult> OnGetAsync()
        {
            // Supervisors get the simplified view (guards on site / property incidents / assigned to me).
            if (User.IsInRole("Supervisor") && !User.IsInRole("Admin"))
                return RedirectToPage("/Supervisor/DigitalOB");
            // Admins stay on Overview OB (/DigitalOBPages/Index). Incidents/Complaints/Verify/Record are sub-tabs.
            await LoadAsync();
            return Page();
        }

        public async Task<IActionResult> OnPostAsync()
        {
            if (User.IsInRole("Guard"))
            {
                NewEntry.GuardId = await GuardIdentity.ResolveCanonicalGuardIdAsync(_context, CurrentGuardId);
            }

            if (!await Security_firm_project.Services.SupervisorScope.CanSeePropertyAsync(_context, User, NewEntry.PropertyId)) return Forbid();
            if (User.IsInRole("Guard"))
            {
                var guardUser = await GuardIdentity.FindGuardAsync(_context, CurrentGuardId);
                if (guardUser == null || !await GuardDutyScope.MayUsePropertyAsync(_context, guardUser, NewEntry.PropertyId))
                {
                    IsSuccess = false;
                    StatusMessage = "You can only log an OB entry at a property you are assigned or rostered to.";
                    await LoadAsync();
                    return Page();
                }
            }
            if (string.IsNullOrWhiteSpace(NewEntry.Description))
            {
                IsSuccess = false;
                StatusMessage = "A description is required.";
                await LoadAsync();
                return Page();
            }
            NewEntry.Description = NewEntry.Description.Trim();
            NewEntry.Timestamp = DateTime.UtcNow;
            if (User.IsInRole("Guard"))
            {
                NewEntry.Shift = await GuardShiftAsync(NewEntry.GuardId);
            }
            else
                NewEntry.Shift = await ShiftKind.ResolveAsync(_context, await ShiftResolver.ResolveOrgIdAsync(_context, User), NewEntry.Shift, NewEntry.Timestamp);
            SanitizeNewEntry(NewEntry, User);

            var (photoOk, photoError) = await TrySaveIncidentPhotoAsync();
            if (!photoOk)
            {
                IsSuccess = false;
                StatusMessage = photoError ?? "The incident photo could not be saved.";
                await LoadAsync();
                return Page();
            }

            if (VoiceNote is { Length: > 0 })
            {
                var allowedTypes = new[] { "audio/webm", "audio/ogg", "audio/wav", "audio/mpeg", "audio/mp4" };
                var contentType = VoiceNote.ContentType.Split(';')[0].Trim().ToLower();

                if (allowedTypes.Contains(contentType) && VoiceNote.Length <= 50 * 1024 * 1024)
                {
                    var ext = contentType switch
                    {
                        "audio/webm" => ".webm",
                        "audio/ogg" => ".ogg",
                        "audio/wav" => ".wav",
                        "audio/mpeg" => ".mp3",
                        "audio/mp4" => ".m4a",
                        _ => ".bin"
                    };
                    var fileName = $"{Guid.NewGuid()}{ext}";
                    var folder = _uploads.GetSubdirectory("audio");
                    Directory.CreateDirectory(folder);
                    var filePath = Path.Combine(folder, fileName);

                    await using (var fs = System.IO.File.Create(filePath))
                        await VoiceNote.CopyToAsync(fs);

                    NewEntry.VoiceNotePath = $"uploads/audio/{fileName}";
                }
            }

            _context.DigitalOB.Add(NewEntry);
            var orgForLog = await _context.Properties.Where(p => p.Id == NewEntry.PropertyId).Select(p => (int?)p.OrganizationId).FirstOrDefaultAsync();
            var obPropName = await _context.Properties.Where(p => p.Id == NewEntry.PropertyId).Select(p => p.Name).FirstOrDefaultAsync();
            var obCat = NewEntry.EntryType == "Complaint" ? "Complaint" : NewEntry.EntryType == "Occurrence" ? "Occurrence" : "Incident";
            AuditTrail.Add(_context, obCat, AuditTrail.ObAction(NewEntry.EntryType, "logged"), User.Identity?.Name,
                $"{NewEntry.IncidentType} at {obPropName ?? "the property"}", "Success", orgForLog, NewEntry.PropertyId);
            await _context.SaveChangesAsync();
            await CriticalIncidents.OnCreatedAsync(_context, _email, _logger, NewEntry, User);
            IsSuccess = true;
            StatusMessage = "OB entry logged successfully.";
            return RedirectToPage();
        }

        /// <summary>
        /// The new-entry form binds the whole DigitalOB, so never trust workflow fields from the client:
        /// a new entry always starts Open/unassigned/unresolved (any role may still report it as Critical).
        /// </summary>
        internal static void SanitizeNewEntry(DigitalOB e, ClaimsPrincipal user)
        {
            e.Id = 0;
            e.Description ??= "";
            e.Status = "Open";
            e.Priority = CriticalIncidents.Priorities.FirstOrDefault(p => string.Equals(p, e.Priority, StringComparison.OrdinalIgnoreCase)) ?? "Low";
            e.ResolutionNotes = null; e.ResolvedAt = null; e.ResolvedBy = null; e.ResolutionPhotoPath = null;
            e.PhotoPath = null; e.PhotoRemoved = false; e.ResolutionPhotoRemoved = false;
            e.VerificationStatus = null; e.VerifiedBy = null; e.VerifiedAt = null; e.VerificationNote = null; e.FollowUpDueAt = null; e.OverdueNotifiedAt = null; e.ReopenCount = 0;
            e.AcknowledgedBy = null; e.AcknowledgedAt = null; e.CriticalAlertedAt = null; e.CriticalEscalatedAt = null; e.LastAdminActionAt = null;
            e.ReadyForReviewBy = null; e.ReadyForReviewAt = null; e.RecommendedResolveBy = null; e.RecommendedResolveAt = null; e.RecommendedResolveNote = null;
            e.AssignedGuardId = null; e.GuardStatus = null; e.GuardAssignedBy = null; e.GuardAssignedAt = null; e.GuardResolutionNote = null; e.GuardResolvedAt = null;
            e.EscalatedToAdminAt = null; e.EscalatedBy = null; e.EscalationNote = null; e.HandlingInstructions = null;
            if (!user.IsInRole("Admin")) { e.AssignedAdmin = null; e.AssignedSupervisor = null; }
        }

        /// <summary>
        /// Stores an optional incident photo only after the server has shrunk it and burned the log time into the JPEG.
        /// No photo is fine. A photo that cannot be prepared is rejected so the original frame is never stored.
        /// </summary>
        private async Task<(bool Ok, string? Error)> TrySaveIncidentPhotoAsync()
        {
            const int maxBytes = 10 * 1024 * 1024;
            byte[]? raw = null;
            if (IncidentPhoto is { Length: > 0 })
            {
                if (IncidentPhoto.Length > maxBytes)
                    return (false, "The incident photo must be 10 MB or smaller.");
                await using var stream = IncidentPhoto.OpenReadStream();
                using var buffer = new MemoryStream();
                await stream.CopyToAsync(buffer);
                raw = buffer.ToArray();
            }
            else if (!string.IsNullOrWhiteSpace(IncidentPhotoBase64))
            {
                try
                {
                    var data = IncidentPhotoBase64;
                    var comma = data.IndexOf(',');
                    if (comma >= 0) data = data[(comma + 1)..];
                    raw = Convert.FromBase64String(data);
                }
                catch (FormatException)
                {
                    return (false, "The incident photo could not be read. Use a JPEG, PNG or WebP photo and try again.");
                }
                if (raw.Length == 0 || raw.Length > maxBytes)
                    return (false, "The incident photo must be 10 MB or smaller.");
            }
            else
            {
                return (true, null);
            }

            var reporter = string.IsNullOrWhiteSpace(NewEntry.GuardId)
                ? CheckInPhoto.Pretty(CriticalIncidents.NameOf(User))
                : CheckInPhoto.PersonName(await GuardIdentity.FindGuardAsync(_context, NewEntry.GuardId), NewEntry.GuardId);
            var stamped = CheckInPhoto.Prepare(raw, NewEntry.Timestamp, "Reported by " + reporter);
            if (stamped == null)
                return (false, "The incident photo could not be saved. Use a JPEG, PNG or WebP photo and try again.");

            var fileName = CheckInPhoto.StampedName($"incident_{KenyaTime.Now():yyyyMMddHHmmss}_{Guid.NewGuid():N}");
            var folder = _uploads.GetSubdirectory("incidents");
            await System.IO.File.WriteAllBytesAsync(Path.Combine(folder, fileName), stamped);
            NewEntry.PhotoPath = $"uploads/incidents/{fileName}";
            NewEntry.PhotoRemoved = false;
            return (true, null);
        }

        public async Task<IActionResult> OnPostDeleteAsync(int id)
        {
            if (!User.IsInRole("Admin"))
            {
                IsSuccess = false;
                StatusMessage = "Only an Admin can delete an OB entry.";
                return RedirectToPage();
            }
            var entry = await OrgScope.FindObAsync(_context, id);
            if (entry == null) return NotFound();
            if (!await SupervisorScope.CanSeePropertyAsync(_context, User, entry.PropertyId)) return Forbid();
            if (entry != null)
            {
                if (!string.IsNullOrEmpty(entry.VoiceNotePath))
                {
                    var filePath = Path.Combine(_uploads.UploadsRoot, entry.VoiceNotePath.Replace("uploads/", "", StringComparison.OrdinalIgnoreCase).TrimStart('/').Replace('/', Path.DirectorySeparatorChar));
                    if (System.IO.File.Exists(filePath))
                        System.IO.File.Delete(filePath);
                }
                await PhotoLibrary.DeleteForObAsync(_context, _uploads, entry, PhotoLibrary.ActorOf(User));
                _context.DigitalOB.Remove(entry);
                await _context.SaveChangesAsync();
            }
            StatusMessage = "Entry deleted.";
            IsSuccess = false;
            return RedirectToPage();
        }

        public async Task<IActionResult> OnPostAssignAsync()
        {
            if (User.IsInRole("Supervisor") && !User.IsInRole("Admin"))
            {
                IsSuccess = false;
                StatusMessage = "Supervisors manage incidents from the Supervisor Digital OB / Incidents pages.";
                return RedirectToPage();
            }
            if (!CanManage)
            {
                IsSuccess = false;
                StatusMessage = "Only an Admin or Supervisor can assign an entry.";
                return RedirectToPage();
            }

            var entry = await OrgScope.FindObAsync(_context, AssignId);
            if (entry != null && !await SupervisorScope.CanSeePropertyAsync(_context, User, entry.PropertyId)) return Forbid();
            if (entry == null)
            {
                IsSuccess = false;
                StatusMessage = "Entry not found.";
                return RedirectToPage();
            }
            if (string.Equals(entry.Status, "Resolved", StringComparison.OrdinalIgnoreCase))
            {
                IsSuccess = false;
                StatusMessage = $"{RefLabels.Ob(entry)} is already resolved. Reopen it before changing assignment.";
                return RedirectToPage();
            }

            entry.AssignedSupervisor = string.IsNullOrWhiteSpace(AssignSupervisor) ? null : AssignSupervisor;
            entry.AssignedAdmin = string.IsNullOrWhiteSpace(AssignAdmin) ? null : AssignAdmin;
            entry.Status = entry.AssignedSupervisor == null && entry.AssignedAdmin == null ? "Open" : "Assigned";
            var orgForLog = await _context.Properties.Where(p => p.Id == entry.PropertyId).Select(p => (int?)p.OrganizationId).FirstOrDefaultAsync();
            AuditTrail.Add(_context, "Incident", AuditTrail.ObAction(entry.EntryType, "updated"), User.Identity?.Name,
                $"{RefLabels.Ob(entry)} assignment saved", "Success", orgForLog, entry.PropertyId);
            await _context.SaveChangesAsync();
            IsSuccess = true;
            StatusMessage = "Assignment saved.";
            return RedirectToPage();
        }

        public async Task<IActionResult> OnPostResolveAsync(IFormFile? resolutionPhoto)
        {
            if (User.IsInRole("Supervisor") && !User.IsInRole("Admin"))
            {
                IsSuccess = false;
                StatusMessage = "Supervisors manage incidents from the Supervisor Digital OB / Incidents pages.";
                return RedirectToPage();
            }
            if (!CanManage)
            {
                IsSuccess = false;
                StatusMessage = "Only an Admin or Supervisor can resolve an entry.";
                return RedirectToPage();
            }

            var entry = await OrgScope.FindObAsync(_context, ResolveId);
            if (entry != null && !await SupervisorScope.CanSeePropertyAsync(_context, User, entry.PropertyId)) return Forbid();
            if (entry == null)
            {
                IsSuccess = false;
                StatusMessage = "Entry not found.";
                return RedirectToPage();
            }
            if (string.Equals(entry.Status, "Resolved", StringComparison.OrdinalIgnoreCase))
            {
                IsSuccess = false;
                StatusMessage = $"{RefLabels.Ob(entry)} was already resolved.";
                return RedirectToPage();
            }

            if (!CriticalIncidents.CanResolve(User, entry))
            {
                IsSuccess = false;
                StatusMessage = CriticalIncidents.OnlyAdminResolves;
                return RedirectToPage();
            }
            var notes = string.IsNullOrWhiteSpace(ResolutionNotes) ? entry.ResolutionNotes : ResolutionNotes.Trim();
            if (string.IsNullOrWhiteSpace(notes))
            {
                IsSuccess = false;
                StatusMessage = "A resolution note is required to resolve an entry.";
                return RedirectToPage();
            }
            var now = DateTime.UtcNow;
            var (photo, photoErr) = await IncidentVerification.SavePhotoAsync(_uploads, resolutionPhoto, now, "Resolved by " + CheckInPhoto.Pretty(CriticalIncidents.NameOf(User)));
            if (photoErr != null)
            {
                IsSuccess = false;
                StatusMessage = photoErr;
                return RedirectToPage();
            }
            var by = EmergencyExitService.Trunc(CurrentGuardId, 120);
            var due = now.Add(IncidentVerification.FollowUpWindow);
            var rows = await _context.DigitalOB
                .Where(d => d.Id == entry.Id && d.Status != "Resolved")
                .ExecuteUpdateAsync(s => s
                    .SetProperty(d => d.ResolutionNotes, notes)
                    .SetProperty(d => d.Status, "Resolved")
                    .SetProperty(d => d.ResolvedAt, now)
                    .SetProperty(d => d.VerificationStatus, IncidentVerification.Pending)
                    .SetProperty(d => d.ResolvedBy, by)
                    .SetProperty(d => d.FollowUpDueAt, due)
                    .SetProperty(d => d.VerifiedBy, (string?)null)
                    .SetProperty(d => d.VerifiedAt, (DateTime?)null)
                    .SetProperty(d => d.VerificationNote, (string?)null)
                    .SetProperty(d => d.OverdueNotifiedAt, (DateTime?)null)
                    .SetProperty(d => d.ResolutionPhotoPath, d => photo ?? d.ResolutionPhotoPath)
                    .SetProperty(d => d.ResolutionPhotoRemoved, d => photo != null ? false : d.ResolutionPhotoRemoved));
            if (rows == 0)
            {
                IsSuccess = false;
                StatusMessage = $"{RefLabels.Ob(entry)} was resolved by someone else just now.";
                return RedirectToPage();
            }
            entry.ResolutionNotes = notes; entry.Status = "Resolved"; entry.ResolvedAt = now;
            IncidentVerification.MarkResolved(entry, by, now, photo);
            CriticalIncidents.AdminActed(User, entry);
            await CriticalIncidents.AddTimelineAsync(_context, entry, by, CriticalIncidents.RoleOf(User), "Resolved", notes, photo);
            IncidentVerification.Audit(_context, by, AuditTrail.ObAction(entry.EntryType, "resolved"), $"{RefLabels.Ob(entry)} resolved (pending verification): {notes}", "Success",
                await _context.Properties.Where(p => p.Id == entry.PropertyId).Select(p => (int?)p.OrganizationId).FirstOrDefaultAsync(), entry.PropertyId);
            await _context.SaveChangesAsync();
            await _context.Entry(entry).Reference(x => x.Property).LoadAsync();
            await IncidentVerification.OnResolvedAsync(_context, _email, _logger, entry, by);
            IsSuccess = true;
            StatusMessage = "Entry marked as resolved - pending verification.";
            return RedirectToPage();
        }

        public async Task<IActionResult> OnPostReopenAsync(int id)
        {
            if (User.IsInRole("Supervisor") && !User.IsInRole("Admin"))
            {
                IsSuccess = false;
                StatusMessage = "Supervisors manage incidents from the Supervisor Digital OB / Incidents pages.";
                return RedirectToPage();
            }
            if (!CanManage)
            {
                IsSuccess = false;
                StatusMessage = "Only an Admin or Supervisor can reopen an entry.";
                return RedirectToPage();
            }

            var entry = await OrgScope.FindObAsync(_context, id);
            if (entry == null) return NotFound();
            if (!await SupervisorScope.CanSeePropertyAsync(_context, User, entry.PropertyId)) return Forbid();
            if (entry != null)
            {
                entry.Status = string.IsNullOrWhiteSpace(entry.AssignedSupervisor) && string.IsNullOrWhiteSpace(entry.AssignedAdmin)
                    ? "Open" : "Assigned";
                entry.ResolvedAt = null;
                if (entry.VerificationStatus == IncidentVerification.Pending) entry.VerificationStatus = null;
                CriticalIncidents.AdminActed(User, entry);
                await CriticalIncidents.AddTimelineAsync(_context, entry, CurrentGuardId, CriticalIncidents.RoleOf(User), "Reopened", "Reopened.");
                var orgForLog = await _context.Properties.Where(p => p.Id == entry.PropertyId).Select(p => (int?)p.OrganizationId).FirstOrDefaultAsync();
                AuditTrail.Add(_context, "Incident", AuditTrail.ObAction(entry.EntryType, "updated"), User.Identity?.Name, $"{RefLabels.Ob(entry)} reopened", "Success", orgForLog, entry.PropertyId);
                await _context.SaveChangesAsync();
            }
            IsSuccess = false;
            StatusMessage = "Entry reopened.";
            return RedirectToPage();
        }

        /// <summary>Read-only shift label shown to guards on the entry form.</summary>
        public string? GuardShiftLabel { get; set; }

        private async Task<string> GuardShiftAsync(string? guardId)
        {
            var key = (guardId ?? "").Trim().ToLower();
            var since = DateTime.UtcNow - Security_firm_project.Pages.AttendancePages.CheckOutModel.MaxShiftLength;
            var open = key.Length == 0 ? null : await _context.Attendance
                .Where(a => a.CheckOutTimestamp == null && a.Timestamp >= OnDuty.HardCutUtc() && (a.ExtendedUntilUtc ?? a.PlannedEndUtc ?? a.Timestamp.AddHours(OnDuty.FallbackShiftHours)) >= OnDuty.GraceCutUtc() && a.GuardId.ToLower() == key)
                .OrderByDescending(a => a.Timestamp).Select(a => a.Shift).FirstOrDefaultAsync();
            var orgId = await ShiftResolver.ResolveOrgIdAsync(_context, User);
            if (!string.IsNullOrWhiteSpace(open))
            {
                var kind = await ShiftKind.ResolveAsync(_context, orgId, open);
                GuardShiftLabel = open + " shift (from your check-in)";
                return kind;
            }
            var homeProp = key.Length == 0 ? null : await _context.Users.Where(u => u.Role == "Guard" && u.Username != null && u.Username.ToLower() == key).Select(u => u.AssignedPropertyId).FirstOrDefaultAsync();
            var cur = await ShiftResolver.ResolveForOrgAsync(_context, orgId, null, homeProp);
            var name = await ShiftKind.ResolveAsync(_context, orgId, cur.Name);
            GuardShiftLabel = cur.Label;
            return name;
        }

        private async Task LoadAsync()
        {
            var propertiesQ = await Security_firm_project.Services.SupervisorScope.ApplyAsync(_context, User, _context.Properties.Include(s => s.Region).Include(s => s.Zone)!.ThenInclude(z => z!.Region));
            var properties = await propertiesQ.OrderBy(s => s.Name).ToListAsync();
            if (User.IsInRole("Guard"))
            {
                var g = await GuardIdentity.FindGuardAsync(_context, CurrentGuardId);
                if (g != null)
                {
                    var allowed = await GuardDutyScope.AllowedPropertyIdsAsync(_context, g);
                    properties = properties.Where(p => allowed.Contains(p.Id)).ToList();
                }
                else properties = new List<Property>();
            }
            PropertyList = new SelectList(properties, "Id", "Name");
            FilterProperties = properties;
            var orgForGeo = _context.TenantOrganizationId;
            Zones = await _context.Zones.Where(z => orgForGeo == null || z.OrganizationId == orgForGeo).OrderBy(z => z.Name).ToListAsync();
            Regions = await _context.Regions.Where(r => (orgForGeo == null || r.OrganizationId == orgForGeo) && r.IsActive).OrderBy(r => r.Name).ToListAsync();

            if (NewEntry == null) NewEntry = new DigitalOB();
            if (User.IsInRole("Guard") && string.IsNullOrWhiteSpace(NewEntry.GuardId))
            {
                NewEntry.GuardId = await GuardIdentity.ResolveCanonicalGuardIdAsync(_context, CurrentGuardId);
            }
            if (User.IsInRole("Guard")) NewEntry.Shift = await GuardShiftAsync(NewEntry.GuardId);

            // Assignable staff for Admin/Supervisor (org-scoped; SuperAdmin/null tenant sees all).
            if (CanManage)
            {
                var orgId = _context.TenantOrganizationId;
                var staff = await _context.Users
                    .Where(u => u.Email != null && (orgId == null || u.OrganizationId == orgId))
                    .Select(u => new { u.Email, u.Role })
                    .ToListAsync();

                SupervisorOptions = new SelectList(
                    staff.Where(u => u.Role == "Supervisor").Select(u => u.Email!).Distinct().ToList());
                AdminOptions = new SelectList(
                    staff.Where(u => u.Role == "Admin").Select(u => u.Email!).Distinct().ToList());
            }
            else
            {
                SupervisorOptions = new SelectList(new List<string>());
                AdminOptions = new SelectList(new List<string>());
            }

            var q = await GuardIncidentScope.ApplyAsync(_context, User, ObPropertyLocation.WithPlace(_context.DigitalOB));
            if (!string.IsNullOrEmpty(FilterPriority)) q = q.Where(d => d.Priority == FilterPriority);
            if (FilterPropertyId.HasValue) q = q.Where(d => d.PropertyId == FilterPropertyId.Value);
            if (!string.IsNullOrEmpty(FilterEntryType)) q = q.Where(d => d.EntryType == FilterEntryType);

            Entries = await q.OrderByDescending(d => d.Timestamp).Take(50).ToListAsync();
        }
    }
}
