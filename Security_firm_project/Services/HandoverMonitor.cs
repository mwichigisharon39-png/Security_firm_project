using Microsoft.EntityFrameworkCore;
using Security_firm_project.Data;
using Security_firm_project.Models;

namespace Security_firm_project.Services
{
    /// <summary>
    /// Background check every 5 minutes (appsettings "Handover:CheckMinutes"), like PatrolMonitor:
    ///  1. submitted handovers with no relief checked in "Handover:NoReliefMinutes" (15) after the shift end -> No relief + alert
    ///     (outgoing guard, property/zone/region supervisors, admin bell);
    ///  2. guards still checked in that long after their shift end with no handover and nobody else checked in at the property
    ///     -> a No relief handover is created + alert;
    ///  3. open no-relief handovers: extra time of the outgoing guard kept up to date; urgent alert at "Handover:UrgentMinutes" (120).
    /// Relief check-ins close the no-relief handover (Covered, time to cover) from the check-in page; this pass also links
    /// any check-in it finds. Runs without an HTTP context, so the tenant filters are open; every row carries its OrganizationId.
    /// </summary>
    public class HandoverMonitor : BackgroundService
    {
        private readonly IServiceScopeFactory _scopes;
        private readonly ILogger<HandoverMonitor> _logger;
        private readonly IConfiguration _config;

        public HandoverMonitor(IServiceScopeFactory scopes, ILogger<HandoverMonitor> logger, IConfiguration config)
        {
            _scopes = scopes; _logger = logger; _config = config;
        }

        protected override async Task ExecuteAsync(CancellationToken stoppingToken)
        {
            try { await Task.Delay(TimeSpan.FromSeconds(60), stoppingToken); } catch (OperationCanceledException) { return; }
            while (!stoppingToken.IsCancellationRequested)
            {
                try { await RunOnceAsync(stoppingToken); }
                catch (Exception ex) when (ex is not OperationCanceledException) { _logger.LogWarning(ex, "Handover monitor pass failed"); }
                var mins = ShiftHandoverService.Load(_config).CheckMinutes;
                try { await Task.Delay(TimeSpan.FromMinutes(mins), stoppingToken); } catch (OperationCanceledException) { return; }
            }
        }

