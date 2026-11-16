using Microsoft.EntityFrameworkCore;
using Security_firm_project.Data;
using Security_firm_project.Models;

namespace Security_firm_project.Services
{
    /// <summary>Recording checkpoint visits for a round (QR / typed code / GPS). Never returns coordinates to the caller.</summary>
    public static class PatrolScanService
    {
        public record ScanResult(bool Ok, string Message, int? CheckpointId, string? CheckpointName, int Done, int Total, bool Already = false);

        private static readonly GeofenceService Geo = new();

        public static async Task<PatrolRound?> OpenRoundForGuardAsync(Security_firm_projectContext db, User guard, int? roundId = null)
        {
            var gid = GuardIdentity.CanonicalId(guard);
            var q = db.PatrolRounds.Where(r => r.Status == PatrolService.InProgress && (r.GuardUserId == guard.Id || r.GuardId == gid));
            if (roundId.HasValue) q = q.Where(r => r.Id == roundId);
            return await q.OrderByDescending(r => r.StartedAt).FirstOrDefaultAsync();
        }

        public static async Task<int> DoneCountAsync(Security_firm_projectContext db, int roundId) =>
            await db.PatrolScans.Where(s => s.PatrolRoundId == roundId && s.PatrolCheckpointId != null).Select(s => s.PatrolCheckpointId).Distinct().CountAsync();

        /// <summary>Records a visit. checkpoint is resolved from a QR/typed code, or passed directly for a GPS check.</summary>
        public static async Task<ScanResult> RecordAsync(Security_firm_projectContext db, PatrolRound round, string method,
            string? code, int? checkpointId, double? lat, double? lng, double? acc)
        {
            var points = await PatrolService.RoutePointsAsync(db, round.PatrolRouteId, round.SiteId);
            var total = points.Count;
            PatrolCheckpoint? cp;
            if (method == "GPS") cp = points.FirstOrDefault(p => p.Id == checkpointId);
            else
            {
                var token = PatrolService.ParseToken(code);
                if (token.Length == 0) return new(false, "No code read. Try again.", null, null, await DoneCountAsync(db, round.Id), total);
                cp = points.FirstOrDefault(p => string.Equals(p.Token, token, StringComparison.OrdinalIgnoreCase));
                if (cp == null)
                {
                    var other = await db.PatrolCheckpoints.AsNoTracking().FirstOrDefaultAsync(c => c.Token == token);
                    var msg = other == null ? "That code is not a patrol checkpoint." :
                        other.SiteId != round.SiteId ? $"\"{other.Name}\" belongs to another site." : $"\"{other.Name}\" is not on this route.";
                    return new(false, msg, null, null, await DoneCountAsync(db, round.Id), total);
                }
            }
            if (cp == null) return new(false, "Checkpoint not on this route.", null, null, await DoneCountAsync(db, round.Id), total);

            if (await db.PatrolScans.AnyAsync(s => s.PatrolRoundId == round.Id && s.PatrolCheckpointId == cp.Id))
                return new(true, $"{cp.Name} was already checked.", cp.Id, cp.Name, await DoneCountAsync(db, round.Id), total, true);

            double? distance = null;
            if (cp.HasGps && lat.HasValue && lng.HasValue)
                distance = Math.Round(Geo.CalculateDistanceMeters(cp.Latitude!.Value, cp.Longitude!.Value, lat.Value, lng.Value), 1);

            if (method == "GPS")
            {
                if (!cp.HasGps) return new(false, $"{cp.Name} has no GPS position set. Scan its QR code instead.", cp.Id, cp.Name, await DoneCountAsync(db, round.Id), total);
                if (!lat.HasValue || !lng.HasValue) return new(false, "Your location is not ready yet. Allow location access and wait a moment.", cp.Id, cp.Name, await DoneCountAsync(db, round.Id), total);
                var slack = Math.Min(acc ?? 0, 25);
                if (distance!.Value - slack > cp.RadiusMeters)
                    return new(false, $"You're about {Math.Round(distance.Value)} m from {cp.Name}. Move closer (within {cp.RadiusMeters} m) and try again, or scan the QR code.", cp.Id, cp.Name, await DoneCountAsync(db, round.Id), total);
            }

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
            return new(true, $"{cp.Name} checked.", cp.Id, cp.Name, done, total);
        }
    }
}
