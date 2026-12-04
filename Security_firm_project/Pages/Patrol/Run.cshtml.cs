using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;
using Security_firm_project.Data;
using Security_firm_project.Models;
using Security_firm_project.Services;

namespace Security_firm_project.Pages.Patrol
{
    /// <summary>
    /// Guard patrol screen: start a round on the guard's property, scan checkpoint QR codes (camera) or check by GPS,
    /// add a note/photo per point, then finish. GPS is captured silently; coordinates are never sent back to the page.
    /// NAN13: one checkpoint at a time. Only the next checkpoint (route order) is shown; after it is checked or skipped the
    /// page moves to the following one, and the round finishes by itself after the last one (then ?done={id} shows the summary).
    /// </summary>
    [Authorize(Roles = "Guard")]
    public class RunModel : PageModel
    {
        private readonly Security_firm_projectContext _db;
        private readonly ILogger<RunModel> _logger;
        private readonly IUploadStorage _uploads;
        public RunModel(Security_firm_projectContext db, ILogger<RunModel> logger, IUploadStorage uploads) { _db = db; _logger = logger; _uploads = uploads; }

        public User? Guard { get; set; }
        public Property? Property { get; set; }
        public string CurrentShift { get; set; } = "Day";
        public PatrolRound? Round { get; set; }
        public string? RoundPropertyName { get; set; }
        public List<PatrolCheckpoint> Points { get; set; } = new();
        public Dictionary<int, PatrolScan> Scans { get; set; } = new();
        /// <summary>NAN13: done / skipped / next checkpoint of the open round.</summary>
        public PatrolScanService.RoundProgress? Progress { get; set; }
        /// <summary>NAN13: a just-finished round of this guard, shown as the "Route complete" summary.</summary>
        public PatrolRound? Summary { get; set; }
        public string? SummaryPropertyName { get; set; }
        public Dictionary<int, string> SummarySkipped { get; set; } = new();
        public List<(PatrolRoute Route, DateTime? Next, bool ShiftOk, int Points)> Routes { get; set; } = new();
        public List<PatrolRound> Recent { get; set; } = new();
        /// <summary>routeId to the other guard who already started the slot a start now would cover.</summary>
        public Dictionary<int, string> StartedBy { get; set; } = new();
        /// <summary>Routes shared by several guards or by every guard on duty (no one allocated).</summary>
        public HashSet<int> SharedRoutes { get; set; } = new();
        [TempData] public string? Msg { get; set; }
        [TempData] public bool MsgOk { get; set; }
        /// <summary>The scan method in force at this patrol's property: only its button is shown.</summary>
        public ScanMethods.Flags Methods { get; set; } = ScanMethods.Flags.Default;

        private async Task<User?> MeAsync() => Guard ??= await GuardIdentity.FindGuardAsync(_db, User.FindFirstValue(ClaimTypes.Name));

