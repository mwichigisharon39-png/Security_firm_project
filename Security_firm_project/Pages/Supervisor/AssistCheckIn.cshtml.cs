using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;
using Security_firm_project.Data;
using Security_firm_project.Models;
using Security_firm_project.Services;

namespace Security_firm_project.Pages.Supervisor
{
    /// <summary>
    /// Assisted check-in / check-out for a guard whose phone cannot be used. The helper (site manager or the property's supervisor)
    /// must be at the property: their own phone's camera and GPS are used, a reason is required, and the guard types their full name
    /// and work ID. Property admins and Ops do not use this page.
    /// </summary>
    [Authorize(Roles = "Supervisor")]
    [RequestSizeLimit(12 * 1024 * 1024)]
    public class AssistCheckInModel : PageModel
    {
        private readonly Security_firm_projectContext _db;
        private readonly IGeofenceService _geo;
        private readonly IUploadStorage _uploads;
        private static readonly SemaphoreSlim Gate = new(1, 1);

        public AssistCheckInModel(Security_firm_projectContext db, IGeofenceService geo, IUploadStorage uploads)
        {
            _db = db; _geo = geo; _uploads = uploads;
        }

        public User? Helper { get; private set; }
        public SiteManagers.Info? ManagerInfo { get; private set; }
        public List<Property> MyProperties { get; private set; } = new();
        public Property? Property { get; private set; }
        public string Mode { get; private set; } = "in";
        public List<AssistedCheckIn.Candidate> Candidates { get; private set; } = new();
        public AssistedCheckIn.Candidate? Picked { get; private set; }
        public List<Attendance> OnDutyHere { get; private set; } = new();
        public Attendance? PickedOut { get; private set; }
        public bool HandoverNeeded { get; private set; }
        public string? HandoverMessage { get; private set; }
        public int TriesLeft { get; private set; } = AssistedCheckIn.MaxTries;
        public bool Stopped { get; private set; }
        public string NowLabel { get; private set; } = "";

        [TempData] public string? StatusMessage { get; set; }
        [TempData] public bool IsSuccess { get; set; }
        public string? FormError { get; private set; }

        [BindProperty] public int PropertyId { get; set; }
        [BindProperty] public int GuardUserId { get; set; }
        [BindProperty] public int AttendanceId { get; set; }
        [BindProperty] public string? Reason { get; set; }
        [BindProperty] public string? Note { get; set; }
        [BindProperty] public string? TypedName { get; set; }
        [BindProperty] public string? TypedWorkId { get; set; }
        [BindProperty] public double? Latitude { get; set; }
        [BindProperty] public double? Longitude { get; set; }
        [BindProperty] public string? PhotoBase64 { get; set; }
        [BindProperty] public IFormFile? Photo { get; set; }
        [BindProperty] public bool HandoverTaken { get; set; }
        [BindProperty] public string? HandoverNote { get; set; }

        private string Actor => Helper == null ? (User.Identity?.Name ?? "supervisor") : SiteManagers.Display(Helper);

        /// <summary>Loads the helper, their properties (all they cover, not narrowed by the Viewing switch) and the chosen property.</summary>
        private async Task<IActionResult?> LoadAsync(int? propertyId)
        {
            Helper = await SupervisorScope.FindAsync(_db, User.Identity?.Name);
            if (Helper == null) return Forbid();
            ManagerInfo = await SiteManagers.ForPrincipalAsync(_db, HttpContext);
            if (ManagerInfo != null && !ManagerInfo.Keys.Contains(SiteManagers.AssistCheckIn)) return Forbid();
            MyProperties = await SupervisorScope.PropertiesAsync(_db, Helper);
            var pick = propertyId ?? SupervisorView.SelectionFor(User.Identity?.Name);
            Property = MyProperties.FirstOrDefault(p => p.Id == pick) ?? (MyProperties.Count == 1 ? MyProperties[0] : null);
            NowLabel = KenyaTime.Now().ToString("ddd d MMM HH:mm");
            return null;
        }

