using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using Security_firm_project.Data;
using Security_firm_project.Models;

namespace Security_firm_project.Services
{
    /// <summary>Recording checkpoint visits for a round (QR / typed code / GPS). Never returns coordinates to the caller.</summary>
    public static class PatrolScanService
    {
        /// <summary>
        /// Result of a check. Warn: recorded, but not the checkpoint the guard was sent to (out of order).
        /// Complete: every route checkpoint is now done or skipped, so the round can be finished. NextName: the checkpoint to go to now.
        /// </summary>
        public record ScanResult(bool Ok, string Message, int? CheckpointId, string? CheckpointName, int Done, int Total, bool Already = false,
            bool Warn = false, bool Complete = false, string? NextName = null);

        /// <summary>
        /// NAN13: where a guard is on a route. Next is the first unscanned checkpoint (route order) that was not skipped; once only
        /// skipped ones are left it is the first skipped one again (NAN13b: a skip only defers a checkpoint). Null only when every
        /// checkpoint is scanned, which is the only time a guard's round is complete. NextPosition is 1-based.
        /// </summary>
        public record RoundProgress(List<PatrolCheckpoint> Points, HashSet<int> DoneIds, Dictionary<int, string> Skipped, PatrolCheckpoint? Next)
        {
            public int Total => Points.Count;
            public int NextPosition => Next == null ? 0 : Points.FindIndex(p => p.Id == Next.Id) + 1;
            public bool IsComplete => Next == null;
            public int Remaining => Points.Count(p => !DoneIds.Contains(p.Id));
            /// <summary>Next is a checkpoint the guard skipped earlier and has come back to.</summary>
            public bool NextWasSkipped => Next != null && Skipped.ContainsKey(Next.Id);
        }

        private static readonly GeofenceService Geo = new();

        public static async Task<PatrolRound?> OpenRoundForGuardAsync(Security_firm_projectContext db, User guard, int? roundId = null)
        {
            var gid = GuardIdentity.CanonicalId(guard);
            var q = db.PatrolRounds.Where(r => r.Status == PatrolService.InProgress && (r.GuardUserId == guard.Id || r.GuardId == gid));
            if (roundId.HasValue) q = q.Where(r => r.Id == roundId);
            return await q.OrderByDescending(r => r.StartedAt).FirstOrDefaultAsync();
        }

        /// <summary>"Gate A" or "Gate A (Main Gate)": the bracket is left out when there is no post or it has the same name.</summary>
        public static string CheckpointLabel(string checkpointName, string? postName) =>
            string.IsNullOrWhiteSpace(postName) || string.Equals(postName.Trim(), checkpointName.Trim(), StringComparison.OrdinalIgnoreCase)
                ? checkpointName : $"{checkpointName} ({postName.Trim()})";

        public static async Task<int> DoneCountAsync(Security_firm_projectContext db, int roundId) =>
            await db.PatrolScans.Where(s => s.PatrolRoundId == roundId && s.PatrolCheckpointId != null).Select(s => s.PatrolCheckpointId).Distinct().CountAsync();

        // ---------------------------------------------------------------- skips (NAN13)
        // A skip is kept in PatrolRound.Notes (no schema change), one sentence per skip, e.g.
        //   Skipped checkpoint 3 "West wing": gate locked (10:25 EAT).
        // The round pages already show Notes, the checkpoint stays unscanned so Finish reports it as missed and alerts the supervisor.
        private static readonly Regex SkipRx = new("Skipped checkpoint (\\d+) \"([^\"]+)\": (.*?) \\((\\d\\d:\\d\\d) EAT\\)\\.", RegexOptions.Compiled);