        public async Task<IActionResult> OnGetAsync(int? done = null)
        {
            var me = await MeAsync();
            if (me == null) return Page();
            var orgId = me.OrganizationId ?? 0;
            var clock = await PatrolService.ClockAsync(_db, orgId);
            var now = DateTime.UtcNow;
            CurrentShift = PatrolService.ShiftAt(clock, PatrolService.ToEat(now));

            Round = await PatrolScanService.OpenRoundForGuardAsync(_db, me);
            if (Round != null)
            {
                RoundPropertyName = await _db.Properties.Where(s => s.Id == Round.PropertyId).Select(s => s.Name).FirstOrDefaultAsync();
                Points = await PatrolService.RoutePointsAsync(_db, Round.PatrolRouteId, Round.PropertyId);
                Scans = (await _db.PatrolScans.AsNoTracking().Where(s => s.PatrolRoundId == Round.Id && s.PatrolCheckpointId != null).ToListAsync())
                    .GroupBy(s => s.PatrolCheckpointId!.Value).ToDictionary(g => g.Key, g => g.First());
                Progress = await PatrolScanService.ProgressAsync(_db, Round);
                Methods = await ScanMethods.FlagsAsync(_db, Round.OrganizationId, Round.PropertyId);
            }
            else
            {
                Property = await PatrolService.GuardPropertyAsync(_db, me);
                // Routes allocated to this guard (one or several guards per route), plus unallocated routes at the guard's property (any guard on duty may run those).
                var routes = await PatrolAllocation.RunnableBy(_db, _db.PatrolRoutes.AsNoTracking().Include(r => r.Checkpoints).Where(r => r.IsActive), me.Id, Property?.Id)
                    .OrderBy(r => r.Name).ToListAsync();
                Routes = routes.Where(r => r.Checkpoints.Any())
                    .Select(r => (r, PatrolService.SlotForStart(r, clock, now) ?? PatrolService.NextSlot(r, clock, now), PatrolService.ShiftMatches(r, CurrentShift), r.Checkpoints.Count))
                    .OrderByDescending(x => x.Item3).ThenBy(x => x.Item2 ?? DateTime.MaxValue).ToList();
                var guardMap = await PatrolAllocation.RouteGuardMapAsync(_db, routes);
                foreach (var x in Routes)
                {
                    if (guardMap[x.Route.Id].Count != 1) SharedRoutes.Add(x.Route.Id);
                    var by = await PatrolService.StartedByOtherAsync(_db, x.Route, me, PatrolService.SlotForStart(x.Route, clock, now));
                    if (by != null) StartedBy[x.Route.Id] = by.Value.Name;
                }
            }
            var gid = GuardIdentity.CanonicalId(me);
            if (Round == null && done is int doneId)
            {
                Summary = await _db.PatrolRounds.AsNoTracking()
                    .FirstOrDefaultAsync(r => r.Id == doneId && r.Status != PatrolService.InProgress && (r.GuardUserId == me.Id || r.GuardId == gid));
                if (Summary != null)
                {
                    SummaryPropertyName = await _db.Properties.Where(s => s.Id == Summary.PropertyId).Select(s => s.Name).FirstOrDefaultAsync();
                    Points = await PatrolService.RoutePointsAsync(_db, Summary.PatrolRouteId, Summary.PropertyId);
                    Scans = (await _db.PatrolScans.AsNoTracking().Where(s => s.PatrolRoundId == Summary.Id && s.PatrolCheckpointId != null).ToListAsync())
                        .GroupBy(s => s.PatrolCheckpointId!.Value).ToDictionary(g => g.Key, g => g.First());
                    SummarySkipped = PatrolScanService.SkippedFromNotes(Summary.Notes, Points);
                }
            }
            Recent = await _db.PatrolRounds.AsNoTracking().Include(r => r.Property)
                .Where(r => r.Status != PatrolService.InProgress && (r.GuardUserId == me.Id || r.GuardId == gid))
                .OrderByDescending(r => r.FinishedAt).Take(5).ToListAsync();
            return Page();
        }

        public async Task<IActionResult> OnPostStartAsync(int routeId)
        {
            var me = await MeAsync();
            if (me == null) return Forbid();
            if (await PatrolScanService.OpenRoundForGuardAsync(_db, me) != null) { Msg = "You already have a patrol in progress."; return RedirectToPage(); }
            var guardProperty = await PatrolService.GuardPropertyAsync(_db, me);
            var route = await PatrolAllocation.RunnableBy(_db, _db.PatrolRoutes.Where(r => r.IsActive && r.Id == routeId), me.Id, guardProperty?.Id).FirstOrDefaultAsync();
            var property = route == null ? null : await _db.Properties.FirstOrDefaultAsync(p => p.Id == route.PropertyId);
            if (route == null || property == null) { Msg = "That route is not available to you."; return RedirectToPage(); }
            var clock = await PatrolService.ClockAsync(_db, property.OrganizationId);
            var other = await PatrolService.StartedByOtherAsync(_db, route, me, PatrolService.SlotForStart(route, clock, DateTime.UtcNow));
            if (other != null) { Msg = $"\"{route.Name}\" was already started by {other.Value.Name} for this round, so it is covered."; return RedirectToPage(); }
            var round = await PatrolService.NewRoundAsync(_db, route, property, me, GuardIdentity.CanonicalId(me));
            if (round.TotalPoints == 0) { Msg = "This route has no active checkpoints yet. Tell your supervisor."; return RedirectToPage(); }
            _db.PatrolRounds.Add(round);
            AuditTrail.Add(_db, "Patrol", "Patrol started", GuardIdentity.CanonicalId(me),
                $"{route.Name} at {property.Name}", "Success", property.OrganizationId, property.Id);
            await _db.SaveChangesAsync();
            Msg = $"Patrol started. You have {route.AllowedMinutes} minutes for {round.TotalPoints} checkpoint(s)."; MsgOk = true;
            return RedirectToPage();
        }

        private static double? D(string? s) =>
            double.TryParse(s, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var v) && double.IsFinite(v) ? v : null;