        public async Task<IActionResult> OnGetAsync(int? propertyId, int? guard, int? att, string? mode)
        {
            var fail = await LoadAsync(propertyId);
            if (fail != null) return fail;
            Mode = mode == "out" || att != null ? "out" : "in";
            if (Property == null) return Page();
            if (Mode == "in")
            {
                Candidates = await AssistedCheckIn.CandidatesAsync(_db, Property);
                if (guard is int g)
                {
                    Picked = Candidates.FirstOrDefault(c => c.Guard.Id == g && c.CanPick);
                    if (Picked == null)
                    {
                        var c = Candidates.FirstOrDefault(x => x.Guard.Id == g);
                        FormError = c == null ? "That guard is not rostered at this property." : $"{c.Name} cannot be picked: {c.Blocked} ({c.Detail}).";
                    }
                    else await LoadTriesAsync(Picked.Guard.Id);
                }
            }
            else
            {
                await LoadOnDutyAsync();
                if (att is int a)
                {
                    PickedOut = OnDutyHere.FirstOrDefault(x => x.Id == a);
                    if (PickedOut == null) FormError = "That guard is not on duty at this property now.";
                    else await LoadHandoverAsync(PickedOut);
                }
            }
            return Page();
        }

        private async Task LoadTriesAsync(int guardId)
        {
            Stopped = await AssistedCheckIn.IsStoppedAsync(_db, Actor, guardId);
            TriesLeft = Math.Max(0, AssistedCheckIn.MaxTries - await AssistedCheckIn.WrongTriesAsync(_db, Actor, guardId));
        }

        private async Task LoadOnDutyAsync()
        {
            var now = DateTime.UtcNow;
            var hard = OnDuty.HardCutUtc(now);
            var rows = await _db.Attendance.AsNoTracking().Include(a => a.Property)
                .Where(a => a.PropertyId == Property!.Id && a.CheckOutTimestamp == null && a.Timestamp >= hard).OrderBy(a => a.Timestamp).ToListAsync();
            OnDutyHere = rows.Where(a => OnDuty.IsOpen(a, now)).ToList();
        }

        private async Task LoadHandoverAsync(Attendance att)
        {
            var gate = await ShiftHandoverService.CheckOutGateAsync(_db, HttpContext.RequestServices.GetService<IConfiguration>(), att);
            HandoverNeeded = gate.Message != null;
            HandoverMessage = gate.Message;
        }

        /// <summary>Shows the same form again with the error (typed name, work ID, reason and note stay; the photo must be retaken).</summary>
        private async Task<IActionResult> Fail(string message, int? guard = null, int? att = null)
        {
            if (Property == null)
            {
                StatusMessage = message;
                IsSuccess = false;
                return RedirectToPage();
            }
            FormError = message;
            if (att != null)
            {
                Mode = "out";
                await LoadOnDutyAsync();
                PickedOut = OnDutyHere.FirstOrDefault(x => x.Id == att);
                if (PickedOut != null) await LoadHandoverAsync(PickedOut);
            }
            else
            {
                Mode = "in";
                Candidates = await AssistedCheckIn.CandidatesAsync(_db, Property);
                Picked = guard is int g ? Candidates.FirstOrDefault(c => c.Guard.Id == g && c.CanPick) : null;
                if (Picked != null) await LoadTriesAsync(Picked.Guard.Id);
            }
            return Page();
        }

        private (string? Error, GeofenceZone Zone, double Distance) CheckLocation(Property p)
        {
            if (p.Latitude == 0 && p.Longitude == 0)
                return ("This property has no map location yet, so an assist cannot be checked against the property zone. Ask Ops to set the property location.", GeofenceZone.Outside, 0);
            if (Latitude is not double lat || Longitude is not double lon || (lat == 0 && lon == 0) || Math.Abs(lat) > 90 || Math.Abs(lon) > 180)
                return ("Your phone's location could not be read. Allow location for this site, stand at the property, and try again.", GeofenceZone.Outside, 0);
            var dist = _geo.CalculateDistanceMeters(p.Latitude, p.Longitude, lat, lon);
            var zone = _geo.ClassifyZone(p.Latitude, p.Longitude, lat, lon, p.GeofenceRadiusMeters, p.GeofenceBufferMeters);
            if (zone == GeofenceZone.Outside)
                return ($"You are {Math.Round(dist)} m from {p.Name}, outside the property zone ({p.EffectiveRadiusMeters:0} m). You must be with the guard at the property to assist.", zone, dist);
            return (null, zone, dist);
        }