        /// <summary>Skipped checkpoints of a round (checkpoint id to reason), matched by route position and name.</summary>
        public static Dictionary<int, string> SkippedFromNotes(string? notes, List<PatrolCheckpoint> points)
        {
            var map = new Dictionary<int, string>();
            if (string.IsNullOrEmpty(notes)) return map;
            foreach (Match m in SkipRx.Matches(notes))
            {
                var pos = int.Parse(m.Groups[1].Value);
                var name = m.Groups[2].Value;
                var cp = pos >= 1 && pos <= points.Count && string.Equals(SkipName(points[pos - 1].Name), name, StringComparison.OrdinalIgnoreCase)
                    ? points[pos - 1]
                    : points.FirstOrDefault(p => string.Equals(SkipName(p.Name), name, StringComparison.OrdinalIgnoreCase));
                if (cp != null) map[cp.Id] = m.Groups[3].Value;
            }
            return map;
        }

        private static string SkipName(string name) => name.Replace('"', '\'').Trim();

        public static async Task<RoundProgress> ProgressAsync(Security_firm_projectContext db, PatrolRound round)
        {
            var points = await PatrolService.RoutePointsAsync(db, round.PatrolRouteId, round.PropertyId);
            var done = (await db.PatrolScans.Where(s => s.PatrolRoundId == round.Id && s.PatrolCheckpointId != null)
                .Select(s => s.PatrolCheckpointId!.Value).ToListAsync()).ToHashSet();
            var skipped = SkippedFromNotes(round.Notes, points);
            var next = points.FirstOrDefault(p => !done.Contains(p.Id) && !skipped.ContainsKey(p.Id))
                    ?? points.FirstOrDefault(p => !done.Contains(p.Id)); // NAN13b: back to the skipped ones
            return new RoundProgress(points, done, skipped, next);
        }

        /// <summary>
        /// Records the guard's reason for skipping a route checkpoint for now (NAN13b). It stays unscanned: the card moves to the next
        /// unscanned checkpoint and comes back to this one later, and the guard cannot complete the round until it is scanned.
        /// </summary>
        public static async Task<ScanResult> SkipAsync(Security_firm_projectContext db, PatrolRound round, int checkpointId, string? reason, string actor)
        {
            var pr = await ProgressAsync(db, round);
            var cp = pr.Points.FirstOrDefault(p => p.Id == checkpointId);
            ScanResult Fail(string msg) => new(false, msg, cp?.Id, cp?.Name, pr.DoneIds.Count, pr.Total, NextName: pr.Next?.Name);
            if (cp == null) return Fail("That checkpoint is not on this route.");
            if (pr.DoneIds.Contains(cp.Id)) return Fail($"{cp.Name} is already done.");
            if (pr.Skipped.ContainsKey(cp.Id)) return Fail($"{cp.Name} was already skipped.");
            var why = System.Text.RegularExpressions.Regex.Replace((reason ?? "").Trim(), "\\s+", " ").Replace("(", "[").Replace(")", "]");
            if (why.Length < 3) return Fail("Give the reason for skipping this checkpoint.");
            var pos = pr.Points.IndexOf(cp) + 1;
            var head = $"Skipped checkpoint {pos} \"{SkipName(cp.Name)}\": ";
            var tail = $" ({PatrolService.ToEat(DateTime.UtcNow):HH:mm} EAT).";
            var notes = (round.Notes ?? "").Trim();
            var room = 500 - notes.Length - (notes.Length > 0 ? 1 : 0) - head.Length - tail.Length;
            if (room < 3) return Fail("This patrol has too many notes to record another skip. Finish the patrol instead.");
            if (why.Length > Math.Min(room, 200)) why = why[..Math.Min(room, 200)];
            round.Notes = (notes.Length > 0 ? notes + " " : "") + head + why + tail;
            AuditTrail.Add(db, "Patrol", "Patrol checkpoint skipped", actor,
                $"{round.RouteName}: {cp.Name} skipped - {why}", "Warning", round.OrganizationId, round.PropertyId);
            await db.SaveChangesAsync();
            var after = await ProgressAsync(db, round);
            var msg = after.Next == null || after.Next.Id == cp.Id
                ? $"{cp.Name} skipped, but it is the last one left. Scan it to complete the patrol."
                : $"{cp.Name} skipped for now. It comes back after the other checkpoints; the patrol can't be completed until it is scanned.";
            return new(true, msg, cp.Id, cp.Name,
                after.DoneIds.Count, after.Total, Complete: after.IsComplete, NextName: after.Next?.Name);
        }