        public async Task RunOnceAsync(CancellationToken ct = default)
        {
            using var scope = _scopes.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<Security_firm_projectContext>();
            const string actor = "Handover monitor";
            var set = ShiftHandoverService.Load(_config);
            var now = DateTime.UtcNow;
            var noReliefCut = now.AddMinutes(-set.NoReliefMinutes);
            var lookback = now.AddHours(-24);

            // 1. Submitted, nobody linked, past the no-relief limit.
            var waiting = await db.ShiftHandovers.IgnoreQueryFilters().Include(h => h.Property)
                .Where(h => h.Status == ShiftHandoverService.Submitted && h.IncomingAttendanceId == null
                    && h.ShiftEndUtc <= noReliefCut && h.ShiftEndUtc >= lookback)
                .ToListAsync(ct);
            foreach (var h in waiting)
            {
                if (await TryLinkAsync(db, h, set, ct)) continue;
                await MarkNoReliefAsync(db, h, now, actor);
            }

            // 2. Still checked in past the shift end, no handover at all.
            var open = await db.Attendance.IgnoreQueryFilters().Include(a => a.Property)
                .Where(a => a.CheckOutTimestamp == null && a.Timestamp >= OnDuty.HardCutUtc() && (a.ExtendedUntilUtc ?? a.PlannedEndUtc ?? a.Timestamp.AddHours(OnDuty.FallbackShiftHours)) >= OnDuty.GraceCutUtc() && a.PropertyId != null)
                .ToListAsync(ct);
            foreach (var att in open)
            {
                if (att.Property == null) continue;
                if (await db.ShiftHandovers.IgnoreQueryFilters().AnyAsync(h => h.OutgoingAttendanceId == att.Id, ct)) continue;
                var guard = await GuardIdentity.FindGuardAsync(db, att.GuardId);
                if (guard == null) continue;
                var orgId = att.Property.OrganizationId;
                if (orgId <= 0) continue;
                var w = await ShiftHandoverService.WindowForAsync(db, orgId, att, guard?.Id);
                if (w.EndUtc > noReliefCut || w.EndUtc < now.AddHours(-12)) continue;

                // Someone else checked in at the property around/after the shift end: relief is there, the guard just
                // has not handed over yet -> reminder only.
                // NAN-20: only the expected relief (next-shift roster / post, on duty, inside the geofence) counts.
                var outPosts = await ShiftHandoverService.PostIdsForGuardAsync(db, att.Property.Id, guard!.Id, att.Shift, att.Timestamp);
                var spec = new ShiftHandoverService.ReliefSpec(orgId, att.Property.Id, outPosts.Count > 0 ? outPosts[0] : (int?)null, w.StartUtc, w.EndUtc, w.Name, guard.Id, att.Id);
                var exp = await ShiftHandoverService.ExpectedReliefAsync(db, spec);
                var reliefThere = false;
                foreach (var ra in await db.Attendance.IgnoreQueryFilters()
                             .Where(a => a.PropertyId == att.PropertyId && a.Id != att.Id && a.CheckOutTimestamp == null && a.Timestamp >= OnDuty.HardCutUtc() && (a.ExtendedUntilUtc ?? a.PlannedEndUtc ?? a.Timestamp.AddHours(OnDuty.FallbackShiftHours)) >= OnDuty.GraceCutUtc() && a.GuardId != att.GuardId).ToListAsync(ct))
                {
                    var rg = await GuardIdentity.FindGuardAsync(db, ra.GuardId);
                    if (rg != null && await ShiftHandoverService.IsExpectedReliefAsync(db, set, spec, rg, ra, exp)) { reliefThere = true; break; }
                }
                if (reliefThere)
                {
                    var gid = guard.Id;
                    if (!await db.UserNotifications.IgnoreQueryFilters().AnyAsync(n => n.UserId == gid && n.Link == $"/Handovers/Submit#att-{att.Id}", ct))
                    {
                        db.UserNotifications.Add(new UserNotification { OrganizationId = orgId, UserId = gid, Type = ShiftHandoverService.NotifType,
                            Message = $"Your {w.Name} shift at {att.Property!.Name} has ended and your relief is on site: submit your handover, then check out.",
                            Link = $"/Handovers/Submit#att-{att.Id}" });
                        await db.SaveChangesAsync(ct);
                    }
                    continue;
                }

                var h = ShiftHandoverService.NewFor(orgId, att.Property, att, guard, w);
                h.SummaryJson = ShiftHandoverService.ToJson(await ShiftHandoverService.BuildSummaryAsync(db, att.Property.Id, w.StartUtc, now));
                db.ShiftHandovers.Add(h);
                await db.SaveChangesAsync(ct);
                h.Property = att.Property;
                await MarkNoReliefAsync(db, h, now, actor);
            }

            // 3. Open no-relief: extra time + urgent escalation. NAN-43: looks back 36h so extended shifts keep their extra time up to date.
            var noReliefLookback = now.AddHours(-OnDuty.HardCapHours);
            var noRelief = await db.ShiftHandovers.IgnoreQueryFilters().Include(h => h.Property)
                .Where(h => h.Status == ShiftHandoverService.NoRelief && h.ShiftEndUtc >= noReliefLookback)
                .ToListAsync(ct);
            foreach (var h in noRelief)
            {
                if (h.Property == null) continue;
                if (await TryLinkAsync(db, h, set, ct)) continue;
                if (h.OutgoingCheckedOutAt == null)
                {
                    h.ExtraMinutes = Math.Max(0, (int)Math.Round((now - h.ShiftEndUtc).TotalMinutes));
                    await db.SaveChangesAsync(ct);
                }
                if (h.UrgentAlertedAt == null && now >= h.ShiftEndUtc.AddMinutes(set.UrgentMinutes))
                {
                    h.UrgentAlertedAt = now;
                    await db.SaveChangesAsync(ct);
                    await ShiftHandoverService.NotifyAsync(db, _logger, h, h.Property,
                        $"URGENT: still no relief at {h.Property.Name}. The {h.ShiftName} shift ended {ShiftHandoverService.Eat(h.ShiftEndUtc, "HH:mm")} EAT ({ShiftHandoverService.Mins((int)(now - h.ShiftEndUtc).TotalMinutes)} ago); {h.OutgoingGuardId} {(h.OutgoingCheckedOutAt == null ? "is still on site" : "has left")}. Assign cover now.",
                        "urgent", actor, toOutgoing: true, urgent: true);
                }
            }

            // 4. Post-level handovers: relief checked in first, waiting for the handover / the acceptance.
            await RemindPendingAsync(db, set, now, lookback, actor, ct);

            // 5. NAN-21: supervisor-held handovers. Link a substitute already on site; once the outgoing guard has left, alert the
            //    property's supervisors (once) when nobody has checked in within the property's UncoveredAlertMinutes.
            await CheckSupervisorHeldAsync(db, set, now, lookback, actor, ct);

            // 6. NAN-43: long shifts. One alert to the supervisors and the guard 1 hour before the company maximum shift length,
            //    and one when it is reached (deduplicated by link).
            //    Uses its own query: at the 36-hour system cap a check-in drops out of `open`, so the "reached" alert needs rows up to 1h past it.
            var limitCut = now.AddHours(-(OnDuty.HardCapHours + 1));
            var limitRows = await db.Attendance.IgnoreQueryFilters().Include(a => a.Property)
                .Where(a => a.CheckOutTimestamp == null && a.PropertyId != null && a.Timestamp >= limitCut)
                .ToListAsync(ct);
            await CheckShiftLimitsAsync(db, limitRows, now, ct);
        }

