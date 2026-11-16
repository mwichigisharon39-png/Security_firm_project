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
    /// Guard patrol screen: start a round on the guard's site, scan checkpoint QR codes (camera) or check by GPS,
    /// add a note/photo per point, then finish. GPS is captured silently; coordinates are never sent back to the page.
    /// </summary>
    [Authorize(Roles = "Guard")]
    public class RunModel : PageModel
    {
        private readonly Security_firm_projectContext _db;
        private readonly ILogger<RunModel> _logger;
        private readonly IUploadStorage _uploads;
        public RunModel(Security_firm_projectContext db, ILogger<RunModel> logger, IUploadStorage uploads) { _db = db; _logger = logger; _uploads = uploads; }

        public User? Guard { get; set; }
        public Site? Site { get; set; }
        public string CurrentShift { get; set; } = "Day";
        public PatrolRound? Round { get; set; }
        public string? RoundSiteName { get; set; }
        public List<PatrolCheckpoint> Points { get; set; } = new();
        public Dictionary<int, PatrolScan> Scans { get; set; } = new();
        public List<(PatrolRoute Route, DateTime? Next, bool ShiftOk, int Points)> Routes { get; set; } = new();
        public List<PatrolRound> Recent { get; set; } = new();
        [TempData] public string? Msg { get; set; }
        [TempData] public bool MsgOk { get; set; }

        private async Task<User?> MeAsync() => Guard ??= await GuardIdentity.FindGuardAsync(_db, User.FindFirstValue(ClaimTypes.Name));

        public async Task<IActionResult> OnGetAsync()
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
                RoundSiteName = await _db.Site.Where(s => s.Id == Round.SiteId).Select(s => s.Name).FirstOrDefaultAsync();
                Points = await PatrolService.RoutePointsAsync(_db, Round.PatrolRouteId, Round.SiteId);
                Scans = (await _db.PatrolScans.AsNoTracking().Where(s => s.PatrolRoundId == Round.Id && s.PatrolCheckpointId != null).ToListAsync())
                    .GroupBy(s => s.PatrolCheckpointId!.Value).ToDictionary(g => g.Key, g => g.First());
            }
            else
            {
                Site = await PatrolService.GuardSiteAsync(_db, me);
                if (Site != null)
                {
                    var routes = await _db.PatrolRoutes.AsNoTracking().Include(r => r.Checkpoints).Where(r => r.SiteId == Site.Id && r.IsActive).OrderBy(r => r.Name).ToListAsync();
                    Routes = routes.Where(r => r.Checkpoints.Any())
                        .Select(r => (r, PatrolService.SlotForStart(r, clock, now) ?? PatrolService.NextSlot(r, clock, now), PatrolService.ShiftMatches(r, CurrentShift), r.Checkpoints.Count))
                        .OrderByDescending(x => x.Item3).ThenBy(x => x.Item2 ?? DateTime.MaxValue).ToList();
                }
            }
            var gid = GuardIdentity.CanonicalId(me);
            Recent = await _db.PatrolRounds.AsNoTracking().Include(r => r.Site)
                .Where(r => r.Status != PatrolService.InProgress && (r.GuardUserId == me.Id || r.GuardId == gid))
                .OrderByDescending(r => r.FinishedAt).Take(5).ToListAsync();
            return Page();
        }

        public async Task<IActionResult> OnPostStartAsync(int routeId)
        {
            var me = await MeAsync();
            if (me == null) return Forbid();
            if (await PatrolScanService.OpenRoundForGuardAsync(_db, me) != null) { Msg = "You already have a patrol in progress."; return RedirectToPage(); }
            var site = await PatrolService.GuardSiteAsync(_db, me);
            var route = site == null ? null : await _db.PatrolRoutes.FirstOrDefaultAsync(r => r.Id == routeId && r.SiteId == site.Id && r.IsActive);
            if (route == null || site == null) { Msg = "That route is not available for your site."; return RedirectToPage(); }
            var round = await PatrolService.NewRoundAsync(_db, route, site, me, GuardIdentity.CanonicalId(me));
            if (round.TotalPoints == 0) { Msg = "This route has no active checkpoints yet. Tell your supervisor."; return RedirectToPage(); }
            _db.PatrolRounds.Add(round);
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

        public async Task<IActionResult> OnPostScanAsync(int roundId, string? code, string? lat, string? lng, string? acc, bool typed = false)
        {
            var (round, err) = await RoundAsync(roundId);
            if (round == null) return err!;
            var r = await PatrolScanService.RecordAsync(_db, round, typed ? "Code" : "QR", code, null, D(lat), D(lng), D(acc));
            return new JsonResult(new { ok = r.Ok, message = r.Message, checkpointId = r.CheckpointId, done = r.Done, total = r.Total, already = r.Already });
        }

        public async Task<IActionResult> OnPostGpsAsync(int roundId, int checkpointId, string? lat, string? lng, string? acc)
        {
            var (round, err) = await RoundAsync(roundId);
            if (round == null) return err!;
            var r = await PatrolScanService.RecordAsync(_db, round, "GPS", null, checkpointId, D(lat), D(lng), D(acc));
            return new JsonResult(new { ok = r.Ok, message = r.Message, checkpointId = r.CheckpointId, done = r.Done, total = r.Total, already = r.Already });
        }

        private static readonly string[] PhotoExt = { ".jpg", ".jpeg", ".png", ".webp", ".heic" };

        public async Task<IActionResult> OnPostNoteAsync(int roundId, int checkpointId, string? note, IFormFile? photo)
        {
            var (round, err) = await RoundAsync(roundId);
            if (round == null) return err!;
            var scan = await _db.PatrolScans.FirstOrDefaultAsync(s => s.PatrolRoundId == round.Id && s.PatrolCheckpointId == checkpointId);
            if (scan == null) return new JsonResult(new { ok = false, message = "Check this point first (scan or GPS), then add the note or photo." });
            if (!string.IsNullOrWhiteSpace(note)) scan.Note = EmergencyExitService.Trunc(note.Trim(), 500);
            if (photo != null && photo.Length > 0)
            {
                var ext = Path.GetExtension(photo.FileName ?? "").ToLowerInvariant();
                if (string.IsNullOrEmpty(ext) && (photo.ContentType ?? "").StartsWith("image/")) ext = ".jpg";
                if (!PhotoExt.Contains(ext) || !(photo.ContentType ?? "image/").StartsWith("image/")) return new JsonResult(new { ok = false, message = "Photo must be an image." });
                if (photo.Length > 8 * 1024 * 1024) return new JsonResult(new { ok = false, message = "Photo is too large (max 8 MB)." });
                var dir = _uploads.GetSubdirectory("patrol");
                var file = $"patrol_{round.Id}_{checkpointId}_{Guid.NewGuid():N}{ext}";
                await using (var fs = System.IO.File.Create(Path.Combine(dir, file))) await photo.CopyToAsync(fs);
                scan.PhotoPath = "/uploads/patrol/" + file;
            }
            await _db.SaveChangesAsync();
            return new JsonResult(new { ok = true, message = "Saved." });
        }

        public async Task<IActionResult> OnPostFinishAsync(int roundId)
        {
            var me = await MeAsync();
            var round = me == null ? null : await PatrolScanService.OpenRoundForGuardAsync(_db, me, roundId);
            if (round == null) { Msg = "This patrol is no longer open."; return RedirectToPage(); }
            await PatrolService.FinishAsync(_db, _logger, round, GuardIdentity.CanonicalId(me!));
            MsgOk = round.Status == PatrolService.Completed;
            Msg = round.Status switch
            {
                PatrolService.Completed => $"Patrol complete: {round.DonePoints}/{round.TotalPoints} checkpoints in {PatrolService.FormatDuration(round.Duration)}. Logged in the Digital OB.",
                PatrolService.Late => $"Patrol finished late ({PatrolService.FormatDuration(round.Duration)}). All {round.TotalPoints} checkpoints done. Your supervisor has been told.",
                _ => $"Patrol finished with {round.TotalPoints - round.DonePoints} missed checkpoint(s): {round.MissedList}. Your supervisor has been told."
            };
            return RedirectToPage();
        }
    }
}
