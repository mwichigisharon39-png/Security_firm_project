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

        public SelectList SiteList { get; set; } = default!;
        public List<Site> FilterSites { get; set; } = new();
        public List<Zone> Zones { get; set; } = new();
        public List<Region> Regions { get; set; } = new();

        /// <summary>Assignable Supervisor accounts within the current organization.</summary>
        public SelectList SupervisorOptions { get; set; } = default!;

        /// <summary>Assignable Admin accounts within the current organization.</summary>
        public SelectList AdminOptions { get; set; } = default!;

        public List<DigitalOB> Entries { get; set; } = new();

        [BindProperty(SupportsGet = true)] public string? FilterPriority { get; set; }
        [BindProperty(SupportsGet = true)] public int? FilterSiteId { get; set; }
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
            // Supervisors get the simplified view (guards on site / site incidents / assigned to me).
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

            if (!await Security_firm_project.Services.SupervisorScope.CanSeeSiteAsync(_context, User, NewEntry.SiteId)) return Forbid();
            NewEntry.Timestamp = DateTime.UtcNow;
            if (User.IsInRole("Guard"))
            {
                // Guards never choose the shift: their open check-in's shift, else the shift clock right now.
                NewEntry.Shift = await GuardShiftAsync(NewEntry.GuardId);
            }
            else if (NewEntry.Shift is not ("Day" or "Night")) NewEntry.Shift = "Day";
            SanitizeNewEntry(NewEntry, User);

            // â”€â”€ Incident Photo Processing (File upload or live camera capture) â”€â”€
            if (IncidentPhoto != null && IncidentPhoto.Length > 0)
            {
                var allowedExts = new[] { ".jpg", ".jpeg", ".png", ".webp" };
                var ext = Path.GetExtension(IncidentPhoto.FileName).ToLowerInvariant();
                if (string.IsNullOrEmpty(ext) || !allowedExts.Contains(ext)) ext = ".jpg";
                if (IncidentPhoto.Length <= 10 * 1024 * 1024)
                {
                    var fileName = $"incident_{KenyaTime.Now():yyyyMMddHHmmss}_{Guid.NewGuid():N}{ext}";
                    var folder = _uploads.GetSubdirectory("incidents");
                    Directory.CreateDirectory(folder);
                    var filePath = Path.Combine(folder, fileName);

                    await using (var fs = System.IO.File.Create(filePath))
                        await IncidentPhoto.CopyToAsync(fs);

                    NewEntry.PhotoPath = $"uploads/incidents/{fileName}";
                }
            }
            else if (!string.IsNullOrWhiteSpace(IncidentPhotoBase64))
            {
                try
                {
                    var base64Data = IncidentPhotoBase64;
                    var commaIdx = base64Data.IndexOf(',');
                    if (commaIdx >= 0) base64Data = base64Data.Substring(commaIdx + 1);

                    var bytes = Convert.FromBase64String(base64Data);
                    if (bytes.Length > 0 && bytes.Length <= 10 * 1024 * 1024)
                    {
                        var fileName = $"incident_{KenyaTime.Now():yyyyMMddHHmmss}_{Guid.NewGuid():N}.jpg";
                        var folder = _uploads.GetSubdirectory("incidents");
                        Directory.CreateDirectory(folder);
                        var filePath = Path.Combine(folder, fileName);

                        await System.IO.File.WriteAllBytesAsync(filePath, bytes);
                        NewEntry.PhotoPath = $"uploads/incidents/{fileName}";
                    }
                }
                catch
                {
                    // Ignore malformed base64 data
                }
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
            e.Status = "Open";
            e.Priority = CriticalIncidents.Priorities.FirstOrDefault(p => string.Equals(p, e.Priority, StringComparison.OrdinalIgnoreCase)) ?? "Low";
            e.ResolutionNotes = null; e.ResolvedAt = null; e.ResolvedBy = null; e.ResolutionPhotoPath = null;
            e.VerificationStatus = null; e.VerifiedBy = null; e.VerifiedAt = null; e.VerificationNote = null; e.FollowUpDueAt = null; e.OverdueNotifiedAt = null; e.ReopenCount = 0;
            e.AcknowledgedBy = null; e.AcknowledgedAt = null; e.CriticalAlertedAt = null; e.CriticalEscalatedAt = null; e.LastAdminActionAt = null;
            e.ReadyForReviewBy = null; e.ReadyForReviewAt = null; e.RecommendedResolveBy = null; e.RecommendedResolveAt = null; e.RecommendedResolveNote = null;
            e.AssignedGuardId = null; e.GuardStatus = null; e.GuardAssignedBy = null; e.GuardAssignedAt = null; e.GuardResolutionNote = null; e.GuardResolvedAt = null;
            e.EscalatedToAdminAt = null; e.EscalatedBy = null; e.EscalationNote = null; e.HandlingInstructions = null;
            if (!user.IsInRole("Admin")) { e.AssignedAdmin = null; e.AssignedSupervisor = null; }
        }

        public async Task<IActionResult> OnPostDeleteAsync(int id)
        {
            if (!User.IsInRole("Admin"))
            {
                IsSuccess = false;
                StatusMessage = "Only an Admin can delete an OB entry.";
                return RedirectToPage();
            }
            var entry = await _context.DigitalOB.FindAsync(id);
            if (entry != null)
            {
                if (!string.IsNullOrEmpty(entry.VoiceNotePath))
                {
                    var filePath = Path.Combine(_uploads.UploadsRoot, entry.VoiceNotePath.Replace("uploads/", "", StringComparison.OrdinalIgnoreCase).TrimStart('/').Replace('/', Path.DirectorySeparatorChar));
                    if (System.IO.File.Exists(filePath))
                        System.IO.File.Delete(filePath);
                }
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

            var entry = await _context.DigitalOB.FindAsync(AssignId);
            if (entry == null)
            {
                IsSuccess = false;
                StatusMessage = "Entry not found.";
                return RedirectToPage();
            }
            if (string.Equals(entry.Status, "Resolved", StringComparison.OrdinalIgnoreCase))
            {
                IsSuccess = false;
                StatusMessage = $"OB #{entry.Id} is already resolved. Reopen it before changing assignment.";
                return RedirectToPage();
            }

            entry.AssignedSupervisor = string.IsNullOrWhiteSpace(AssignSupervisor) ? null : AssignSupervisor;
            entry.AssignedAdmin = string.IsNullOrWhiteSpace(AssignAdmin) ? null : AssignAdmin;
            entry.Status = entry.AssignedSupervisor == null && entry.AssignedAdmin == null ? "Open" : "Assigned";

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

            var entry = await _context.DigitalOB.FindAsync(ResolveId);
            if (entry == null)
            {
                IsSuccess = false;
                StatusMessage = "Entry not found.";
                return RedirectToPage();
            }
            if (string.Equals(entry.Status, "Resolved", StringComparison.OrdinalIgnoreCase))
            {
                IsSuccess = false;
                StatusMessage = $"OB #{entry.Id} was already resolved.";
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
            var (photo, photoErr) = await IncidentVerification.SavePhotoAsync(_uploads, resolutionPhoto);
            if (photoErr != null)
            {
                IsSuccess = false;
                StatusMessage = photoErr;
                return RedirectToPage();
            }
            var now = DateTime.UtcNow;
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
                    .SetProperty(d => d.ResolutionPhotoPath, d => photo ?? d.ResolutionPhotoPath));
            if (rows == 0)
            {
                IsSuccess = false;
                StatusMessage = $"OB #{entry.Id} was resolved by someone else just now.";
                return RedirectToPage();
            }
            entry.ResolutionNotes = notes; entry.Status = "Resolved"; entry.ResolvedAt = now;
            IncidentVerification.MarkResolved(entry, by, now, photo);
            CriticalIncidents.AdminActed(User, entry);
            await CriticalIncidents.AddTimelineAsync(_context, entry, by, CriticalIncidents.RoleOf(User), "Resolved", notes, photo);
            IncidentVerification.Audit(_context, by, "Resolve OB entry", $"OB #{entry.Id} resolved (pending verification){(photo != null ? ", proof photo attached" : "")}: {notes}");
            await _context.SaveChangesAsync();
            await _context.Entry(entry).Reference(x => x.Site).LoadAsync();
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

            var entry = await _context.DigitalOB.FindAsync(id);
            if (entry != null)
            {
                entry.Status = string.IsNullOrWhiteSpace(entry.AssignedSupervisor) && string.IsNullOrWhiteSpace(entry.AssignedAdmin)
                    ? "Open" : "Assigned";
                entry.ResolvedAt = null;
                if (entry.VerificationStatus == IncidentVerification.Pending) entry.VerificationStatus = null;
                CriticalIncidents.AdminActed(User, entry);
                await CriticalIncidents.AddTimelineAsync(_context, entry, CurrentGuardId, CriticalIncidents.RoleOf(User), "Reopened", "Reopened.");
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
                .Where(a => a.CheckOutTimestamp == null && a.Timestamp >= since && a.GuardId.ToLower() == key)
                .OrderByDescending(a => a.Timestamp).Select(a => a.Shift).FirstOrDefaultAsync();
            if (open is "Day" or "Night") { GuardShiftLabel = open + " shift (from your check-in)"; return open; }
            var cur = await ShiftResolver.ResolveForOrgAsync(_context, await ShiftResolver.ResolveOrgIdAsync(_context, User));
            // DigitalOB.Shift is Day/Night only: map custom shift names onto the nearest of the two.
            var name = cur.Name.Contains("Night", StringComparison.OrdinalIgnoreCase) ? "Night"
                     : cur.Name.Contains("Day", StringComparison.OrdinalIgnoreCase) ? "Day"
                     : (cur.Start >= new TimeSpan(18, 0, 0) || cur.Start < new TimeSpan(6, 0, 0) ? "Night" : "Day");
            GuardShiftLabel = cur.Label;
            return name;
        }

        private async Task LoadAsync()
        {
            var sitesQ = await Security_firm_project.Services.SupervisorScope.ApplyAsync(_context, User, _context.Site.Include(s => s.Zone));
            var sites = await sitesQ.OrderBy(s => s.Name).ToListAsync();
            SiteList = new SelectList(sites, "Id", "Name");
            FilterSites = sites;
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

            var q = await GuardIncidentScope.ApplyAsync(_context, User, _context.DigitalOB.Include(d => d.Site).AsQueryable());
            if (!string.IsNullOrEmpty(FilterPriority)) q = q.Where(d => d.Priority == FilterPriority);
            if (FilterSiteId.HasValue) q = q.Where(d => d.SiteId == FilterSiteId.Value);
            if (!string.IsNullOrEmpty(FilterEntryType)) q = q.Where(d => d.EntryType == FilterEntryType);

            Entries = await q.OrderByDescending(d => d.Timestamp).Take(50).ToListAsync();
        }
    }
}
