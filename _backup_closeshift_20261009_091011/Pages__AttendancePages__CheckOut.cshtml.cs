using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;
using Security_firm_project.Data;
using Security_firm_project.Models;
using Security_firm_project.Services;
using System.Security.Claims;

namespace Security_firm_project.Pages.AttendancePages
{
    /// <summary>
    /// Dedicated Guard check-out page (sits under Check-In in the guard nav).
    /// Rules:
    ///  - Closes the guard's most recent OPEN check-in (no CheckOutTimestamp) from the last 24 hours.
    ///  - No open check-in  -> blocked ("check in first").
    ///  - Already checked out -> blocked ("already checked out at HH:mm").
    ///  - Records server time, GPS, geofence result against the check-in site, and an optional photo.
    /// </summary>
    [Authorize(Roles = "Admin, Supervisor, Guard")]
    public class CheckOutModel : PageModel
    {
        /// <summary>A check-in older than this without a check-out is treated as a missed check-out.</summary>
        public static readonly TimeSpan MaxShiftLength = TimeSpan.FromHours(24);

        private readonly Security_firm_projectContext _context;
        private readonly IGeofenceService _geofenceService;
        private readonly IUploadStorage _uploads;

        public CheckOutModel(
            Security_firm_projectContext context,
            IGeofenceService geofenceService,
            IUploadStorage uploads)
        {
            _context = context;
            _geofenceService = geofenceService;
            _uploads = uploads;
        }

        [BindProperty] public double? Latitude { get; set; }
        [BindProperty] public double? Longitude { get; set; }
        [BindProperty] public string? PhotoBase64 { get; set; }

        public Attendance? OpenCheckIn { get; set; }
        public Attendance? LastClosed { get; set; }
        public Attendance? StaleOpen { get; set; }
        public List<Attendance> RecentAttendance { get; set; } = new();

        [TempData] public string StatusMessage { get; set; } = string.Empty;
        [TempData] public bool IsSuccess { get; set; }

        public string GuardId => User.FindFirstValue(ClaimTypes.Name) ?? "Unknown";

        public async Task OnGetAsync()
        {
            await LoadDataAsync();
        }

        public async Task<IActionResult> OnPostAsync()
        {
            await LoadDataAsync();

            if (OpenCheckIn == null)
            {
                IsSuccess = false;
                StatusMessage = BuildNoOpenCheckInMessage();
                return RedirectToPage();
            }

            if (Latitude == null || Longitude == null || (Latitude == 0 && Longitude == 0))
            {
                IsSuccess = false;
                StatusMessage = "Location is required to check out. Tap GPS (or enter your coordinates) and try again.";
                return RedirectToPage();
            }

            var att = OpenCheckIn;
            var now = DateTime.UtcNow;

            // Geofence against the site the guard checked in at.
            string zoneNote = "";
            bool? within = null;
            var site = att.Site ?? (att.SiteId.HasValue ? await _context.Site.FindAsync(att.SiteId.Value) : null);
            if (site != null)
            {
                var distance = _geofenceService.CalculateDistanceMeters(
                    site.Latitude, site.Longitude, Latitude.Value, Longitude.Value);
                var zone = _geofenceService.ClassifyZone(
                    site.Latitude, site.Longitude, Latitude.Value, Longitude.Value,
                    site.GeofenceRadiusMeters, site.GeofenceBufferMeters);
                within = zone != GeofenceZone.Outside;
                zoneNote = zone switch
                {
                    GeofenceZone.WithinBase => $" Within site geofence ({Math.Round(distance, 1)} m).",
                    GeofenceZone.WithinBuffer => $" Within tolerance buffer ({Math.Round(distance, 1)} m).",
                    _ => $" Note: you were OUTSIDE the site geofence ({Math.Round(distance, 1)} m, limit {site.EffectiveRadiusMeters} m) — this is flagged for admin."
                };
            }

            // Optional verification photo → canonical project wwwroot/uploads/attendance (never bin).
            string? savedPhotoPath = null;
            if (!string.IsNullOrWhiteSpace(PhotoBase64) && PhotoBase64.Contains("base64,", StringComparison.Ordinal))
            {
                try
                {
                    var uploadDir = _uploads.GetSubdirectory("attendance");
                    if (!Directory.Exists(uploadDir)) Directory.CreateDirectory(uploadDir);
                    var bytes = Convert.FromBase64String(PhotoBase64.Substring(PhotoBase64.IndexOf("base64,", StringComparison.Ordinal) + 7));
                    if (bytes.Length >= 800 && bytes[0] == 0xFF && bytes[1] == 0xD8)
                    {
                        var safeGuardId = string.Join("_", att.GuardId.Split(Path.GetInvalidFileNameChars()));
                        var fileName = $"checkout_{safeGuardId}_{now:yyyyMMdd_HHmmss}_{Guid.NewGuid().ToString("N")[..6]}.jpg";
                        var fullPath = Path.Combine(uploadDir, fileName);
                        await System.IO.File.WriteAllBytesAsync(fullPath, bytes);
                        if (System.IO.File.Exists(fullPath) && new FileInfo(fullPath).Length >= 800)
                            savedPhotoPath = $"/uploads/attendance/{fileName}";
                    }
                }
                catch
                {
                    // Photo is optional for check-out; never block the check-out on a photo failure.
                }
            }

            // Only close it if still open (guards against a double-submit racing in).
            var rows = await _context.Attendance
                .Where(a => a.Id == att.Id && a.CheckOutTimestamp == null)
                .ExecuteUpdateAsync(s => s
                    .SetProperty(a => a.CheckOutTimestamp, now)
                    .SetProperty(a => a.CheckOutLatitude, Latitude)
                    .SetProperty(a => a.CheckOutLongitude, Longitude)
                    .SetProperty(a => a.CheckOutWithinGeofence, within)
                    .SetProperty(a => a.CheckOutPhotoPath, savedPhotoPath));

            if (rows == 0)
            {
                IsSuccess = false;
                StatusMessage = "This shift was already checked out. Check in again to start a new shift.";
                return RedirectToPage();
            }

            var worked = now - att.Timestamp;
            IsSuccess = within != false;
            StatusMessage = $"Checked out at {now.ToLocalTime():HH:mm} from {site?.Name ?? "your site"}. " +
                            $"Time on shift: {FormatDuration(worked)}." +
                            (savedPhotoPath != null ? " Photo saved." : "") + zoneNote;
            return RedirectToPage();
        }

