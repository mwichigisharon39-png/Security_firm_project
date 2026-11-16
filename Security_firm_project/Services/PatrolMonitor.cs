using Microsoft.EntityFrameworkCore;
using Security_firm_project.Data;
using Security_firm_project.Models;

namespace Security_firm_project.Services
{
    /// <summary>
    /// Background check every 5 minutes (appsettings "Patrol:CheckMinutes"):
    ///  1. open rounds past their allowed time -> "running late" alert (once);
    ///  2. open rounds older than 12 h -> closed as Abandoned (OB entry + alert);
    ///  3. scheduled slots whose start window has passed with no round -> a Missed round + alert to the guard(s)
    ///     on duty at the site, the site/zone/region supervisors and the admins.
    /// Runs without an HTTP context, so the tenant filters are open; every row carries its OrganizationId.
    /// </summary>
    public class PatrolMonitor : BackgroundService
    {
        private readonly IServiceScopeFactory _scopes;
        private readonly ILogger<PatrolMonitor> _logger;
        private readonly TimeSpan _interval;

        public PatrolMonitor(IServiceScopeFactory scopes, ILogger<PatrolMonitor> logger, IConfiguration config)
        {
            _scopes = scopes; _logger = logger;
            var m = config.GetValue<int?>("Patrol:CheckMinutes") ?? 5;
            _interval = TimeSpan.FromMinutes(Math.Clamp(m, 1, 60));
        }

        protected override async Task ExecuteAsync(CancellationToken stoppingToken)
        {
            try { await Task.Delay(TimeSpan.FromSeconds(45), stoppingToken); } catch (OperationCanceledException) { return; }
            while (!stoppingToken.IsCancellationRequested)
            {
                try { await RunOnceAsync(stoppingToken); }
                catch (Exception ex) when (ex is not OperationCanceledException) { _logger.LogWarning(ex, "Patrol monitor pass failed"); }
                try { await Task.Delay(_interval, stoppingToken); } catch (OperationCanceledException) { return; }
            }
        }

        public async Task RunOnceAsync(CancellationToken ct = default)
        {
            using var scope = _scopes.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<Security_firm_projectContext>();
            const string actor = "Patrol monitor";
            var now = DateTime.UtcNow;

            // 1 + 2: open rounds
            var open = await db.PatrolRounds.IgnoreQueryFilters().Where(r => r.Status == PatrolService.InProgress).ToListAsync(ct);
            foreach (var r in open)
            {
                var site = await db.Site.IgnoreQueryFilters().FirstOrDefaultAsync(s => s.Id == r.SiteId, ct);
                if (site == null) continue;
                if (r.StartedAt.HasValue && now - r.StartedAt.Value > PatrolService.AbandonAfter)
                {
                    await PatrolService.FinishAsync(db, _logger, r, actor, abandoned: true);
                    continue;
                }
                if (r.DueAt.HasValue && now > r.DueAt.Value && r.LateAlertedAt == null)
                {
                    r.LateAlertedAt = now;
                    await db.SaveChangesAsync(ct);
                    var done = await db.PatrolScans.IgnoreQueryFilters().Where(s => s.PatrolRoundId == r.Id).Select(s => s.PatrolCheckpointId).Distinct().CountAsync(ct);
                    await PatrolService.NotifyAsync(db, _logger, r, site,
                        $"Patrol at {site.Name} by {r.GuardId} is running late: {done}/{r.TotalPoints} checkpoints, {PatrolService.AllowedFor(r)} min allowed (started {PatrolService.Eat(r.StartedAt, "HH:mm")} EAT).",
                        "late", actor);
                }
            }

            // 3: scheduled rounds never started
            var routes = await db.PatrolRoutes.IgnoreQueryFilters().Where(r => r.IsActive).ToListAsync(ct);
            var clocks = new Dictionary<int, PatrolService.ShiftClock>();
            foreach (var route in routes)
            {
                if (!await db.PatrolRouteCheckpoints.AnyAsync(l => l.PatrolRouteId == route.Id, ct)) continue;
                if (!clocks.TryGetValue(route.OrganizationId, out var clock))
                    clocks[route.OrganizationId] = clock = await PatrolService.ClockAsync(db, route.OrganizationId);

                var from = new[] { now - PatrolService.MissedLookback, route.CreatedAt }.Max();
                var to = now - TimeSpan.FromMinutes(route.AllowedMinutes);
                if (to <= from) continue;
                var slots = PatrolService.SlotsBetween(route, clock, from, to);
                if (slots.Count == 0) continue;

                var windowStart = slots.Min() - PatrolService.EarlyStart;
                var rounds = await db.PatrolRounds.IgnoreQueryFilters()
                    .Where(r => r.PatrolRouteId == route.Id && ((r.StartedAt != null && r.StartedAt >= windowStart) || (r.ScheduledFor != null && r.ScheduledFor >= windowStart)))
                    .Select(r => new { r.ScheduledFor, r.StartedAt }).ToListAsync(ct);

                foreach (var slot in slots)
                {
                    var covered = rounds.Any(r => r.ScheduledFor == slot
                        || (r.StartedAt.HasValue && r.StartedAt.Value >= slot - PatrolService.EarlyStart && r.StartedAt.Value <= slot.AddMinutes(route.AllowedMinutes)));
                    if (covered) continue;

                    var site = await db.Site.IgnoreQueryFilters().FirstOrDefaultAsync(s => s.Id == route.SiteId, ct);
                    if (site == null) break;

                    // Guards on duty at the site at the slot time (open check-in covering the slot).
                    var onDuty = await db.Attendance.IgnoreQueryFilters()
                        .Where(a => a.SiteId == site.Id && a.Timestamp <= slot && a.Timestamp >= slot.AddHours(-16) && (a.CheckOutTimestamp == null || a.CheckOutTimestamp > slot))
                        .Select(a => a.GuardId).Distinct().ToListAsync(ct);
                    var guards = new List<User>();
                    foreach (var gid in onDuty)
                    {
                        var g = await GuardIdentity.FindGuardAsync(db, gid);
                        if (g != null && guards.All(x => x.Id != g.Id)) guards.Add(g);
                    }

                    var missed = new PatrolRound
                    {
                        OrganizationId = route.OrganizationId > 0 ? route.OrganizationId : site.OrganizationId ?? 0,
                        SiteId = site.Id, PatrolRouteId = route.Id, RouteName = route.Name,
                        GuardId = EmergencyExitService.Trunc(string.Join(", ", guards.Select(GuardIdentity.CanonicalId)), 120),
                        GuardUserId = guards.FirstOrDefault()?.Id, StartedBy = actor,
                        ScheduledFor = slot, Status = PatrolService.Missed,
                        Shift = PatrolService.ShiftAt(clock, PatrolService.ToEat(slot)),
                        TotalPoints = await db.PatrolRouteCheckpoints.CountAsync(l => l.PatrolRouteId == route.Id, ct),
                        FinishedAt = now, AlertedAt = now
                    };
                    db.PatrolRounds.Add(missed);
                    await db.SaveChangesAsync(ct);
                    var who = guards.Count == 0 ? "no guard checked in" : string.Join(", ", guards.Select(GuardIdentity.CanonicalId));
                    await PatrolService.NotifyAsync(db, _logger, missed, site,
                        $"Scheduled patrol \"{route.Name}\" at {site.Name} ({PatrolService.Eat(slot, "HH:mm")} EAT) was not started ({who}).",
                        "missed", actor, guards.Skip(1));
                }
            }
        }
    }
}