        private string? CheckReason(out string? note)
        {
            note = string.IsNullOrWhiteSpace(Note) ? null : Note.Trim();
            if (!AssistedCheckIn.IsReason(Reason)) return "Pick why you are assisting.";
            if (Reason == AssistedCheckIn.Other && (note == null || note.Length < 3)) return "Write a short note for \"Other\".";
            if (note != null && note.Length > AssistedCheckIn.NoteMax) return $"Keep the note under {AssistedCheckIn.NoteMax} characters.";
            return null;
        }

        private async Task<byte[]?> ReadPhotoAsync()
        {
            if (Photo != null && Photo.Length >= 800 && Photo.Length <= 12 * 1024 * 1024)
            {
                using var ms = new MemoryStream();
                await Photo.CopyToAsync(ms);
                return ms.ToArray();
            }
            if (string.IsNullOrWhiteSpace(PhotoBase64)) return null;
            var idx = PhotoBase64.IndexOf("base64,", StringComparison.Ordinal);
            try
            {
                var bytes = Convert.FromBase64String(idx >= 0 ? PhotoBase64[(idx + 7)..] : PhotoBase64);
                return bytes.Length >= 800 ? bytes : null;
            }
            catch (FormatException) { return null; }
        }

        private async Task<string?> SavePhotoAsync(byte[] raw, DateTime atUtc, string guardId, string prefix, string who)
        {
            var stamped = CheckInPhoto.Prepare(raw, atUtc, who);
            if (stamped == null) return null;
            var dir = _uploads.GetSubdirectory("attendance");
            if (!Directory.Exists(dir)) Directory.CreateDirectory(dir);
            var safe = string.Join("_", guardId.Split(Path.GetInvalidFileNameChars()));
            var file = CheckInPhoto.StampedName($"{prefix}_{safe}_{atUtc:yyyyMMdd_HHmmss}_{Guid.NewGuid().ToString("N")[..6]}");
            var full = Path.Combine(dir, file);
            try
            {
                await System.IO.File.WriteAllBytesAsync(full, stamped);
                return System.IO.File.Exists(full) && new FileInfo(full).Length >= 800 ? $"/uploads/attendance/{file}" : null;
            }
            catch { return null; }
        }

        // ------------------------------------------------------------------ check-in

        public async Task<IActionResult> OnPostCheckInAsync()
        {
            var fail = await LoadAsync(PropertyId);
            if (fail != null) return fail;
            if (Property == null || Property.Id != PropertyId) return await Fail("That property is not one you cover.");
            await Gate.WaitAsync();
            try { return await CheckInCoreAsync(Property); }
            finally { Gate.Release(); }
        }