        private async Task<(PatrolRound? Round, IActionResult? Error)> RoundAsync(int roundId)
        {
            var me = await MeAsync();
            var round = me == null ? null : await PatrolScanService.OpenRoundForGuardAsync(_db, me, roundId);
            return round == null ? (null, new JsonResult(new { ok = false, message = "This patrol is no longer open. Reload the page." })) : (round, null);
        }

        public async Task<IActionResult> OnPostScanAsync(int roundId, string? code, string? lat, string? lng, string? acc, bool typed = false, string? note = null, IFormFile? photo = null)
        {
            var (round, err) = await RoundAsync(roundId);
            if (round == null) return err!;
            var r = await PatrolScanService.RecordAsync(_db, round, typed ? "Code" : "QR", code, null, D(lat), D(lng), D(acc));
            return await AfterCheckAsync(round, r, note, photo);
        }

        /// <summary>
        /// A card, fob or tag read on patrol: technology NFC (phone tap or 13.56 MHz reader) or RFID (125 kHz handheld scanner).
        /// The UID is matched to the company's active tag of that technology and its checkpoint on this route.
        /// </summary>
        public async Task<IActionResult> OnPostTagAsync(int roundId, string? uid, string? technology, string? lat, string? lng, string? acc, string? note = null, IFormFile? photo = null)
        {
            var (round, err) = await RoundAsync(roundId);
            if (round == null) return err!;
            var tech = ScanMethods.CleanTechnology(technology);
            if (tech == null) return new JsonResult(new { ok = false, message = "Unknown card type." });
            var r = await PatrolScanService.RecordAsync(_db, round, tech, uid, null, D(lat), D(lng), D(acc));
            return await AfterCheckAsync(round, r, note, photo);
        }

        public async Task<IActionResult> OnPostGpsAsync(int roundId, int checkpointId, string? lat, string? lng, string? acc, string? note = null, IFormFile? photo = null)
        {
            var (round, err) = await RoundAsync(roundId);
            if (round == null) return err!;
            var r = await PatrolScanService.RecordAsync(_db, round, "GPS", null, checkpointId, D(lat), D(lng), D(acc));
            return await AfterCheckAsync(round, r, note, photo);
        }

        /// <summary>NAN13: skip the current checkpoint with a required reason (reported as missed when the round finishes).</summary>
        public async Task<IActionResult> OnPostSkipAsync(int roundId, int checkpointId, string? reason)
        {
            var (round, err) = await RoundAsync(roundId);
            if (round == null) return err!;
            var r = await PatrolScanService.SkipAsync(_db, round, checkpointId, reason, GuardIdentity.CanonicalId(Guard!));
            return await AfterCheckAsync(round, r, null, null);
        }

        /// <summary>
        /// NAN13: after a check or skip: save a note/photo the guard typed on the card before checking (it belongs to the checkpoint just
        /// recorded), then finish the round automatically once every checkpoint is done or skipped. Shared by the camera-app path (/Patrol/Scan).
        /// </summary>
        private async Task<IActionResult> AfterCheckAsync(PatrolRound round, PatrolScanService.ScanResult r, string? note, IFormFile? photo)
        {
            string? noteError = null;
            if (r.Ok && !r.Already && r.CheckpointId is int cid && (!string.IsNullOrWhiteSpace(note) || photo is { Length: > 0 }))
                noteError = await SaveNoteAsync(round, cid, note, photo);
            string? redirect = null;
            var message = r.Message;
            if (r.Ok && r.Complete)
            {
                await PatrolService.FinishAsync(_db, _logger, round, GuardIdentity.CanonicalId(Guard!));
                Msg = FinishMessage(round); MsgOk = round.Status == PatrolService.Completed;
                redirect = Url.Page("/Patrol/Run", new { done = round.Id });
                message += " Route complete.";
            }
            if (noteError != null) message += " Note not saved: " + noteError;
            return new JsonResult(new { ok = r.Ok, warn = r.Warn, message, checkpointId = r.CheckpointId, done = r.Done, total = r.Total, already = r.Already,
                complete = r.Complete, next = r.NextName, finished = redirect != null, redirect });
        }

        private static readonly string[] PhotoExt = { ".jpg", ".jpeg", ".png", ".webp", ".heic" };