        public static string FormatDuration(TimeSpan? span)
        {
            if (span == null) return "—";
            var mins = Math.Max(0, (int)Math.Round(span.Value.TotalMinutes));
            return $"{mins / 60}h {mins % 60}m";
        }

        private string BuildNoOpenCheckInMessage()
        {
            if (LastClosed != null && (StaleOpen == null || LastClosed.Timestamp >= StaleOpen.Timestamp))
                return $"You already checked out at {LastClosed.CheckOutTimestamp!.Value.ToLocalTime():HH:mm} " +
                       $"(checked in {LastClosed.Timestamp.ToLocalTime():dd MMM HH:mm}). Check in again to start a new shift.";
            if (StaleOpen != null)
                return $"Your last check-in ({StaleOpen.Timestamp.ToLocalTime():dd MMM HH:mm}) is older than 24 hours and can no longer be checked out. Check in for your current shift first, or ask an admin to close the old one.";
            return "No open check-in found. Check in first, then you can check out at the end of your shift.";
        }

        private async Task LoadDataAsync()
        {
            var gIdLower = GuardId.ToLower();
            var gEmailLower = gIdLower.Contains("@") ? gIdLower : gIdLower + "@security.com";
            var canonicalLower = (await GuardIdentity.ResolveCanonicalGuardIdAsync(_context, GuardId) ?? GuardId).ToLower();

            RecentAttendance = await _context.Attendance
                .Include(a => a.Site)
                .Where(a =>
                    a.GuardId.ToLower() == gIdLower ||
                    a.GuardId.ToLower() == gEmailLower ||
                    a.GuardId.ToLower() == canonicalLower)
                .OrderByDescending(a => a.Timestamp)
                .Take(10)
                .ToListAsync();

            var cutoff = DateTime.UtcNow - MaxShiftLength;
            OpenCheckIn = RecentAttendance.FirstOrDefault(a => a.CheckOutTimestamp == null && a.Timestamp >= cutoff);
            StaleOpen = RecentAttendance.FirstOrDefault(a => a.CheckOutTimestamp == null && a.Timestamp < cutoff);
            LastClosed = RecentAttendance.FirstOrDefault(a => a.CheckOutTimestamp != null);
        }
    }
}