        public const string ShiftLimitNotifType = "ShiftLimit";

        private async Task CheckShiftLimitsAsync(Security_firm_projectContext db, List<Attendance> open, DateTime now, CancellationToken ct)
        {
            var orgIds = open.Where(a => a.Property != null).Select(a => a.Property!.OrganizationId).Distinct().ToList();
            if (orgIds.Count == 0) return;
            var orgs = await db.Organizations.IgnoreQueryFilters().AsNoTracking().Where(o => orgIds.Contains(o.Id)).ToDictionaryAsync(o => o.Id, ct);
            foreach (var att in open)
            {
                if (att.Property == null || att.CheckOutTimestamp != null) continue;
                var max = OnDuty.MaxHours(orgs.GetValueOrDefault(att.Property.OrganizationId));
                var limit = att.Timestamp.AddHours(max);
                if (now < limit.AddHours(-1)) continue;
                var reached = now >= limit;
                var link = $"/Supervisor/Attendance?limit={(reached ? "reached" : "soon")}#att-{att.Id}";
                if (await db.UserNotifications.IgnoreQueryFilters().AnyAsync(n => n.Link == link, ct)) continue;
                var limitEat = PatrolService.ToEat(limit);
                var msg = reached
                    ? $"{att.GuardId} at {att.Property.Name} has reached the {max}-hour maximum shift (checked in {PatrolService.ToEat(att.Timestamp):ddd HH:mm}). Send relief now."
                    : $"{att.GuardId} at {att.Property.Name} reaches the {max}-hour maximum shift at {limitEat:HH:mm}. Arrange relief.";
                await ShiftExtension.NotifySupervisorsAsync(db, att.Property, msg, link, null, urgent: reached);
                var guard = await GuardIdentity.FindGuardAsync(db, att.GuardId);
                if (guard != null)
                    db.UserNotifications.Add(new UserNotification
                    {
                        OrganizationId = att.Property.OrganizationId, UserId = guard.Id, Type = ShiftLimitNotifType, IsUrgent = reached,
                        Message = EmergencyExitService.Trunc(reached
                            ? $"You have reached the {max}-hour maximum shift. Your supervisor has been told to send relief."
                            : $"Your shift reaches the {max}-hour maximum at {limitEat:HH:mm}. Your supervisor has been told.", 300),
                        Link = $"/Guard/Dashboard?limit={(reached ? "reached" : "soon")}#extend-{att.Id}"
                    });
                db.AuditLogs.Add(new AuditLog
                {
                    Actor = "Handover monitor", Category = "Attendance", Action = reached ? "Shift limit reached" : "Shift limit soon",
                    Detail = $"Attendance #{att.Id} | Guard: {att.GuardId} | Property: {att.Property.Name} | Max {max}h | Limit {limitEat:yyyy-MM-dd HH:mm} EAT",
                    Status = "Warning", Timestamp = now, PropertyId = att.PropertyId
                });
                await db.SaveChangesAsync(ct);
            }
        }