        /// <summary>Records a visit. checkpoint is resolved from a QR/typed code, or passed directly for a GPS check.</summary>
        public static async Task<ScanResult> RecordAsync(Security_firm_projectContext db, PatrolRound round, string method,
            string? code, int? checkpointId, double? lat, double? lng, double? acc)
        {
            var pr = await ProgressAsync(db, round);
            var points = pr.Points;
            var total = points.Count;
            var nextName = pr.Next?.Name;

            // A property uses one scan method (its own, else the company default). Typed codes and GPS checks always work.
            var flags = await ScanMethods.FlagsAsync(db, round.OrganizationId, round.PropertyId);
            if (!flags.Allows(method))
                return new(false, $"This property uses {flags.Label}, not {ScanMethods.MethodName(method)}. Use {flags.Label}, or type the code printed under the QR.", null, null, pr.DoneIds.Count, total, NextName: nextName);

            PatrolCheckpoint? cp;
            if (method == "GPS") cp = points.FirstOrDefault(p => p.Id == checkpointId);
            else if (method == ScanMethods.Nfc || method == ScanMethods.Rfid)
            {
                // Card / fob / tag: the active tag of this technology in the company, then its checkpoint on this route.
                var uid = ScanMethods.NormalizeUid(code);
                if (uid.Length == 0) return new(false, "No card read. Tap or scan the card or fob again.", null, null, pr.DoneIds.Count, total, NextName: nextName);
                var tag = await db.RfidTags.IgnoreQueryFilters().AsNoTracking()
                    .FirstOrDefaultAsync(t => t.OrganizationId == round.OrganizationId && t.IsActive && t.Technology == method && t.Uid == uid);
                if (tag?.PatrolCheckpointId is not int tagCp)
                {
                    var msg = $"That {method} card or fob is not linked to a checkpoint.";
                    if (pr.Next != null) msg += $" Try the card at {pr.Next.Name} again, or scan its QR code.";
                    return new(false, msg, null, null, pr.DoneIds.Count, total, NextName: nextName);
                }
                cp = points.FirstOrDefault(p => p.Id == tagCp);
                if (cp == null)
                {
                    var other = await db.PatrolCheckpoints.IgnoreQueryFilters().AsNoTracking().FirstOrDefaultAsync(c => c.Id == tagCp && c.OrganizationId == round.OrganizationId);
                    var msg = other == null ? "That card's checkpoint no longer exists." :
                        other.PropertyId != round.PropertyId ? $"\"{other.Name}\" belongs to another property." : $"\"{other.Name}\" is not on this route.";
                    return new(false, msg, null, null, pr.DoneIds.Count, total, NextName: nextName);
                }
            }
            else
            {
                var token = PatrolService.ParseToken(code);
                if (token.Length == 0) return new(false, "No code read. Try again.", null, null, pr.DoneIds.Count, total, NextName: nextName);
                cp = points.FirstOrDefault(p => string.Equals(p.Token, token, StringComparison.OrdinalIgnoreCase));
                if (cp == null)
                {
                    var other = await db.PatrolCheckpoints.AsNoTracking().FirstOrDefaultAsync(c => c.Token == token);
                    var msg = other == null ? "That code is not a patrol checkpoint." :
                        other.PropertyId != round.PropertyId ? $"\"{other.Name}\" belongs to another property." : $"\"{other.Name}\" is not on this route.";
                    if (other == null && pr.Next != null) msg += $" Check the code under the QR at {pr.Next.Name} and try again.";
                    return new(false, msg, null, null, pr.DoneIds.Count, total, NextName: nextName);
                }
            }
            if (cp == null) return new(false, "Checkpoint not on this route.", null, null, pr.DoneIds.Count, total, NextName: nextName);

            // A checkpoint with a legacy "post here" link is named with that post: "Patrol on checkpoint Gate A (Main Gate) done".
            var postName = await db.SecurityPosts.IgnoreQueryFilters().AsNoTracking()
                .Where(p => p.PatrolCheckpointId == cp.Id && p.IsActive).Select(p => p.Name).FirstOrDefaultAsync();
            var label = CheckpointLabel(cp.Name, postName);

            if (pr.DoneIds.Contains(cp.Id))
            {
                var doneBefore = pr.DoneIds.Count;
                return new(true, $"Checkpoint {label} was already done in this patrol - {doneBefore} of {total}.", cp.Id, cp.Name, doneBefore, total, true,
                    Complete: pr.IsComplete, NextName: nextName);
            }

            if (cp.HasGps)
            {
                if (!lat.HasValue || !lng.HasValue)
                    return new(false, "This checkpoint requires your GPS location. Allow location access and try again.", cp.Id, cp.Name, pr.DoneIds.Count, total, NextName: nextName);
                var distanceM = Math.Round(Geo.CalculateDistanceMeters(cp.Latitude!.Value, cp.Longitude!.Value, lat.Value, lng.Value), 1);
                var slack = Math.Min(acc ?? 0, 25);
                if (distanceM - slack > cp.RadiusMeters)
                    return new(false, $"You're about {Math.Round(distanceM)} m from {cp.Name}. Move closer (within {cp.RadiusMeters} m) and try again.", cp.Id, cp.Name, pr.DoneIds.Count, total, NextName: nextName);
            }

            double? distance = cp.HasGps && lat.HasValue && lng.HasValue
                ? Math.Round(Geo.CalculateDistanceMeters(cp.Latitude!.Value, cp.Longitude!.Value, lat.Value, lng.Value), 1)
                : null;

            // NAN13: checkpoints are visited in route order. A valid checkpoint scanned out of order is accepted with a warning
            // ("Expected X") and the guard is still sent to X next. A checkpoint skipped earlier and scanned later is simply recorded.
            var expected = pr.Next;
            var outOfOrder = expected != null && expected.Id != cp.Id && !pr.Skipped.ContainsKey(cp.Id);
            if (outOfOrder)
                AuditTrail.Add(db, "Patrol", "Patrol checkpoint out of order", round.GuardId,
                    $"{round.RouteName}: {cp.Name} checked while {expected!.Name} was expected", "Warning", round.OrganizationId, round.PropertyId);

            var order = points.FindIndex(p => p.Id == cp.Id) + 1;
            db.PatrolScans.Add(new PatrolScan
            {
                OrganizationId = round.OrganizationId, PatrolRoundId = round.Id, PatrolCheckpointId = cp.Id,
                CheckpointName = cp.Name, Order = order, Method = method, ScannedAt = DateTime.UtcNow,
                Latitude = lat, Longitude = lng, AccuracyMeters = acc.HasValue ? Math.Round(acc.Value, 1) : null, DistanceMeters = distance
            });
            await db.SaveChangesAsync();
            var done = await DoneCountAsync(db, round.Id);
            round.DonePoints = done;
            await db.SaveChangesAsync();
            var after = await ProgressAsync(db, round);
            var message = outOfOrder
                ? $"Expected {expected!.Name}. {label} was recorded out of order - {done} of {total}. Go to {expected.Name} next."
                : $"Patrol on checkpoint {label} done - {done} of {total}.";
            return new(true, message, cp.Id, cp.Name, done, total, Warn: outOfOrder, Complete: after.IsComplete, NextName: after.Next?.Name);
        }
    }
}