        private async Task<IActionResult> CheckInCoreAsync(Property p)
        {
            var log = HttpContext.RequestServices.GetRequiredService<ILogger<AssistCheckInModel>>();
            var cands = await AssistedCheckIn.CandidatesAsync(_db, p);
            var c = cands.FirstOrDefault(x => x.Guard.Id == GuardUserId);
            if (c == null) return await Fail("That guard is not rostered at this property, so they cannot be assisted here.");
            if (!c.CanPick) return await Fail($"{c.Name} cannot be checked in: {c.Blocked} ({c.Detail}).");
            var g = await _db.Users.FirstAsync(u => u.Id == c.Guard.Id);
            var guardId = GuardIdentity.CanonicalId(g);

            if (string.IsNullOrWhiteSpace(g.WorkId))
            {
                AuditTrail.Add(_db, "Attendance", AssistedCheckIn.ActRefused, Actor,
                    AssistedCheckIn.Detail(g.Id, $"Guard: {guardId} | Property: {p.Name} | No work ID on file"), "Warning", p.OrganizationId, p.Id);
                _db.AdminNotifications.Add(new AdminNotification
                {
                    OrganizationId = p.OrganizationId, Type = AssistedCheckIn.NotifType, CreatedBy = EmergencyExitService.Trunc(Actor, 120), CreatedAt = DateTime.UtcNow,
                    Message = EmergencyExitService.Trunc($"{guardId} has no work ID on file, so {Actor} could not assist their check-in at {p.Name}. Add a work ID for this guard.", 300),
                    Link = "/Ops/Users"
                });
                await _db.SaveChangesAsync();
                return await Fail($"{c.Name} has no work ID on file, so they cannot confirm who they are. Ask Ops to add their work ID, then try again. Ops has been told.", g.Id);
            }

            if (await AssistedCheckIn.IsStoppedAsync(_db, Actor, g.Id))
                return await Fail($"Assist for {c.Name} is stopped after {AssistedCheckIn.MaxTries} wrong tries. Ops and the supervisor have been told. Try again later or call the supervisor.", g.Id);

            var reasonErr = CheckReason(out var note);
            if (reasonErr != null) return await Fail(reasonErr, g.Id);

            var (locErr, zone, dist) = CheckLocation(p);
            if (locErr != null)
            {
                AuditTrail.Add(_db, "Attendance", AssistedCheckIn.ActRefused, Actor,
                    AssistedCheckIn.Detail(g.Id, $"Guard: {guardId} | Property: {p.Name} | " + (Latitude == null ? "No GPS" : $"Outside the zone ({Math.Round(dist)} m)")), "Warning", p.OrganizationId, p.Id);
                await _db.SaveChangesAsync();
                return await Fail(locErr, g.Id);
            }

            var raw = await ReadPhotoAsync();
            if (raw == null) return await Fail($"Take a clear photo of {c.Name} with your phone first.", g.Id);

            if (string.IsNullOrWhiteSpace(TypedName) || string.IsNullOrWhiteSpace(TypedWorkId))
                return await Fail($"{c.Name} must type their full name and work ID.", g.Id);
            if (!AssistedCheckIn.NameMatches(g, TypedName) || !AssistedCheckIn.WorkIdMatches(g, TypedWorkId))
            {
                // The typed values are not stored: only that a wrong try happened.
                AuditTrail.Add(_db, "Attendance", AssistedCheckIn.ActMismatch, Actor,
                    AssistedCheckIn.Detail(g.Id, $"Guard: {guardId} | Property: {p.Name} | Name or work ID did not match"), "Warning", p.OrganizationId, p.Id);
                await _db.SaveChangesAsync();
                var wrong = await AssistedCheckIn.WrongTriesAsync(_db, Actor, g.Id);
                if (wrong >= AssistedCheckIn.MaxTries)
                {
                    AuditTrail.Add(_db, "Attendance", AssistedCheckIn.ActStopped, Actor,
                        AssistedCheckIn.Detail(g.Id, $"Guard: {guardId} | Property: {p.Name} | {AssistedCheckIn.MaxTries} wrong tries in {AssistedCheckIn.TryWindow.TotalMinutes:0} minutes"), "Failed", p.OrganizationId, p.Id);
                    await AssistedCheckIn.NotifyAsync(_db, p, Helper!,
                        $"Assisted check-in stopped: {Actor} tried to check in {c.Name} ({guardId}) at {p.Name}, but the name or work ID was wrong {AssistedCheckIn.MaxTries} times. The check-in was not recorded.",
                        "/Ops/Attendance?assisted=1", "/Supervisor/Attendance", urgent: true);
                    await _db.SaveChangesAsync();
                    return await Fail($"That name or work ID does not match this guard. The assist is stopped after {AssistedCheckIn.MaxTries} wrong tries, and Ops and the supervisor have been told. The check-in was not recorded.", g.Id);
                }
                var left = AssistedCheckIn.MaxTries - wrong;
                return await Fail($"That name or work ID does not match this guard. {left} {(left == 1 ? "try" : "tries")} left.", g.Id);
            }

            var nowUtc = DateTime.UtcNow;
            var att = new Attendance
            {
                GuardId = guardId, PropertyId = p.Id, Latitude = Latitude!.Value, Longitude = Longitude!.Value, Timestamp = nowUtc,
                IsWithinGeofence = true, AssistedByUserId = Helper!.Id, AssistReason = Reason, AssistNote = note, AssistConfirmed = true
            };
            var current = await ShiftResolver.ResolveForOrgAsync(_db, p.OrganizationId, ShiftResolver.EarlyCheckInTolerance, p.Id);
            att.Shift = c.Shift ?? current.Name;
            var path = await SavePhotoAsync(raw, nowUtc, guardId, "guard", CheckInPhoto.GuardLine(g, guardId));
            if (path == null) return await Fail("The photo could not be saved, so the check-in was not recorded. Retake the photo and try again.", g.Id);
            att.PhotoPath = path;
            try { att.PlannedEndUtc = await ShiftRoster.PlannedEndUtcAsync(_db, att, g.Id, LateCheckIn.SlotFor(current, att.Shift)); }
            catch { att.PlannedEndUtc = att.Timestamp.AddHours(OnDuty.FallbackShiftHours); }
            if (c.EndEat is DateTime endEat && att.PlannedEndUtc == null) att.PlannedEndUtc = PatrolService.FromEat(endEat);

            _db.Attendance.Add(att);
            var gpsText = zone == GeofenceZone.WithinBase ? $"within the zone ({Math.Round(dist)} m)" : $"within the buffer ({Math.Round(dist)} m)";
            await _db.SaveChangesAsync();
            AuditTrail.Add(_db, "Attendance", AssistedCheckIn.ActCheckIn, Actor,
                AssistedCheckIn.Detail(g.Id, $"Attendance #{att.Id} | Guard: {guardId} | Property: {p.Name} | Shift: {att.Shift} | Reason: {AssistedCheckIn.ReasonLabel(Reason)}"
                    + (note != null ? $" | Note: {note}" : "") + $" | GPS: {gpsText} | Confirmed: name and work ID"), "Success", p.OrganizationId, p.Id);
            AuditTrail.Add(_db, "Attendance", "Check-in", guardId, $"Property: {p.Name} | Assisted by {Actor}", "Success", p.OrganizationId, p.Id);
            var at = PatrolService.ToEat(nowUtc);
            await AssistedCheckIn.NotifyAsync(_db, p, Helper,
                $"{c.Name} was checked in by {(ManagerInfo != null ? "site manager " : "")}{Actor} at {p.Name} at {at:HH:mm} ({AssistedCheckIn.ReasonShort(Reason)}). Confirmed: name and work ID.",
                $"/Ops/Attendance?assisted=1#att-{att.Id}", $"/Supervisor/Attendance#att-{att.Id}");

            // Often assisted: the same helper and guard 3 or more times in 7 days. Flag and tell, never block.
            var since = nowUtc - AssistedCheckIn.OftenWindow;
            var times = await _db.Attendance.CountAsync(a => a.AssistedByUserId == Helper.Id && a.GuardId == guardId && a.Timestamp > since);
            var oftenNote = "";
            if (times >= AssistedCheckIn.OftenCount)
            {
                AuditTrail.Add(_db, "Attendance", AssistedCheckIn.ActOften, Actor,
                    AssistedCheckIn.Detail(g.Id, $"Attendance #{att.Id} | Guard: {guardId} | Property: {p.Name} | {times} assisted check-ins by the same person in 7 days"), "Warning", p.OrganizationId, p.Id);
                await AssistedCheckIn.NotifyAsync(_db, p, Helper,
                    $"Often assisted: {Actor} has checked in {c.Name} {times} times in 7 days at {p.Name}. Please look into it.",
                    $"/Ops/Attendance?assisted=1#att-{att.Id}", $"/Supervisor/Attendance#att-{att.Id}");
                oftenNote = $" This is the {AssistedCheckIn.Ordinal(times)} assist for {c.Name} this week, so it is marked Often assisted.";
            }
            await _db.SaveChangesAsync();

            // Same follow-ups as a normal check-in: emergency relief, shift handover, late check-in, off-day warning.
            try { await EmergencyExitService.OnGuardCheckedInAsync(_db, HttpContext.RequestServices.GetRequiredService<IEmailSender>(), log, g, att); }
            catch (Exception ex) { log.LogWarning(ex, "Linking emergency cover for assisted attendance {Id} failed", att.Id); }
            try { await ShiftHandoverService.OnGuardCheckedInAsync(_db, HttpContext.RequestServices.GetService<IConfiguration>(), log, g, att); }
            catch (Exception ex) { log.LogWarning(ex, "Handover link for assisted attendance {Id} failed", att.Id); }
            var lateNote = "";
            try
            {
                var grace = LateCheckIn.GraceMinutes(HttpContext.RequestServices.GetService<IConfiguration>());
                var slot = LateCheckIn.SlotFor(current, att.Shift);
                if (slot != null && LateCheckIn.MinutesLate(slot, current.At, grace) is int late)
                {
                    lateNote = " Late: " + LateCheckIn.Message(g.Username ?? guardId, p.Name, slot, late, current.At, current.OnHolidayHours);
                    await LateCheckIn.NotifyAsync(_db, log, att, p, g, slot, late, current.OnHolidayHours, Actor, current.At);
                }
            }
            catch (Exception ex) { log.LogWarning(ex, "Late check for assisted attendance {Id} failed", att.Id); }
            try
            {
                var startEat = PatrolService.ToEat(att.Timestamp);
                var endEat2 = PatrolService.ToEat(att.PlannedEndUtc ?? att.Timestamp.AddHours(OnDuty.FallbackShiftHours));
                var av = await GuardAvailability.ForGuardAsync(_db, p.OrganizationId, g, startEat, endEat2);
                if (av?.Warning != null)
                {
                    await ShiftExtension.NotifySupervisorsAsync(_db, p, $"{att.GuardId} checked in at {p.Name} at {startEat:HH:mm} while marked: {av.Warning}.", $"/Supervisor/Attendance?off=1#att-{att.Id}", null);
                    AuditTrail.Add(_db, "Attendance", "Checked in while off", guardId, $"Attendance #{att.Id} | Property: {p.Name} | {av.Warning}", "Warning", p.OrganizationId, p.Id);
                    await _db.SaveChangesAsync();
                }
            }
            catch (Exception ex) { log.LogWarning(ex, "Off-day check for assisted attendance {Id} failed", att.Id); }

            StatusMessage = $"✓ Assisted check-in recorded: {c.Name} at {p.Name} at {at:HH:mm} EAT, {gpsText}. Marked \"Assisted by {Actor}\" and confirmed by name and work ID. Ops and the supervisor have been told.{oftenNote}{lateNote}";
            IsSuccess = true;
            return RedirectToPage("/Supervisor/Attendance", null, $"att-{att.Id}");
        }