        private async Task CheckSupervisorHeldAsync(Security_firm_projectContext db, ShiftHandoverService.Settings set, DateTime now, DateTime lookback, string actor, CancellationToken ct)
        {
            var held = await db.ShiftHandovers.IgnoreQueryFilters().Include(h => h.Property)
                .Where(h => h.HandoverType == ShiftHandoverService.TypeViaSupervisor
                    && (h.Status == ShiftHandoverService.AwaitingSupervisor || h.Status == ShiftHandoverService.HeldBySupervisor)
                    && h.IncomingAttendanceId == null && h.TakenOverAt == null && h.OverriddenAt == null && h.ShiftEndUtc >= lookback.AddHours(-24))
                .ToListAsync(ct);
            foreach (var h in held)
            {
                if (h.Property == null) continue;
                if (h.SubstituteGuardUserId != null && await TryLinkAsync(db, h, set, ct)) continue;
                if (h.OutgoingCheckedOutAt is not DateTime left) continue;
                var limit = h.Property.UncoveredAlertMinutes > 0 ? h.Property.UncoveredAlertMinutes : 30;
                if (now < left.AddMinutes(limit)) continue;
                var mins = (int)Math.Round((now - left).TotalMinutes);
                var who = h.SubstituteGuardId != null ? $"Substitute {h.SubstituteGuardId} has not checked in" : "No substitute has been assigned or checked in";
                // Once per handover: skip when the uncovered alert already exists (NotifyAsync also writes an audit row each call).
                var link = $"/Handovers/Detail?id={h.Id}#uncovered";
                if (await db.UserNotifications.IgnoreQueryFilters().AnyAsync(n => n.Link == link, ct)
                    || await db.AdminNotifications.IgnoreQueryFilters().AnyAsync(n => n.Link == link, ct)) continue;
                await ShiftHandoverService.NotifyAsync(db, _logger, h, h.Property,
                    $"UNCOVERED: {h.Property.Name} has had no guard for {ShiftHandoverService.Mins(mins)} - {h.OutgoingGuardId} left at {ShiftHandoverService.Eat(left, "HH:mm")} EAT. {who} (limit {limit} min).",
                    "uncovered", actor, urgent: true);
            }
        }

        /// <summary>
        /// Relief checked in first: remind the outgoing guard (and alert the supervisor) when they have not handed over, and
        /// remind the incoming guard (and supervisor) when a submitted handover is still not accepted. One alert per handover and kind.
        /// </summary>
        private async Task RemindPendingAsync(Security_firm_projectContext db, ShiftHandoverService.Settings set, DateTime now, DateTime lookback, string actor, CancellationToken ct)
        {
            var cut = now.AddMinutes(-set.PendingReminderMinutes);
            var notHandedOver = await db.ShiftHandovers.IgnoreQueryFilters().Include(h => h.Property).Include(h => h.SecurityPost)
                .Where(h => h.Status == ShiftHandoverService.Pending && h.SubmittedAt == null && h.OverriddenAt == null
                    && h.IncomingCheckedInAt != null && h.IncomingCheckedInAt <= cut && h.CreatedAt >= lookback)
                .ToListAsync(ct);
            foreach (var h in notHandedOver)
            {
                if (h.Property == null) continue;
                await ShiftHandoverService.NotifyAsync(db, _logger, h, h.Property,
                    $"{h.OutgoingGuardId} has not handed over at {ShiftHandoverService.Where(h)}: {h.IncomingGuardId} checked in {ShiftHandoverService.Eat(h.IncomingCheckedInAt, "HH:mm")} EAT and is waiting. The outgoing guard cannot check out until the handover is accepted.",
                    "pending-late", actor, toOutgoing: true);
            }

            var notAccepted = await db.ShiftHandovers.IgnoreQueryFilters().Include(h => h.Property).Include(h => h.SecurityPost)
                .Where(h => h.Status == ShiftHandoverService.Submitted && h.IncomingAttendanceId != null && h.TakenOverAt == null && h.OverriddenAt == null
                    && h.SubmittedAt != null && h.SubmittedAt <= cut && h.CreatedAt >= lookback)
                .ToListAsync(ct);
            foreach (var h in notAccepted)
            {
                if (h.Property == null) continue;
                await ShiftHandoverService.NotifyAsync(db, _logger, h, h.Property,
                    $"{h.IncomingGuardId} has not accepted the handover from {h.OutgoingGuardId} at {ShiftHandoverService.Where(h)} (submitted {ShiftHandoverService.Eat(h.SubmittedAt, "HH:mm")} EAT). {h.OutgoingGuardId} stays locked in until it is accepted or you approve it.",
                    "accept-late", actor);
                await ShiftHandoverService.NotifyGuardAsync(db, h.IncomingGuardUserId, h, $"Please check the keys and equipment and accept the handover from {h.OutgoingGuardId}.", $"/Handovers/TakeOver?id={h.Id}#remind");
                await db.SaveChangesAsync(ct);
            }
        }

