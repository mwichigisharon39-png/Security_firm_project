using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.AspNetCore.Mvc.Rendering;
using Microsoft.EntityFrameworkCore;
using Security_firm_project.Data;
using Security_firm_project.Models;
using Security_firm_project.Services;
using System.Security.Claims;

namespace Security_firm_project.Pages.AttendancePages
{
    /// <summary>
    /// Dedicated Guard check-in + photo/geofence verification page.
    /// </summary>
    [Authorize(Roles = "Admin, Supervisor, Guard")]
    public class CheckInModel : PageModel
    {
        private readonly Security_firm_projectContext _context;
        private readonly IGeofenceService _geofenceService;
        private readonly IUploadStorage _uploads;

        public CheckInModel(
            Security_firm_projectContext context,
            IGeofenceService geofenceService,
            IUploadStorage uploads)
        {
            _context = context;
            _geofenceService = geofenceService;
            _uploads = uploads;
        }

        [BindProperty] public Attendance CheckInForm { get; set; } = default!;
        [BindProperty] public string? PhotoBase64 { get; set; }

        public SelectList SiteList { get; set; } = default!;
        public int? AssignedSiteId { get; set; }
        public string? AssignedSiteName { get; set; }
        public List<Attendance> TodayAttendance { get; set; } = new();

        [TempData] public string StatusMessage { get; set; } = string.Empty;
        [TempData] public bool IsSuccess { get; set; }

        public string GuardId => User.FindFirstValue(ClaimTypes.Name) ?? "Unknown";

        public async Task OnGetAsync()
        {
            await LoadDataAsync();
        }

        public async Task<IActionResult> OnPostAsync()
        {
            var site = await _context.Site.FindAsync(CheckInForm.SiteId);
            if (site == null)
            {
                StatusMessage = "Selected site not found.";
                IsSuccess = false;
                await LoadDataAsync();
                return Page();
            }

            double distance = _geofenceService.CalculateDistanceMeters(
                site.Latitude, site.Longitude,
                CheckInForm.Latitude, CheckInForm.Longitude);

            var zone = _geofenceService.ClassifyZone(
                site.Latitude, site.Longitude,
                CheckInForm.Latitude, CheckInForm.Longitude,
                site.GeofenceRadiusMeters, site.GeofenceBufferMeters);

            // Always persist the canonical username so email/phone login never splits attendance.
            CheckInForm.GuardId = await GuardIdentity.ResolveCanonicalGuardIdAsync(_context, GuardId);
            CheckInForm.Timestamp = DateTime.UtcNow;
            CheckInForm.IsWithinGeofence = zone != GeofenceZone.Outside;
            if (string.IsNullOrWhiteSpace(CheckInForm.Shift)) CheckInForm.Shift = "Day";

            string? savedPhotoPath = null;
            // Always write into the canonical project wwwroot/uploads/attendance (see UploadStorage).
            var uploadDir = _uploads.GetSubdirectory("attendance");

            if (!Directory.Exists(uploadDir))
            {
                Directory.CreateDirectory(uploadDir);
            }

            var safeGuardId = string.Join("_", GuardId.Split(Path.GetInvalidFileNameChars()));

            if (!string.IsNullOrWhiteSpace(PhotoBase64) && PhotoBase64.Contains("base64,", StringComparison.Ordinal))
            {
                try
                {
                    var base64Data = PhotoBase64.Substring(PhotoBase64.IndexOf("base64,", StringComparison.Ordinal) + 7);
                    var imageBytes = Convert.FromBase64String(base64Data);
                    // Reject blank/tiny placeholders (classic 1x1 JPEG is ~70 bytes) and non-JPEG payloads.
                    var isJpeg = imageBytes.Length >= 800
                                 && imageBytes[0] == 0xFF && imageBytes[1] == 0xD8;
                    if (isJpeg)
                    {
                        var fileName = $"guard_{safeGuardId}_{DateTime.UtcNow:yyyyMMdd_HHmmss}_{Guid.NewGuid().ToString("N")[..6]}.jpg";
                        var fullPath = Path.Combine(uploadDir, fileName);
                        await System.IO.File.WriteAllBytesAsync(fullPath, imageBytes);
                        // Verify bytes landed on disk before linking PhotoPath.
                        if (System.IO.File.Exists(fullPath) && new FileInfo(fullPath).Length >= 800)
                        {
                            savedPhotoPath = $"/uploads/attendance/{fileName}";
                        }
                    }
                }
                catch
                {
                    // Ignore photo save exception — check-in still records without photo.
                }
            }

            CheckInForm.PhotoPath = savedPhotoPath;

            _context.Attendance.Add(CheckInForm);
            await _context.SaveChangesAsync();

            var photoVerifiedNote = !string.IsNullOrEmpty(savedPhotoPath) ? " with site photo verified" : "";

            IsSuccess = zone != GeofenceZone.Outside;
            StatusMessage = zone switch
            {
                GeofenceZone.WithinBase =>
                    $"✓ Check-in recorded{photoVerifiedNote} — within base zone ({Math.Round(distance, 1)} m, limit {site.GeofenceRadiusMeters} m).",
                GeofenceZone.WithinBuffer =>
                    $"⚠ Check-in recorded{photoVerifiedNote} — within tolerance buffer ({Math.Round(distance, 1)} m, base {site.GeofenceRadiusMeters} m + buffer {site.GeofenceBufferMeters} m).",
                _ =>
                    $"✗ Check-in recorded{photoVerifiedNote} — OUTSIDE geofence ({Math.Round(distance, 1)} m, effective limit {site.EffectiveRadiusMeters} m)."
            };

            return RedirectToPage();
        }