        // ------------------------------------------------------------------ check-out

        public async Task<IActionResult> OnPostCheckOutAsync()
        {
            var fail = await LoadAsync(PropertyId);
            if (fail != null) return fail;
            if (Property == null || Property.Id != PropertyId) return await Fail("That property is not one you cover.");
            var p = Property;
            var log = HttpContext.RequestServices.GetRequiredService<ILogger<AssistCheckInModel>>();
            await LoadOnDutyAsync();
            var att = OnDutyHere.FirstOrDefault(a => a.Id == AttendanceId);
            if (att == null) return await Fail("That guard is not on duty at this property now.", null, 0);

            var reasonErr = CheckReason(out var note);
            if (reasonErr != null) return await Fail(reasonErr, null, att.Id);
            var (locErr, zone, dist) = CheckLocation(p);
            if (locErr != null) return await Fail(locErr, null, att.Id);

            var gate = await ShiftHandoverService.CheckOutGateAsync(_db, HttpContext.RequestServices.GetService<IConfiguration>(), att);
            string? handoverNote = null;
            if (gate.Message != null)
            {
                handoverNote = string.IsNullOrWhiteSpace(HandoverNote) ? null : HandoverNote.Trim();
                if (!HandoverTaken || handoverNote == null || handoverNote.Length < 3)
                    return await Fail("The guard's shift handover is not done. Tick \"I have taken the handover from the guard\" and write a short note, or ask the guard to finish the handover first.", null, att.Id);
                if (handoverNote.Length > AssistedCheckIn.NoteMax) return await Fail($"Keep the handover note under {AssistedCheckIn.NoteMax} characters.", null, att.Id);
            }

            var now = DateTime.UtcNow;
            string? photoPath = null;
            var raw = await ReadPhotoAsync();
            if (raw != null)
            {
                var outGuard = await GuardIdentity.FindGuardAsync(_db, att.GuardId);
                photoPath = await SavePhotoAsync(raw, now, att.GuardId, "checkout", CheckInPhoto.GuardLine(outGuard, att.GuardId));
                if (photoPath == null) return await Fail("The photo could not be saved. Retake it, or leave it out (the photo is optional for check-out).", null, att.Id);
            }
            var helperId = Helper!.Id;
            var checkOutNote = handoverNote == null ? null : EmergencyExitService.Trunc($"Handover taken by {Actor}: {handoverNote}", 500);
            var extra = OnDuty.ExtraMinutesAt(att, now);
            var lat = Latitude!.Value; var lon = Longitude!.Value; var reason = Reason;
            var rows = await _db.Attendance.Where(a => a.Id == att.Id && a.CheckOutTimestamp == null)
                .ExecuteUpdateAsync(s => s.SetProperty(a => a.CheckOutTimestamp, now).SetProperty(a => a.ExtraMinutes, extra)
                    .SetProperty(a => a.CheckOutLatitude, lat).SetProperty(a => a.CheckOutLongitude, lon).SetProperty(a => a.CheckOutWithinGeofence, true)
                    .SetProperty(a => a.CheckOutPhotoPath, photoPath).SetProperty(a => a.CheckOutAssistedByUserId, helperId)
                    .SetProperty(a => a.CheckOutAssistReason, reason).SetProperty(a => a.CheckOutAssistNote, note)
                    .SetProperty(a => a.CheckOutNote, a => checkOutNote ?? a.CheckOutNote));
            if (rows == 0) return await Fail("This guard was already checked out.", null, 0);

            var name = ClientPortal.GuardName(att.GuardId);
            var gpsText = zone == GeofenceZone.WithinBase ? $"within the zone ({Math.Round(dist)} m)" : $"within the buffer ({Math.Round(dist)} m)";
            AuditTrail.Add(_db, "Attendance", AssistedCheckIn.ActCheckOut, Actor,
                $"Attendance #{att.Id} | Guard: {att.GuardId} | Property: {p.Name} | Reason: {AssistedCheckIn.ReasonLabel(Reason)}" + (note != null ? $" | Note: {note}" : "")
                + $" | GPS: {gpsText} | Photo: {(photoPath != null ? "yes" : "no")}" + (handoverNote != null ? $" | Handover taken by the helper: {handoverNote}" : ""), "Success", p.OrganizationId, p.Id);
            AuditTrail.Add(_db, "Attendance", "Check-out", att.GuardId, $"Property: {p.Name} | Assisted by {Actor}", "Success", p.OrganizationId, p.Id);
            var at = PatrolService.ToEat(now);
            await AssistedCheckIn.NotifyAsync(_db, p, Helper,
                $"{name} was checked out by {(ManagerInfo != null ? "site manager " : "")}{Actor} at {p.Name} at {at:HH:mm} ({AssistedCheckIn.ReasonShort(Reason)})" + (handoverNote != null ? ". The helper took the handover." : "."),
                $"/Ops/Attendance?assisted=1", $"/Supervisor/Attendance#att-{att.Id}");
            await _db.SaveChangesAsync();
            try { await ShiftHandoverService.OnGuardCheckedOutAsync(_db, log, att.Id, now); }
            catch (Exception ex) { log.LogWarning(ex, "Handover follow-up for assisted check-out {Id} failed", att.Id); }

            StatusMessage = $"✓ Assisted check-out recorded: {name} at {p.Name} at {at:HH:mm} EAT, {gpsText}. Ops and the supervisor have been told.";
            IsSuccess = true;
            return RedirectToPage("/Supervisor/Attendance");
        }
    }
}
