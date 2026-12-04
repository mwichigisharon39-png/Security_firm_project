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
    /// Supports self-checkin by Guards, and supervisor check-in where the supervisor
    /// enters the guard's credentials to verify and record attendance.
    /// </summary>
    [Authorize(Roles = "Admin, Supervisor, Guard")]
    public class CheckInModel : PageModel
    {
        private readonly Security_firm_projectContext _context;
        private readonly IGeofenceService _geofenceService;
        private readonly IUploadStorage _uploads;
        private readonly IUserAuthService _authService;

        public CheckInModel(
            Security_firm_projectContext context,
            IGeofenceService geofenceService,
            IUploadStorage uploads,
            IUserAuthService authService)
        {
            _context = context;
            _geofenceService = geofenceService;
            _uploads = uploads;
            _authService = authService;
        }

        public bool IsSupervisorOrAdmin => User.IsInRole("Supervisor") || User.IsInRole("Admin");

        /// <summary>NAN-42: the only fields a guard may post for a check-in. Id, guard, time, shift, photo and every check-out field are set by the server.</summary>
        public class CheckInInput
        {
            public int? PropertyId { get; set; }
            public double Latitude { get; set; }
            public double Longitude { get; set; }
        }

        [BindProperty] public CheckInInput CheckInForm { get; set; } = new();
        [BindProperty] public string? PhotoBase64 { get; set; }

        /// <summary>
        /// The guard's own shift choice, or fallback to the shift clock if no choice made.
        /// </summary>
        [BindProperty] public string? ChosenShift { get; set; }

        /// <summary>Guard credential (username, ID, or email) entered by the supervisor.</summary>
        [BindProperty] public string? GuardCredential { get; set; }

        /// <summary>Guard credential (phone number) entered by the supervisor.</summary>
        [BindProperty] public string? GuardPhone { get; set; }

        public List<User> AvailableGuards { get; set; } = new();

        public SelectList PropertyList { get; set; } = default!;
        public int? AssignedPropertyId { get; set; }
        public string? AssignedPropertyName { get; set; }
        public List<Attendance> TodayAttendance { get; set; } = new();

        /// <summary>Open check-in from the last 24 h (blocks a new check-in until checked out).</summary>
        public Attendance? OpenCheckIn { get; set; }

        /// <summary>Open check-in older than 24 h: treated as stale (does not block), left for admin to close.</summary>
        public Attendance? StaleOpenCheckIn { get; set; }

        /// <summary>Shift the org's shift clock says is running now; pre-selects the form and names the fallback.</summary>
        public ShiftResolver.CurrentShift? CurrentShift { get; set; }

        /// <summary>NAN-43: how long before a rostered shift starts a guard may check in.</summary>
        public static readonly TimeSpan EarlyRosterWindow = TimeSpan.FromMinutes(60);

        public sealed class RosterPick
        {
            public string? Shift { get; set; }
            /// <summary>EAT roster date of the picked row (the day the shift STARTED; an overnight shift keeps the day before).</summary>
            public DateTime? RosterDate { get; set; }
            public string? Block { get; set; }
            public string? UpcomingShift { get; set; }
            public DateTime UpcomingStart { get; set; }
        }

        /// <summary>
        /// The shift this guard is rostered for at this property right now: a row whose interval contains <paramref name="nowEat"/>, else one
        /// starting within <see cref="EarlyRosterWindow"/>. Null when the guard has no roster row that applies (use the clock). A Block message
        /// is returned when the guard is rostered later today and it is too early to start.
        /// </summary>
        public static async Task<RosterPick?> RosterShiftAsync(Security_firm_projectContext db, int guardUserId, int propertyId, DateTime nowEat)
        {
            var today = nowEat.Date;
            var rows = await db.ShiftAssignments.AsNoTracking()
                .Where(r => r.GuardUserId == guardUserId && r.PropertyId == propertyId && r.Date >= today.AddDays(-1) && r.Date <= today).ToListAsync();
            if (rows.Count == 0) return null;
            var ivs = rows.Select(r => (Row: r, Iv: ShiftRoster.Interval(r.Date, r.StartTime, r.EndTime))).ToList();
            var running = ivs.Where(x => x.Iv.Start <= nowEat && nowEat < x.Iv.End).OrderBy(x => x.Iv.Start).FirstOrDefault();
            if (running.Row != null) return new RosterPick { Shift = running.Row.ShiftName, RosterDate = running.Row.Date.Date };
            // Late for a rostered shift that already started (less than 24h ago): keep that shift, never the clock.
            var late = ivs.Where(x => nowEat >= x.Iv.Start && nowEat < x.Iv.Start + TimeSpan.FromHours(24))
                .OrderByDescending(x => x.Iv.Start).FirstOrDefault();
            if (late.Row != null) return new RosterPick { Shift = late.Row.ShiftName, RosterDate = late.Row.Date.Date };
            var upcoming = ivs.Where(x => x.Iv.Start > nowEat).OrderBy(x => x.Iv.Start).FirstOrDefault();
            if (upcoming.Row == null) return null;
            var opens = upcoming.Iv.Start - EarlyRosterWindow;
            if (nowEat >= opens) return new RosterPick { Shift = upcoming.Row.ShiftName, RosterDate = upcoming.Row.Date.Date };
            return new RosterPick
            {
                UpcomingShift = upcoming.Row.ShiftName, UpcomingStart = upcoming.Iv.Start,
                Block = $"You are rostered for the {upcoming.Row.ShiftName} shift ({upcoming.Iv.Start:HH:mm}-{upcoming.Iv.End:HH:mm}) at this property. " +
                        $"Check-in opens at {opens:HH:mm} (up to {(int)EarlyRosterWindow.TotalMinutes} minutes before the shift starts). Please check in then, or ask your supervisor if you were asked to start earlier."
            };
        }

        [TempData] public bool ShowCheckOutLink { get; set; }

        // Serialises the "is there an open shift?" check + insert so a double-submit can't create two open check-ins.
        private static readonly SemaphoreSlim CheckInGate = new(1, 1);

        [TempData] public string StatusMessage { get; set; } = string.Empty;
        [TempData] public bool IsSuccess { get; set; }

        public string GuardId => User.FindFirstValue(ClaimTypes.Name) ?? "Unknown";

        /// <summary>Supervisors (and site managers) check a guard in only through Assist check-in: own properties, rostered guards, GPS not typable.</summary>
        private bool SupervisorOnly => User.IsInRole("Supervisor") && !User.IsInRole("Admin");

        public async Task<IActionResult> OnGetAsync(string? guard)
        {
            if (SupervisorOnly) return Redirect("/Supervisor/AssistCheckIn");
            if (!string.IsNullOrWhiteSpace(guard))
            {
                GuardCredential = guard;
            }
            await LoadDataAsync(GuardCredential);
            return Page();
        }

        public async Task<IActionResult> OnGetLookupGuardAsync(string credential)
        {
            if (!IsSupervisorOrAdmin || SupervisorOnly || string.IsNullOrWhiteSpace(credential))
                return new JsonResult(new { success = false });

            var guard = await GuardIdentity.FindGuardAsync(_context, credential);
            if (guard == null)
                return new JsonResult(new { success = false, message = "Guard not found" });

            var properties = await _context.Properties.ToListAsync();
            int? propertyId = null;
            string? propertyName = null;
            if (guard.AssignedPropertyId != null)
            {
                var matched = properties.FirstOrDefault(s => s.Id == guard.AssignedPropertyId);
                if (matched != null)
                {
                    propertyId = matched.Id;
                    propertyName = matched.Name;
                }
            }

            var canonical = GuardIdentity.CanonicalId(guard);
            var gIdLower = canonical.ToLower();
            var open = await _context.Attendance
                .Include(a => a.Property).Where(OnDuty.Open())
                .Where(a => a.GuardId.ToLower() == gIdLower)
                .FirstOrDefaultAsync();

            return new JsonResult(new
            {
                success = true,
                guardId = canonical,
                username = guard.Username,
                phone = guard.PhoneNumber,
                assignedPropertyId = propertyId,
                assignedPropertyName = propertyName,
                hasOpenShift = open != null,
                openPropertyName = open?.Property?.Name,
                openSince = open?.Timestamp.ToLocalTime().ToString("dd MMM HH:mm")
            });
        }

        public async Task<IActionResult> OnPostAsync()
        {
            if (SupervisorOnly)
            {
                StatusMessage = "Use Assist check-in to check a guard in: only your own properties, guards rostered for this shift, and your phone's GPS.";
                IsSuccess = false;
                return Redirect("/Supervisor/AssistCheckIn");
            }
            await CheckInGate.WaitAsync();
            try
            {
                return await PostCheckInAsync();
            }
            finally
            {
                CheckInGate.Release();
            }
        }

        private async Task<IActionResult> PostCheckInAsync()
        {
            string targetGuardId;
            User? targetGuardUser = null;

            if (IsSupervisorOrAdmin)
            {
                if (string.IsNullOrWhiteSpace(GuardCredential))
                {
                    StatusMessage = "Please enter the guard's credentials (username, ID, or pick a guard).";
                    IsSuccess = false;
                    await LoadDataAsync();
                    return Page();
                }

                var trimmedCred = GuardCredential.Trim();
                var trimmedPhone = GuardPhone?.Trim();

                if (!string.IsNullOrWhiteSpace(trimmedPhone))
                {
                    targetGuardUser = await _authService.ValidateGuardAsync(trimmedCred, trimmedPhone);
                    if (targetGuardUser == null)
                    {
                        StatusMessage = $"Invalid guard credentials. The username '{trimmedCred}' and phone number do not match a registered guard.";
                        IsSuccess = false;
                        await LoadDataAsync(trimmedCred);
                        return Page();
                    }
                }
                else
                {
                    targetGuardUser = await GuardIdentity.FindGuardAsync(_context, trimmedCred);
                    if (targetGuardUser == null)
                    {
                        StatusMessage = $"Guard '{trimmedCred}' not found. Please verify the credentials.";
                        IsSuccess = false;
                        await LoadDataAsync();
                        return Page();
                    }
                }

                targetGuardId = GuardIdentity.CanonicalId(targetGuardUser);
            }
            else
            {
                targetGuardId = GuardId;
                targetGuardUser = await GuardIdentity.FindGuardAsync(_context, GuardId);
            }

            // Rule: one open shift at a time for THIS guard.
            await FindOpenCheckInsAsync(targetGuardId);
            if (OpenCheckIn != null)
            {
                IsSuccess = false;
                ShowCheckOutLink = true;
                StatusMessage = $"Guard '{targetGuardId}' is already checked in at {OpenCheckIn.Property?.Name ?? "their property"} since " +
                                $"{OpenCheckIn.Timestamp.ToLocalTime():dd MMM HH:mm}. Check out first before checking in again.";
                return RedirectToPage();
            }

            var property = await _context.Properties.FindAsync(CheckInForm.PropertyId);
            if (property != null && !_context.IsInCurrentTenant(property)) property = null;
            if (property == null)
            {
                StatusMessage = "Selected property not found.";
                IsSuccess = false;
                await LoadDataAsync(targetGuardId);
                return Page();
            }

            // Guards check in only at an allowed property (home, roster cover, emergency relief). The posted PropertyId is not trusted.
            if (!IsSupervisorOrAdmin && targetGuardUser != null
                && !await GuardDutyScope.MayUsePropertyAsync(_context, targetGuardUser, property.Id))
            {
                var assignedName = targetGuardUser.AssignedPropertyId is int assignedId
                    ? await _context.Properties.Where(p => p.Id == assignedId).Select(p => p.Name).FirstOrDefaultAsync() ?? "your assigned property"
                    : "your assigned property";
                StatusMessage = $"You can only check in at your assigned property ({assignedName}), not {property.Name}. Ask your supervisor if you have been moved.";
                IsSuccess = false;
                AuditTrail.Add(_context, "Attendance", "Check-in Refused", targetGuardId,
                    $"Property: {property.Name} | Not the assigned property ({assignedName})", "Failed", property.OrganizationId, property.Id);
                await _context.SaveChangesAsync();
                await LoadDataAsync(targetGuardId);
                return Page();
            }

            double distance = _geofenceService.CalculateDistanceMeters(
                property.Latitude, property.Longitude,
                CheckInForm.Latitude, CheckInForm.Longitude);

            var zone = _geofenceService.ClassifyZone(
                property.Latitude, property.Longitude,
                CheckInForm.Latitude, CheckInForm.Longitude,
                property.GeofenceRadiusMeters, property.GeofenceBufferMeters);

            var att = new Attendance { PropertyId = property.Id, Latitude = CheckInForm.Latitude, Longitude = CheckInForm.Longitude };

            // Always persist the canonical username so email/phone login never splits attendance.
            att.GuardId = await GuardIdentity.ResolveCanonicalGuardIdAsync(_context, targetGuardId);
            att.Timestamp = DateTime.UtcNow;
            att.IsWithinGeofence = zone != GeofenceZone.Outside;

            // Recompute at save time; guards never choose their shift (any posted value is ignored).
            CurrentShift = await ShiftResolver.ResolveForOrgAsync(_context, await ShiftResolver.ResolveOrgIdAsync(_context, User), ShiftResolver.EarlyCheckInTolerance, property.Id);
            if (!IsSupervisorOrAdmin) ChosenShift = null;
            var allowedShift = CurrentShift.AvailableShifts?.FirstOrDefault(s => string.Equals(s.Name, ChosenShift?.Trim(), StringComparison.OrdinalIgnoreCase))?.Name
                ?? (string.Equals(ChosenShift?.Trim(), CurrentShift.Name, StringComparison.OrdinalIgnoreCase) ? CurrentShift.Name : null); // only configured shifts, never a hard-coded Day/Night
            // NAN-43: the shift comes from the guard's roster when they have a row at this property (today, or yesterday's overnight shift that
            // is still running). Early check-in is allowed within EarlyRosterWindow of the start; earlier than that is refused with a clear
            // message. The clock decides only for an unrostered guard (or a supervisor/admin who explicitly picked the shift).
            var rosterPick = allowedShift == null && targetGuardUser != null
                ? await RosterShiftAsync(_context, targetGuardUser.Id, property.Id, PatrolService.ToEat(att.Timestamp))
                : null;
            if (rosterPick?.Block != null)
            {
                StatusMessage = rosterPick.Block;
                IsSuccess = false;
                AuditTrail.Add(_context, "Attendance", "Check-in Refused", targetGuardId,
                    $"Property: {property.Name} | Too early for rostered {rosterPick.UpcomingShift} shift ({rosterPick.UpcomingStart:HH:mm} EAT)", "Failed", property.OrganizationId, property.Id);
                await _context.SaveChangesAsync();
                await LoadDataAsync(targetGuardId);
                return Page();
            }
            att.Shift = allowedShift ?? rosterPick?.Shift ?? CurrentShift.Name;

            // Photo is MANDATORY for every guard check-in (day and night). Validate before saving anything.
            var imageBytes = TryDecodeCheckInPhoto(PhotoBase64);
            if (imageBytes == null)
            {
                StatusMessage = "A verification photo is required to check in. Please open the camera, snap a clear photo on site, then submit again.";
                IsSuccess = false;
                await LoadDataAsync(targetGuardId);
                return Page();
            }

            // Shrink and burn the guard's name, Work ID and this check-in time (EAT) into the JPEG. The original camera frame is not stored.
            var stampedPhoto = CheckInPhoto.Prepare(imageBytes, att.Timestamp, CheckInPhoto.GuardLine(targetGuardUser, targetGuardId));
            if (stampedPhoto == null)
            {
                StatusMessage = "Your photo could not be saved, so the check-in was not recorded. Please retake the photo and try again.";
                IsSuccess = false;
                await LoadDataAsync(targetGuardId);
                return Page();
            }

            string? savedPhotoPath = null;
            var uploadDir = _uploads.GetSubdirectory("attendance");
            if (!Directory.Exists(uploadDir))
            {
                Directory.CreateDirectory(uploadDir);
            }

            var safeGuardId = string.Join("_", targetGuardId.Split(Path.GetInvalidFileNameChars()));
            try
            {
                var fileName = CheckInPhoto.StampedName($"guard_{safeGuardId}_{DateTime.UtcNow:yyyyMMdd_HHmmss}_{Guid.NewGuid().ToString("N")[..6]}");
                var fullPath = Path.Combine(uploadDir, fileName);
                await System.IO.File.WriteAllBytesAsync(fullPath, stampedPhoto);
                if (System.IO.File.Exists(fullPath) && new FileInfo(fullPath).Length >= 800)
                {
                    savedPhotoPath = $"/uploads/attendance/{fileName}";
                }
            }
            catch
            {
                savedPhotoPath = null;
            }

            if (savedPhotoPath == null)
            {
                StatusMessage = "Your photo could not be saved, so the check-in was not recorded. Please retake the photo and try again.";
                IsSuccess = false;
                await LoadDataAsync(targetGuardId);
                return Page();
            }

            att.PhotoPath = savedPhotoPath;
            att.PhotoRemoved = false;

            // NAN-43: planned end of this shift (roster row, else the shift slot, else check-in + 12h): normal hours end here.
            try { att.PlannedEndUtc = await ShiftRoster.PlannedEndUtcAsync(_context, att, targetGuardUser?.Id, LateCheckIn.SlotFor(CurrentShift, att.Shift)); }
            catch { att.PlannedEndUtc = att.Timestamp.AddHours(OnDuty.FallbackShiftHours); }

            _context.Attendance.Add(att);
            AuditTrail.Add(_context, "Attendance", "Check-in", targetGuardId,
                $"Property: {property.Name}" + (att.IsWithinGeofence ? "" : " | Outside geofence"),
                att.IsWithinGeofence ? "Success" : "Warning", property.OrganizationId, property.Id);
            await _context.SaveChangesAsync();

            // Emergency cover: if this guard is the assigned replacement for an approved emergency exit at this property
            if (targetGuardUser != null)
            {
                var log = HttpContext.RequestServices.GetRequiredService<ILogger<CheckInModel>>();
                try
                {
                    await EmergencyExitService.OnGuardCheckedInAsync(_context, HttpContext.RequestServices.GetRequiredService<IEmailSender>(), log, targetGuardUser, att);
                }
                catch (Exception ex) { log.LogWarning(ex, "Linking emergency cover check-in for attendance {Id} failed", att.Id); }
            }

            // Shift handover: this check-in becomes the relief for an open handover at the property (closes a no-relief one).
            if (targetGuardUser != null)
                await ShiftHandoverService.OnGuardCheckedInAsync(_context, HttpContext.RequestServices.GetService<IConfiguration>(),
                    HttpContext.RequestServices.GetRequiredService<ILogger<CheckInModel>>(), targetGuardUser, att);

            // Late check-in: minutes after the recorded shift's start (EAT clock), beyond the configured grace.
            var lateNote = "";
            try
            {
                var grace = LateCheckIn.GraceMinutes(HttpContext.RequestServices.GetService<IConfiguration>());
                var slot = LateCheckIn.SlotFor(CurrentShift, att.Shift);
                var minsLate = LateCheckIn.MinutesLate(slot, CurrentShift.At, grace);
                if (slot != null && minsLate is int late)
                {
                    lateNote = " Late: " + LateCheckIn.Message(targetGuardUser?.Username ?? att.GuardId, property.Name, slot, late, CurrentShift.At, CurrentShift.OnHolidayHours);
                    await LateCheckIn.NotifyAsync(_context, HttpContext.RequestServices.GetRequiredService<ILogger<CheckInModel>>(),
                        att, property, targetGuardUser, slot, late, CurrentShift.OnHolidayHours, User.Identity?.Name ?? targetGuardId, CurrentShift.At);
                }
            }
            catch (Exception ex) { HttpContext.RequestServices.GetRequiredService<ILogger<CheckInModel>>().LogWarning(ex, "Late check-in evaluation for attendance {Id} failed", att.Id); }

            // NAN-43: a guard checking in on an off day, on leave or still resting after a long shift is allowed; the supervisors get a soft alert.
            var offNote = "";
            try
            {
                if (targetGuardUser != null)
                {
                    var startEat = PatrolService.ToEat(att.Timestamp);
                    var endEat = PatrolService.ToEat(att.PlannedEndUtc ?? att.Timestamp.AddHours(OnDuty.FallbackShiftHours));
                    var av = await GuardAvailability.ForGuardAsync(_context, property.OrganizationId, targetGuardUser, startEat, endEat);
                    if (av?.Warning != null)
                    {
                        offNote = $" Note: {av.Warning} (check-in still recorded; your supervisor has been told).";
                        await ShiftExtension.NotifySupervisorsAsync(_context, property,
                            $"{att.GuardId} checked in at {property.Name} at {startEat:HH:mm} while marked: {av.Warning}.", $"/Supervisor/Attendance?off=1#att-{att.Id}", null);
                        AuditTrail.Add(_context, "Attendance", "Checked in while off", targetGuardId,
                            $"Attendance #{att.Id} | Property: {property.Name} | {av.Warning}", "Warning", property.OrganizationId, property.Id);
                        await _context.SaveChangesAsync();
                    }
                }
            }
            catch (Exception ex) { HttpContext.RequestServices.GetRequiredService<ILogger<CheckInModel>>().LogWarning(ex, "Off-day check for attendance {Id} failed", att.Id); }
            var photoVerifiedNote = " with property photo verified";
            var staleNote = StaleOpenCheckIn != null
                ? $" Note: earlier check-in from {StaleOpenCheckIn.Timestamp.ToLocalTime():dd MMM HH:mm} was never checked out."
                : "";

            var actorPrefix = IsSupervisorOrAdmin ? $"Guard '{targetGuardId}' (supervised by {User.Identity?.Name}): " : "";

            // Roster soft-warn: if this property has a roster for today+shift and this guard is not on it, note it (never block).
            var rosterNote = "";
            try
            {
                if (targetGuardUser != null)
                {
                    var shiftNm = att.Shift ?? CurrentShift?.Name ?? "Day";
                    // The roster day is the day the shift STARTED: an overnight shift checked in after midnight belongs to the day before.
                    var checkInEat = PatrolService.ToEat(att.Timestamp);
                    var eatDay = rosterPick?.RosterDate
                        ?? (CurrentShift != null && string.Equals(CurrentShift.Name, shiftNm, StringComparison.OrdinalIgnoreCase) && CurrentShift.Start != CurrentShift.End
                            ? PatrolService.ShiftDay(checkInEat, CurrentShift.Start, CurrentShift.End)
                            : PatrolService.ShiftStartDay(checkInEat, ShiftKind.FromName(shiftNm) == ShiftKind.Night || OpsSupport.IsNightShift(shiftNm)));
                    var propertyRoster = await ShiftRoster.ForPropertyDateAsync(_context, property.Id, eatDay, shiftNm);
                    if (propertyRoster.Count > 0 && propertyRoster.All(r => r.GuardUserId != targetGuardUser.Id))
                        rosterNote = $" Note: you are not on the {eatDay:dd MMM} {shiftNm} roster for {property.Name} (check-in still recorded).";
                }
            }
            catch { /* soft-warn only */ }

            IsSuccess = zone != GeofenceZone.Outside;
            StatusMessage = actorPrefix + (zone switch
            {
                GeofenceZone.WithinBase =>
                    $"✓ Check-in recorded{photoVerifiedNote} — within base zone ({Math.Round(distance, 1)} m, limit {property.GeofenceRadiusMeters} m).",
                GeofenceZone.WithinBuffer =>
                    $"⚠ Check-in recorded{photoVerifiedNote} — within tolerance buffer ({Math.Round(distance, 1)} m, base {property.GeofenceRadiusMeters} m + buffer {property.GeofenceBufferMeters} m).",
                _ =>
                    $"✗ Check-in recorded{photoVerifiedNote} — OUTSIDE geofence ({Math.Round(distance, 1)} m, effective limit {property.EffectiveRadiusMeters} m)."
            }) + lateNote + staleNote + rosterNote;

            return RedirectToPage();
        }

        /// <summary>NAN-20: a guard may check in away from their assigned property when rostered there today (cover) or sent as emergency relief.</summary>
        private async Task<bool> MayCoverPropertyAsync(int guardUserId, int propertyId)
        {
            var today = KenyaTime.Today();
            var yesterday = today.AddDays(-1);
            if (await _context.ShiftAssignments.IgnoreQueryFilters().AnyAsync(a => a.GuardUserId == guardUserId && a.PropertyId == propertyId && a.Date >= yesterday && a.Date <= today))
                return true;
            // NAN-21: the substitute a supervisor picked for an open supervisor-held handover at this property may check in here.
            var since = DateTime.UtcNow.AddHours(-36);
            if (await _context.ShiftHandovers.IgnoreQueryFilters().AnyAsync(h => h.PropertyId == propertyId && h.SubstituteGuardUserId == guardUserId
                    && h.IncomingAttendanceId == null && h.TakenOverAt == null && h.OverriddenAt == null && h.ShiftEndUtc >= since
                    && (h.Status == ShiftHandoverService.AwaitingSupervisor || h.Status == ShiftHandoverService.HeldBySupervisor)))
                return true;
            return await _context.EmergencyExitRequests.IgnoreQueryFilters().AnyAsync(r => r.Status == "Approved" && r.ReliefCheckedInAt == null
                && r.PropertyId == propertyId && r.ReliefGuardUserId == guardUserId);
        }

        /// <summary>
        /// Decodes a data-URL check-in photo. Returns null for missing, malformed, tiny (blank placeholder) or non-JPEG payloads.
        /// </summary>
        private static byte[]? TryDecodeCheckInPhoto(string? photoBase64)
        {
            if (string.IsNullOrWhiteSpace(photoBase64)) return null;
            var idx = photoBase64.IndexOf("base64,", StringComparison.Ordinal);
            if (idx < 0) return null;
            try
            {
                var bytes = Convert.FromBase64String(photoBase64.Substring(idx + 7));
                var isJpeg = bytes.Length >= 800 && bytes[0] == 0xFF && bytes[1] == 0xD8;
                return isJpeg ? bytes : null;
            }
            catch (FormatException)
            {
                return null;
            }
        }

        /// <summary>Sets OpenCheckIn / StaleOpenCheckIn for the targeted guard.</summary>
        private async Task FindOpenCheckInsAsync(string effectiveGuardId)
        {
            if (string.IsNullOrWhiteSpace(effectiveGuardId))
            {
                OpenCheckIn = null;
                StaleOpenCheckIn = null;
                return;
            }

            var gIdLower = effectiveGuardId.ToLower();
            var gEmailLower = gIdLower.Contains("@") ? gIdLower : gIdLower + "@security.com";
            var canonicalLower = (await GuardIdentity.ResolveCanonicalGuardIdAsync(_context, effectiveGuardId) ?? effectiveGuardId).ToLower();
            var open = await _context.Attendance
                .Include(a => a.Property)
                .Where(a => a.CheckOutTimestamp == null && (
                    a.GuardId.ToLower() == gIdLower ||
                    a.GuardId.ToLower() == gEmailLower ||
                    a.GuardId.ToLower() == canonicalLower))
                .OrderByDescending(a => a.Timestamp)
                .ToListAsync();

            // NAN-43: one open shift at a time while it is still on duty (OnDuty rule, extensions included); an older forgotten one never blocks.
            var nowUtc = DateTime.UtcNow;
            OpenCheckIn = open.FirstOrDefault(a => OnDuty.IsOpen(a, nowUtc));
            StaleOpenCheckIn = open.FirstOrDefault(a => OnDuty.IsStale(a, nowUtc));
        }

        private async Task LoadDataAsync(string? selectedGuardCredential = null)
        {
            var orgId = await ShiftResolver.ResolveOrgIdAsync(_context, User);

            if (IsSupervisorOrAdmin)
            {
                var guardsQuery = _context.Users.Where(u => u.Role == "Guard");
                if (orgId > 0)
                {
                    guardsQuery = guardsQuery.Where(u => u.OrganizationId == orgId);
                }
                AvailableGuards = await guardsQuery.OrderBy(u => u.Username).ToListAsync();
            }

            var effectiveGuardId = IsSupervisorOrAdmin
                ? (!string.IsNullOrWhiteSpace(selectedGuardCredential) ? selectedGuardCredential : (!string.IsNullOrWhiteSpace(GuardCredential) ? GuardCredential : null))
                : GuardId;

            if (!string.IsNullOrWhiteSpace(effectiveGuardId))
            {
                await FindOpenCheckInsAsync(effectiveGuardId);
            }
            else
            {
                OpenCheckIn = null;
                StaleOpenCheckIn = null;
            }

            var properties = await _context.Properties.OrderBy(p => p.Name).ToListAsync();

            User? guardUser = null;
            if (!string.IsNullOrWhiteSpace(effectiveGuardId))
            {
                guardUser = await GuardIdentity.FindGuardAsync(_context, effectiveGuardId);
            }

            if (!IsSupervisorOrAdmin)
            {
                var self = guardUser ?? await GuardIdentity.FindGuardAsync(_context, GuardId);
                if (self != null)
                {
                    var allowed = await GuardDutyScope.AllowedPropertyIdsAsync(_context, self);
                    properties = properties.Where(p => allowed.Contains(p.Id)).ToList();
                }
                else
                    properties = new List<Property>();
            }

            if (guardUser != null && guardUser.AssignedPropertyId != null)
            {
                var matchedProperty = properties.FirstOrDefault(s => s.Id == guardUser.AssignedPropertyId);

                if (matchedProperty != null)
                {
                    AssignedPropertyId = matchedProperty.Id;
                    AssignedPropertyName = matchedProperty.Name;
                }
            }

            PropertyList = new SelectList(properties, "Id", "Name", AssignedPropertyId);

            if (!string.IsNullOrWhiteSpace(effectiveGuardId))
            {
                var gIdLower = effectiveGuardId.ToLower();
                var gEmailLower = gIdLower.Contains("@") ? gIdLower : gIdLower + "@security.com";

                TodayAttendance = await _context.Attendance
                    .Include(a => a.Property)
                    .Where(a => a.GuardId.ToLower() == gIdLower || a.GuardId.ToLower() == gEmailLower)
                    .OrderByDescending(a => a.Timestamp)
                    .Take(10)
                    .ToListAsync();
            }
            else
            {
                TodayAttendance = await _context.Attendance
                    .Include(a => a.Property)
                    .Where(a => a.Timestamp >= KenyaTime.EatDateStartUtc(KenyaTime.Today())
                        && a.Timestamp < KenyaTime.EatDateStartUtc(KenyaTime.Today().AddDays(1)))
                    .OrderByDescending(a => a.Timestamp)
                    .Take(10)
                    .ToListAsync();
            }

            CurrentShift = await ShiftResolver.ResolveForOrgAsync(_context, orgId, ShiftResolver.EarlyCheckInTolerance, AssignedPropertyId);
        }
    }
}
