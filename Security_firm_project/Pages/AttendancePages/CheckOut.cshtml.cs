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
    ///  - Closes the guard's most recent OPEN check-in (no CheckOutTimestamp), at any age.
    ///  - No open check-in  -> blocked ("check in first").
    ///  - Already checked out -> blocked ("already checked out at <date> <time>").
    ///  - A check-in older than 24 hours can still be closed, but the long shift is flagged for admin.
    ///  - Records the server time only (no GPS, photo or geofence check at check-out; check-in keeps those).
    /// </summary>
    [Authorize(Roles = "Admin, Supervisor, Guard")]
    public class CheckOutModel : PageModel
    {
        /// <summary>Shifts longer than this are still closable by the guard, but flagged as an anomaly.</summary>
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

        public Attendance? OpenCheckIn { get; set; }
        public Attendance? LastClosed { get; set; }
        public List<Attendance> RecentAttendance { get; set; } = new();

        [TempData] public string StatusMessage { get; set; } = string.Empty;
        [TempData] public bool IsSuccess { get; set; }

        public string GuardId => User.FindFirstValue(ClaimTypes.Name) ?? "Unknown";

        /// <summary>Handover gate for a guard with an open check-in (Message set = check-out is locked).</summary>
        public ShiftHandoverService.Gate? HandoverGate { get; set; }

        public async Task OnGetAsync()
        {
            await LoadDataAsync();
            if (OpenCheckIn != null && User.IsInRole("Guard") && !User.IsInRole("Admin") && !User.IsInRole("Supervisor"))
                HandoverGate = await ShiftHandoverService.CheckOutGateAsync(_context, HttpContext.RequestServices.GetService<IConfiguration>(), OpenCheckIn);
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

            // Check-out is a simple confirmation: no GPS, no photo, no geofence check (check-in keeps those).
            var att = OpenCheckIn;

            // Shift handover must be submitted first (guards only; setting Handover:RequiredBeforeCheckOut).
            if (User.IsInRole("Guard") && !User.IsInRole("Admin") && !User.IsInRole("Supervisor"))
            {
                var gate = await ShiftHandoverService.CheckOutGateAsync(_context, HttpContext.RequestServices.GetService<IConfiguration>(), att);
                if (gate.Message != null)
                {
                    IsSuccess = false;
                    StatusMessage = gate.Message;
                    return gate.NeedsSubmit ? RedirectToPage("/Handovers/Submit") : RedirectToPage();
                }
            }
            var now = DateTime.UtcNow;
            var property = att.Property ?? (att.PropertyId.HasValue ? await _context.Properties.FindAsync(att.PropertyId.Value) : null);

            // Only close it if still open (guards against a double-submit racing in).
            var rows = await _context.Attendance
                .Where(a => a.Id == att.Id && a.CheckOutTimestamp == null)
                .ExecuteUpdateAsync(s => s.SetProperty(a => a.CheckOutTimestamp, now).SetProperty(a => a.ExtraMinutes, OnDuty.ExtraMinutesAt(att, now)));

            if (rows == 0)
            {
                IsSuccess = false;
                StatusMessage = "This shift was already checked out. Check in again to start a new shift.";
                return RedirectToPage();
            }

            AuditTrail.Add(_context, "Attendance", "Check-out", GuardId,
                $"Property: {property?.Name ?? "property"}", "Success", property?.OrganizationId, att.PropertyId);
            await _context.SaveChangesAsync();

            await ShiftHandoverService.OnGuardCheckedOutAsync(_context, HttpContext.RequestServices.GetRequiredService<ILogger<CheckOutModel>>(), att.Id, now);

            var worked = now - att.Timestamp;
            var extra = OnDuty.ExtraMinutesAt(att, now);
            // NAN-43: flagged when over 24h without an approved extension, or past the company maximum.
            var org = property != null ? await _context.Organizations.AsNoTracking().FirstOrDefaultAsync(o => o.Id == property.OrganizationId) : null;
            var longShift = worked > TimeSpan.FromHours(OnDuty.MaxHours(org)) || (att.ExtendedUntilUtc == null && worked > MaxShiftLength);
            IsSuccess = !longShift;
            StatusMessage = $"Checked out at {now.ToLocalTime():dd MMM HH:mm} from {property?.Name ?? "your property"}. " +
                            $"Time on shift: {FormatDuration(worked)}" +
                            (extra > 0 ? $" ({FormatDuration(TimeSpan.FromMinutes(extra))} extra{(att.ExtendedUntilUtc != null ? ", approved by " + att.ExtendedBy : ", not approved")})." : ".") +
                            (longShift ? " This is longer than allowed, so it has been flagged for admin review — please confirm the times with your supervisor." : "") +
                            "";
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
            if (LastClosed == null)
                return "No open check-in found. Check in first, then you can check out at the end of your shift.";
            if (LastClosed.CheckOutByAdmin)
                return $"Your last shift (checked in {LastClosed.Timestamp.ToLocalTime():dd MMM HH:mm}) was already closed by an admin at " +
                       $"{LastClosed.CheckOutTimestamp!.Value.ToLocalTime():dd MMM HH:mm}. Check in again to start a new shift.";
            return $"You already checked out at {LastClosed.CheckOutTimestamp!.Value.ToLocalTime():dd MMM HH:mm} " +
                   $"(checked in {LastClosed.Timestamp.ToLocalTime():dd MMM HH:mm}). Check in again to start a new shift.";
        }

        private async Task LoadDataAsync()
        {
            var gIdLower = GuardId.ToLower();
            var gEmailLower = gIdLower.Contains("@") ? gIdLower : gIdLower + "@security.com";
            var canonicalLower = (await GuardIdentity.ResolveCanonicalGuardIdAsync(_context, GuardId) ?? GuardId).ToLower();

            var mine = _context.Attendance
                .Include(a => a.Property)
                .Where(a =>
                    a.GuardId.ToLower() == gIdLower ||
                    a.GuardId.ToLower() == gEmailLower ||
                    a.GuardId.ToLower() == canonicalLower);

            RecentAttendance = await mine.OrderByDescending(a => a.Timestamp).Take(10).ToListAsync();

            // Search past the 10-row display window: an open shift must stay closable no matter how
            // many newer closed rows sit above it.
            OpenCheckIn = await mine
                .Where(a => a.CheckOutTimestamp == null)
                .OrderByDescending(a => a.Timestamp)
                .FirstOrDefaultAsync();
            LastClosed = await mine
                .Where(a => a.CheckOutTimestamp != null)
                .OrderByDescending(a => a.Timestamp)
                .FirstOrDefaultAsync();
        }
    }
}