        private async Task<bool> TryLinkAsync(Security_firm_projectContext db, ShiftHandover h, ShiftHandoverService.Settings set, CancellationToken ct)
        {
            // NAN-20: open check-ins only (never a guard who already left), and only the expected relief.
            var spec = ShiftHandoverService.SpecOf(h);
            var exp = await ShiftHandoverService.ExpectedReliefAsync(db, spec);
            var atts = await db.Attendance.IgnoreQueryFilters()
                .Where(a => a.PropertyId == h.PropertyId && a.Id != h.OutgoingAttendanceId && a.CheckOutTimestamp == null && a.Timestamp >= OnDuty.HardCutUtc() && (a.ExtendedUntilUtc ?? a.PlannedEndUtc ?? a.Timestamp.AddHours(OnDuty.FallbackShiftHours)) >= OnDuty.GraceCutUtc() && a.IsWithinGeofence
                    && a.Timestamp >= h.ShiftStartUtc && a.GuardId != h.OutgoingGuardId)
                .OrderBy(a => a.Timestamp).ToListAsync(ct);
            foreach (var a in atts)
            {
                var g = await GuardIdentity.FindGuardAsync(db, a.GuardId);
                if (g == null) continue;
                if (h.OutgoingGuardUserId == g.Id) continue;
                if (await db.ShiftHandovers.IgnoreQueryFilters().AnyAsync(x => x.IncomingAttendanceId == a.Id, ct)) continue;
                if (!await ShiftHandoverService.IsExpectedReliefAsync(db, set, spec, g, a, exp)) continue;
                await ShiftHandoverService.OnGuardCheckedInAsync(db, _config, _logger, g, a);
                await db.Entry(h).ReloadAsync(ct);
                if (h.IncomingAttendanceId != null) return true;
            }
            return false;
        }

        private async Task MarkNoReliefAsync(Security_firm_projectContext db, ShiftHandover h, DateTime now, string actor)
        {
            h.Status = ShiftHandoverService.NoRelief;
            h.NoReliefAt = now;
            if (h.OutgoingCheckedOutAt == null) h.ExtraMinutes = Math.Max(0, (int)Math.Round((now - h.ShiftEndUtc).TotalMinutes));
            h.UpdatedAt = now;
            await db.SaveChangesAsync();
            var property = h.Property ?? await db.Properties.IgnoreQueryFilters().FirstAsync(s => s.Id == h.PropertyId);
            await ShiftHandoverService.NotifyAsync(db, _logger, h, property,
                $"No relief at {property.Name}: nobody has checked in {ShiftHandoverService.Mins((int)(now - h.ShiftEndUtc).TotalMinutes)} after the {h.ShiftName} shift ended ({ShiftHandoverService.Eat(h.ShiftEndUtc, "HH:mm")} EAT). {h.OutgoingGuardId} {(h.OutgoingCheckedOutAt == null ? "is still on site (extra time is being recorded)" : "has checked out")}. Assign cover from the roster.",
                "norelief", actor, toOutgoing: true);
        }
    }
}