        public async Task<IActionResult> OnPostCheckOutAsync(int id)
        {
            var att = await _context.Attendance.FirstOrDefaultAsync(a => a.Id == id);

            var gIdLower = GuardId.ToLower();
            var gEmailLower = gIdLower.Contains("@") ? gIdLower : gIdLower + "@security.com";
            var canonical = (await GuardIdentity.ResolveCanonicalGuardIdAsync(_context, GuardId) ?? GuardId).ToLower();

            var owns = att != null && !string.IsNullOrEmpty(att.GuardId)
                && (att.GuardId.ToLower() == gIdLower || att.GuardId.ToLower() == gEmailLower || att.GuardId.ToLower() == canonical);

            if (att == null || !owns)
            {
                IsSuccess = false;
                StatusMessage = "Check-in not found for this guard.";
                return RedirectToPage();
            }

            if (att.CheckOutTimestamp != null)
            {
                IsSuccess = false;
                StatusMessage = $"Already checked out at {att.CheckOutTimestamp.Value.ToLocalTime().ToString("HH:mm")}.";
                return RedirectToPage();
            }

            // System auto-picks the check-out time — the guard never enters it.
            att.CheckOutTimestamp = DateTime.UtcNow;
            await _context.SaveChangesAsync();

            IsSuccess = true;
            StatusMessage = $"✓ Checked out at {att.CheckOutTimestamp.Value.ToLocalTime().ToString("HH:mm")}.";
            return RedirectToPage();
        }

        private async Task LoadDataAsync()
        {
            var sites = await _context.Site.ToListAsync();

            var gId = GuardId.ToLower();
            var gEmail = gId.Contains("@") ? gId : gId + "@security.com";

            var guardUser = await _context.Users.FirstOrDefaultAsync(u =>
                u.Role == "Guard" && (
                    (u.Username != null && u.Username.ToLower() == gId) ||
                    (u.Email != null && u.Email.ToLower() == gId) ||
                    (u.Email != null && u.Email.ToLower() == gEmail)
                )
            );

            if (guardUser != null && !string.IsNullOrWhiteSpace(guardUser.AssignedSite))
            {
                var matchedSite = sites.FirstOrDefault(s =>
                    string.Equals(s.Name, guardUser.AssignedSite, StringComparison.OrdinalIgnoreCase));

                if (matchedSite != null)
                {
                    AssignedSiteId = matchedSite.Id;
                    AssignedSiteName = matchedSite.Name;
                }
            }

            SiteList = new SelectList(sites, "Id", "Name", AssignedSiteId);

            var gIdLower = GuardId.ToLower();
            var gEmailLower = gIdLower.Contains("@") ? gIdLower : gIdLower + "@security.com";

            TodayAttendance = await _context.Attendance
                .Include(a => a.Site)
                .Where(a => a.GuardId.ToLower() == gIdLower || a.GuardId.ToLower() == gEmailLower)
                .OrderByDescending(a => a.Timestamp)
                .Take(10)
                .ToListAsync();
        }
    }
}