        public async Task<IActionResult> OnPostNoteAsync(int roundId, int checkpointId, string? note, IFormFile? photo)
        {
            var (round, err) = await RoundAsync(roundId);
            if (round == null) return err!;
            var error = await SaveNoteAsync(round, checkpointId, note, photo);
            return new JsonResult(new { ok = error == null, message = error ?? "Saved." });
        }

        /// <summary>Saves a note and/or photo on a checked point of the round. Returns an error message, or null when saved.</summary>
        private async Task<string?> SaveNoteAsync(PatrolRound round, int checkpointId, string? note, IFormFile? photo)
        {
            var scan = await _db.PatrolScans.FirstOrDefaultAsync(s => s.PatrolRoundId == round.Id && s.PatrolCheckpointId == checkpointId);
            if (scan == null) return "Check this point first (scan or GPS), then add the note or photo.";
            if (!string.IsNullOrWhiteSpace(note)) scan.Note = EmergencyExitService.Trunc(note.Trim(), 500);
            if (photo != null && photo.Length > 0)
            {
                var ext = Path.GetExtension(photo.FileName ?? "").ToLowerInvariant();
                if (string.IsNullOrEmpty(ext) && (photo.ContentType ?? "").StartsWith("image/")) ext = ".jpg";
                if (!PhotoExt.Contains(ext) || !(photo.ContentType ?? "image/").StartsWith("image/")) return "Photo must be an image.";
                if (photo.Length > 8 * 1024 * 1024) return "Photo is too large (max 8 MB).";
                byte[] raw;
                await using (var rs = photo.OpenReadStream())
                using (var ms = new MemoryStream()) { await rs.CopyToAsync(ms); raw = ms.ToArray(); }
                // Shrink and burn the guard's name, the checkpoint and the time (EAT) into the JPEG, like check-in photos.
                var guardUser = round.GuardUserId is int gid ? await _db.Users.AsNoTracking().FirstOrDefaultAsync(u => u.Id == gid) : null;
                var who = CheckInPhoto.PersonName(guardUser, round.GuardId) + " \u00B7 " + scan.CheckpointName;
                var stamped = CheckInPhoto.Prepare(raw, DateTime.UtcNow, who);
                if (stamped == null) return "The photo could not be read. Retake it and try again.";
                var dir = _uploads.GetSubdirectory("patrol");
                var file = CheckInPhoto.StampedName($"patrol_{round.Id}_{checkpointId}_{Guid.NewGuid():N}");
                await System.IO.File.WriteAllBytesAsync(Path.Combine(dir, file), stamped);
                scan.PhotoPath = "/uploads/patrol/" + file;
                scan.PhotoRemoved = false;
            }
            await _db.SaveChangesAsync();
            return null;
        }

        public async Task<IActionResult> OnPostFinishAsync(int roundId)
        {
            var me = await MeAsync();
            var round = me == null ? null : await PatrolScanService.OpenRoundForGuardAsync(_db, me, roundId);
            if (round == null) { Msg = "This patrol is no longer open."; return RedirectToPage(); }
            // NAN13b: a guard cannot complete a patrol while any checkpoint is unscanned (skipped ones included).
            // Supervisors/admins can still close a round (Patrol/Index) and PatrolMonitor still closes abandoned rounds.
            var pr = await PatrolScanService.ProgressAsync(_db, round);
            if (!pr.IsComplete)
            {
                var left = pr.Points.Where(p => !pr.DoneIds.Contains(p.Id)).Select(p => p.Name).ToList();
                Msg = $"Patrol not complete: {left.Count} checkpoint(s) still to scan ({string.Join(", ", left)}). Scan every checkpoint to finish.";
                return RedirectToPage();
            }
            await PatrolService.FinishAsync(_db, _logger, round, GuardIdentity.CanonicalId(me!));
            MsgOk = round.Status == PatrolService.Completed;
            Msg = FinishMessage(round);
            return RedirectToPage(new { done = round.Id });
        }

        private static string FinishMessage(PatrolRound round) => round.Status switch
        {
            PatrolService.Completed => $"Patrol complete: {round.DonePoints}/{round.TotalPoints} checkpoints in {PatrolService.FormatDuration(round.Duration)}. Logged in the Digital OB.",
            PatrolService.Late => $"Patrol finished late ({PatrolService.FormatDuration(round.Duration)}). All {round.TotalPoints} checkpoints done. Your supervisor has been told.",
            _ => $"Patrol finished with {round.TotalPoints - round.DonePoints} missed checkpoint(s): {round.MissedList}. Your supervisor has been told."
        };
    }
}
