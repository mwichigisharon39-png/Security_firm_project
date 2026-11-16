using System.Security.Claims;
using System.Security.Cryptography;
using Microsoft.EntityFrameworkCore;
using QRCoder;
using Security_firm_project.Data;
using Security_firm_project.Models;

namespace Security_firm_project.Services
{
    /// <summary>
    /// Patrol feature core: checkpoint tokens + QR images, route schedules (EAT), round finishing,
    /// Digital OB entry for every finished round, and missed/late alerts (admin bell + site/zone/region
    /// supervisors + the guard), using the same notification tables as LateCheckIn.
    /// </summary>
    public static class PatrolService
    {
        public const string NotifType = "PatrolAlert";
        public const string InProgress = "InProgress", Completed = "Completed", Incomplete = "Incomplete",
            Late = "Late", Missed = "Missed", Abandoned = "Abandoned";
        public static readonly string[] ProblemStatuses = { Incomplete, Late, Missed, Abandoned };
        public static readonly string[] AllStatuses = { InProgress, Completed, Late, Incomplete, Missed, Abandoned };

        /// <summary>A round can be started this long before its scheduled slot and still count for it.</summary>
        public static readonly TimeSpan EarlyStart = TimeSpan.FromMinutes(30);
        /// <summary>An open round older than this is closed automatically as Abandoned.</summary>
        public static readonly TimeSpan AbandonAfter = TimeSpan.FromHours(12);
        /// <summary>Missed-round detection looks back at most this far (avoids a flood after downtime).</summary>
        public static readonly TimeSpan MissedLookback = TimeSpan.FromHours(6);

        public const string RecordIncidentUrl = "/DigitalOBPages/Index?record=true#newEntryForm";

        // ---------------------------------------------------------------- tokens / QR
        private const string TokenAlphabet = "ABCDEFGHJKLMNPQRSTUVWXYZ23456789";

        public static string NewToken()
        {
            var bytes = RandomNumberGenerator.GetBytes(10);
            var chars = bytes.Select(b => TokenAlphabet[b % TokenAlphabet.Length]).ToArray();
            return "CP" + new string(chars);
        }

        public static async Task<string> UniqueTokenAsync(Security_firm_projectContext db)
        {
            for (var i = 0; i < 10; i++)
            {
                var t = NewToken();
                if (!await db.PatrolCheckpoints.IgnoreQueryFilters().AnyAsync(c => c.Token == t)) return t;
            }
            return "CP" + Guid.NewGuid().ToString("N")[..16].ToUpperInvariant();
        }

        /// <summary>Accepts a bare code ("CPABC...") or any URL carrying ?t=CODE (what the QR encodes).</summary>
        public static string ParseToken(string? raw)
        {
            var s = (raw ?? "").Trim();
            if (s.Length == 0) return "";
            var i = s.IndexOf("t=", StringComparison.OrdinalIgnoreCase);
            if (i >= 0 && (s.Contains('?') || s.Contains('&')))
            {
                s = s[(i + 2)..];
                var amp = s.IndexOfAny(new[] { '&', '#' });
                if (amp >= 0) s = s[..amp];
                s = Uri.UnescapeDataString(s);
            }
            return s.Trim().ToUpperInvariant();
        }

        public static string ScanUrl(HttpRequest req, string token) =>
            $"{req.Scheme}://{req.Host}{req.PathBase}/Patrol/Scan?t={Uri.EscapeDataString(token)}";

        /// <summary>PNG QR code as a data: URI (generated server-side with QRCoder; no CDN).</summary>
        public static string QrDataUri(string text, int pixelsPerModule = 8)
        {
            using var gen = new QRCodeGenerator();
            using var data = gen.CreateQrCode(text, QRCodeGenerator.ECCLevel.M);
            var png = new PngByteQRCode(data).GetGraphic(pixelsPerModule);
            return "data:image/png;base64," + Convert.ToBase64String(png);
        }

        // ---------------------------------------------------------------- time / schedule (EAT)
        public static DateTime ToEat(DateTime utc) => DateTime.SpecifyKind(utc, DateTimeKind.Unspecified).AddHours(3);
        public static DateTime FromEat(DateTime eat) => DateTime.SpecifyKind(eat.AddHours(-3), DateTimeKind.Utc);
        public static string Eat(DateTime? utc, string fmt = "dd MMM HH:mm") => utc.HasValue ? ToEat(utc.Value).ToString(fmt) : "-";

        public static string FormatDuration(TimeSpan? t)
        {
            if (t == null) return "-";
            var m = (int)Math.Round(t.Value.TotalMinutes);
            if (m < 60) return $"{m} min";
            return $"{m / 60} h {m % 60:00} min";
        }

        public static List<TimeSpan> ParseTimes(string? csv)
        {
            var list = new List<TimeSpan>();
            foreach (var part in (csv ?? "").Split(new[] { ',', ';', ' ' }, StringSplitOptions.RemoveEmptyEntries))
            {
                if (TimeSpan.TryParse(part.Trim(), out var t) && t >= TimeSpan.Zero && t < TimeSpan.FromDays(1))
                    list.Add(new TimeSpan(t.Hours, t.Minutes, 0));
            }
            return list.Distinct().OrderBy(t => t).ToList();
        }

        public static string ScheduleLabel(PatrolRoute r)
        {
            var when = r.FrequencyMode == "Fixed"
                ? "at " + string.Join(", ", ParseTimes(r.FixedTimes).Select(t => t.ToString(@"hh\:mm")))
                : $"every {r.IntervalHours ?? 2} h from {(r.AnchorTime ?? TimeSpan.Zero):hh\\:mm}";
            var shift = r.Shift == "Any" ? "any shift" : r.Shift.ToLower() + " shift";
            return $"{when} · {shift} · {r.AllowedMinutes} min per round";
        }

        public record ShiftClock(TimeSpan DayStart, TimeSpan DayEnd);

        public static async Task<ShiftClock> ClockAsync(Security_firm_projectContext db, int orgId)
        {
            var s = orgId > 0 ? await db.ShiftSchedules.IgnoreQueryFilters().AsNoTracking().FirstOrDefaultAsync(x => x.OrganizationId == orgId) : null;
            return new ShiftClock(s?.DayStart ?? new TimeSpan(7, 0, 0), s?.DayEnd ?? new TimeSpan(19, 0, 0));
        }

        /// <summary>"Day" or "Night" for an EAT wall-clock time on the org's shift clock.</summary>
        public static string ShiftAt(ShiftClock clock, DateTime eat)
        {
            var t = eat.TimeOfDay;
            if (clock.DayStart == clock.DayEnd) return "Day";
            return ShiftResolver.InProgress(t, clock.DayStart, clock.DayEnd) ? "Day" : "Night";
        }

        public static bool ShiftMatches(PatrolRoute r, string shift) =>
            string.IsNullOrEmpty(r.Shift) || r.Shift == "Any" || string.Equals(r.Shift, shift, StringComparison.OrdinalIgnoreCase);

        /// <summary>Scheduled slot times (UTC) for the route between fromUtc and toUtc, filtered by the route's shift.</summary>
        public static List<DateTime> SlotsBetween(PatrolRoute r, ShiftClock clock, DateTime fromUtc, DateTime toUtc)
        {
            var result = new List<DateTime>();
            var fromEat = ToEat(fromUtc); var toEat = ToEat(toUtc);
            List<TimeSpan> times;
            if (r.FrequencyMode == "Fixed") times = ParseTimes(r.FixedTimes);
            else
            {
                var step = Math.Clamp(r.IntervalHours ?? 2, 1, 24);
                var anchor = r.AnchorTime ?? TimeSpan.Zero;
                times = new List<TimeSpan>();
                for (var t = anchor; t < anchor + TimeSpan.FromDays(1); t += TimeSpan.FromHours(step))
                    times.Add(TimeSpan.FromTicks(t.Ticks % TimeSpan.TicksPerDay));
                times = times.Distinct().OrderBy(t => t).ToList();
            }
            if (times.Count == 0) return result;
            for (var day = fromEat.Date.AddDays(-1); day <= toEat.Date; day = day.AddDays(1))
                foreach (var t in times)
                {
                    var eat = day + t;
                    if (eat < fromEat || eat > toEat) continue;
                    if (!ShiftMatches(r, ShiftAt(clock, eat))) continue;
                    result.Add(FromEat(eat));
                }
            return result.OrderBy(x => x).ToList();
        }

        /// <summary>The scheduled slot a round started now would cover (start window: slot-30 min .. slot+allowed).</summary>
        public static DateTime? SlotForStart(PatrolRoute r, ShiftClock clock, DateTime nowUtc)
        {
            var slots = SlotsBetween(r, clock, nowUtc - TimeSpan.FromMinutes(r.AllowedMinutes), nowUtc + EarlyStart);
            return slots.Count == 0 ? null : slots.OrderBy(s => Math.Abs((s - nowUtc).TotalMinutes)).First();
        }

        public static DateTime? NextSlot(PatrolRoute r, ShiftClock clock, DateTime nowUtc) =>
            SlotsBetween(r, clock, nowUtc, nowUtc.AddDays(1)).Cast<DateTime?>().FirstOrDefault();

        // ---------------------------------------------------------------- scope helpers
        /// <summary>Sites the caller may manage (admin: whole org; supervisor: SupervisorScope).</summary>
        public static async Task<List<Site>> ScopedSitesAsync(Security_firm_projectContext db, ClaimsPrincipal user)
        {
            var q = await SupervisorScope.ApplyAsync(db, user, db.Site.Include(s => s.Zone).AsNoTracking());
            return await q.OrderBy(s => s.Name).ToListAsync();
        }

        /// <summary>The guard's patrol site: their assigned site, else the site of their open check-in.</summary>
        public static async Task<Site?> GuardSiteAsync(Security_firm_projectContext db, User guard)
        {
            if (!string.IsNullOrWhiteSpace(guard.AssignedSite))
            {
                var name = guard.AssignedSite.Trim().ToLower();
                var s = await db.Site.FirstOrDefaultAsync(x => x.Name.ToLower() == name && (guard.OrganizationId == null || x.OrganizationId == guard.OrganizationId));
                if (s != null) return s;
            }
            var keys = EmergencyExitService.GuardKeys(guard);
            var open = await EmergencyExitService.OpenCheckInAsync(db, keys);
            if (open?.SiteId is int sid) return await db.Site.FirstOrDefaultAsync(x => x.Id == sid);
            return null;
        }

        public static async Task<List<User>> GuardsForSitesAsync(Security_firm_projectContext db, int orgId, IEnumerable<Site> sites)
        {
            var list = sites.ToList();
            var names = list.Select(s => (s.Name ?? "").Trim().ToLower()).Where(n => n.Length > 0).ToList();
            var home = await db.Users.AsNoTracking()
                .Where(u => u.Role == "Guard" && u.OrganizationId == orgId && u.AssignedSite != null && names.Contains(u.AssignedSite.Trim().ToLower()))
                .OrderBy(u => u.Username).ToListAsync();
            // Prefer rostered on-duty guards for today's current shift (simple merge; home still included).
            try
            {
                var shift = await ShiftResolver.ResolveForOrgAsync(db, orgId);
                var today = KenyaTime.Today();
                var rostered = new List<User>();
                foreach (var s in list)
                {
                    var exp = await ShiftRoster.ExpectedGuardsAsync(db, s, today, shift.Name);
                    foreach (var g in exp)
                        if (rostered.All(x => x.Id != g.Id)) rostered.Add(g);
                }
                if (rostered.Count > 0)
                {
                    // Rostered first, then remaining home-site guards.
                    var ids = rostered.Select(r => r.Id).ToHashSet();
                    return rostered.Concat(home.Where(h => !ids.Contains(h.Id))).ToList();
                }
            }
            catch { /* fall back to home list */ }
            return home;
        }

        /// <summary>Ordered active checkpoints for a route (or every active checkpoint on the site for an ad-hoc round).</summary>
        public static async Task<List<PatrolCheckpoint>> RoutePointsAsync(Security_firm_projectContext db, int? routeId, int siteId)
        {
            if (routeId is int rid)
            {
                var links = await db.PatrolRouteCheckpoints.Include(l => l.PatrolCheckpoint)
                    .Where(l => l.PatrolRouteId == rid && l.PatrolCheckpoint != null && l.PatrolCheckpoint.IsActive)
                    .OrderBy(l => l.Order).ThenBy(l => l.Id).ToListAsync();
                return links.Select(l => l.PatrolCheckpoint!).ToList();
            }
            return await db.PatrolCheckpoints.Where(c => c.SiteId == siteId && c.IsActive).OrderBy(c => c.SortOrder).ThenBy(c => c.Name).ToListAsync();
        }

        /// <summary>Creates (does not save) a new in-progress round for a guard on a route.</summary>
        public static async Task<PatrolRound> NewRoundAsync(Security_firm_projectContext db, PatrolRoute route, Site site, User guard, string actor)
        {
            var now = DateTime.UtcNow;
            var orgId = site.OrganizationId ?? guard.OrganizationId ?? 0;
            var clock = await ClockAsync(db, orgId);
            var points = await RoutePointsAsync(db, route.Id, site.Id);
            return new PatrolRound
            {
                OrganizationId = orgId, SiteId = site.Id, PatrolRouteId = route.Id, RouteName = route.Name,
                GuardId = GuardIdentity.CanonicalId(guard), GuardUserId = guard.Id, StartedBy = EmergencyExitService.Trunc(actor, 120),
                StartedAt = now, DueAt = now.AddMinutes(route.AllowedMinutes), ScheduledFor = SlotForStart(route, clock, now),
                Status = InProgress, Shift = ShiftAt(clock, ToEat(now)), TotalPoints = points.Count
            };
        }

        // ---------------------------------------------------------------- finish + OB
        /// <summary>Closes a round: works out done/missed points, status, writes the Digital OB entry and alerts on problems. Saves.</summary>
        public static async Task FinishAsync(Security_firm_projectContext db, ILogger logger, PatrolRound round, string actor, bool abandoned = false)
        {
            if (!round.IsOpen) return;
            var now = DateTime.UtcNow;
            var points = await RoutePointsAsync(db, round.PatrolRouteId, round.SiteId);
            var scans = await db.PatrolScans.Where(s => s.PatrolRoundId == round.Id).ToListAsync();
            var doneIds = scans.Where(s => s.PatrolCheckpointId.HasValue).Select(s => s.PatrolCheckpointId!.Value).ToHashSet();
            var missed = points.Where(p => !doneIds.Contains(p.Id)).Select(p => p.Name).ToList();
            round.TotalPoints = Math.Max(points.Count, doneIds.Count);
            round.DonePoints = doneIds.Count;
            round.FinishedAt = now;
            round.MissedList = missed.Count == 0 ? null : EmergencyExitService.Trunc(string.Join(", ", missed), 1000);
            round.Status = abandoned ? Abandoned
                : missed.Count > 0 ? Incomplete
                : (round.DueAt.HasValue && now > round.DueAt.Value) ? Late
                : Completed;

            var site = await db.Site.IgnoreQueryFilters().FirstOrDefaultAsync(s => s.Id == round.SiteId);
            var dur = FormatDuration(round.Duration);
            var desc = $"Patrol round{(string.IsNullOrEmpty(round.RouteName) ? "" : " \"" + round.RouteName + "\"")} at {site?.Name ?? "site"} by {round.GuardId}: "
                     + $"{round.DonePoints}/{round.TotalPoints} checkpoints in {dur} ({StatusLabel(round.Status)}).";
            if (missed.Count > 0) desc += " Missed: " + string.Join(", ", missed) + ".";
            var notes = scans.Where(s => !string.IsNullOrWhiteSpace(s.Note)).Select(s => $"{s.CheckpointName}: {s.Note}").ToList();
            if (notes.Count > 0) desc += " Notes: " + string.Join("; ", notes);
            var ob = new DigitalOB
            {
                GuardId = string.IsNullOrEmpty(round.GuardId) ? "patrol" : round.GuardId,
                SiteId = round.SiteId, IncidentType = "Patrol", EntryType = "Incident",
                Description = EmergencyExitService.Trunc(desc, 1000), Timestamp = now,
                Priority = round.Status is Incomplete or Abandoned ? "Medium" : "Low",
                Shift = round.Shift == "Night" ? "Night" : "Day",
                // Auto-logged record: closed on creation, no verification queue (VerificationStatus null = treated as verified).
                Status = "Resolved", ResolvedAt = now, ResolvedBy = "Patrol",
                ResolutionNotes = "Automatic patrol log."
            };
            db.DigitalOB.Add(ob);
            await db.SaveChangesAsync();
            round.DigitalOBId = ob.Id;
            await db.SaveChangesAsync();

            if (round.Status != Completed && site != null)
            {
                var what = round.Status switch
                {
                    Incomplete => $"finished with {missed.Count} missed checkpoint(s): {string.Join(", ", missed)}",
                    Late => $"finished late ({dur}, {AllowedFor(round)} min allowed)",
                    Abandoned => $"was left open and closed automatically ({round.DonePoints}/{round.TotalPoints} checkpoints)",
                    _ => round.Status
                };
                await NotifyAsync(db, logger, round, site, $"Patrol at {site.Name} by {round.GuardId} {what}.", "done", actor);
            }
        }

        public static int AllowedFor(PatrolRound r) =>
            r.StartedAt.HasValue && r.DueAt.HasValue ? (int)Math.Round((r.DueAt.Value - r.StartedAt.Value).TotalMinutes) : 0;

        public static string StatusLabel(string s) => s switch
        {
            InProgress => "in progress", Completed => "completed", Incomplete => "incomplete",
            Late => "late", Missed => "not started", Abandoned => "abandoned", _ => s
        };

        public static string StatusBadge(string s) => s switch
        {
            InProgress => "bg-info text-dark", Completed => "bg-success", Late => "bg-warning text-dark",
            Incomplete => "bg-warning text-dark", Missed => "bg-danger", Abandoned => "bg-danger", _ => "bg-secondary"
        };

        public static string StatusText(string s) => s switch
        {
            InProgress => "In progress", Missed => "Missed (not started)", _ => s
        };

        // ---------------------------------------------------------------- alerts
        /// <summary>Supervisors responsible for a site: Site.SupervisorUserId + heads of its zone + heads of the zone's region.</summary>
        public static async Task<List<User>> SupervisorsForSiteAsync(Security_firm_projectContext db, Site site, int orgId)
        {
            var ids = new HashSet<int>();
            if (site.SupervisorUserId is int sid) ids.Add(sid);
            if (site.ZoneId is int zid)
            {
                foreach (var id in await db.SupervisorZones.IgnoreQueryFilters().Where(sz => sz.ZoneId == zid).Select(sz => sz.UserId).ToListAsync()) ids.Add(id);
                var regionId = await db.Zones.IgnoreQueryFilters().Where(z => z.Id == zid).Select(z => z.RegionId).FirstOrDefaultAsync();
                if (regionId is int rid)
                    foreach (var id in await db.SupervisorRegions.IgnoreQueryFilters().Where(sr => sr.RegionId == rid).Select(sr => sr.UserId).ToListAsync()) ids.Add(id);
            }
            if (ids.Count == 0) return new();
            return await db.Users.Where(u => ids.Contains(u.Id) && u.Role == "Supervisor" && (orgId <= 0 || u.OrganizationId == orgId)).ToListAsync();
        }

        /// <summary>
        /// Admin bell (AdminNotification) + supervisors in scope + the guard(s) (UserNotification), one per round+kind (dedup on Link),
        /// plus an audit entry. Never throws. Saves.
        /// </summary>
        public static async Task NotifyAsync(Security_firm_projectContext db, ILogger logger, PatrolRound round, Site site, string msg, string kind, string actor, IEnumerable<User>? extraGuards = null)
        {
            try
            {
                var orgId = round.OrganizationId > 0 ? round.OrganizationId : site.OrganizationId ?? 0;
                var text = EmergencyExitService.Trunc(msg, 300);
                var adminLink = $"/Patrol/Round?id={round.Id}#{kind}";
                if (orgId > 0 && !await db.AdminNotifications.IgnoreQueryFilters().AnyAsync(n => n.OrganizationId == orgId && n.Type == NotifType && n.Link == adminLink))
                    db.AdminNotifications.Add(new AdminNotification { OrganizationId = orgId, Type = NotifType, Message = text, Link = adminLink, CreatedBy = EmergencyExitService.Trunc(actor, 120), CreatedAt = DateTime.UtcNow });

                var sups = await SupervisorsForSiteAsync(db, site, orgId);
                foreach (var s in sups)
                {
                    if (await db.UserNotifications.IgnoreQueryFilters().AnyAsync(n => n.UserId == s.Id && n.Type == NotifType && n.Link == adminLink)) continue;
                    db.UserNotifications.Add(new UserNotification { OrganizationId = orgId > 0 ? orgId : (s.OrganizationId ?? 0), UserId = s.Id, Type = NotifType, Message = text, Link = adminLink });
                }

                var guards = new List<User>();
                if (round.GuardUserId is int gid)
                {
                    var g = await db.Users.FirstOrDefaultAsync(u => u.Id == gid && u.Role == "Guard");
                    if (g != null) guards.Add(g);
                }
                if (extraGuards != null) guards.AddRange(extraGuards.Where(x => guards.All(y => y.Id != x.Id)));
                var guardLink = $"/Patrol/Run#round-{round.Id}-{kind}";
                foreach (var g in guards)
                {
                    if (await db.UserNotifications.IgnoreQueryFilters().AnyAsync(n => n.UserId == g.Id && n.Type == NotifType && n.Link == guardLink)) continue;
                    db.UserNotifications.Add(new UserNotification { OrganizationId = orgId > 0 ? orgId : (g.OrganizationId ?? 0), UserId = g.Id, Type = NotifType, Message = text, Link = guardLink });
                }

                db.AuditLogs.Add(new AuditLog
                {
                    Actor = EmergencyExitService.Trunc(actor, 256), Category = "Patrol", Action = "Patrol Alert",
                    Detail = EmergencyExitService.Trunc($"{msg} Round #{round.Id}; notified {sups.Count} supervisor(s), {guards.Count} guard(s).", 1000),
                    Status = "Warning", Timestamp = DateTime.UtcNow
                });
                await db.SaveChangesAsync();
            }
            catch (Exception ex)
            {
                logger.LogWarning(ex, "Patrol alert for round {Id} failed", round.Id);
            }
        }

        // ---------------------------------------------------------------- cleanup
        /// <summary>Removes patrol data for a site that is being deleted (call before Site.Remove; caller saves).</summary>
        public static async Task RemoveForSiteAsync(Security_firm_projectContext db, int siteId)
        {
            var roundIds = await db.PatrolRounds.IgnoreQueryFilters().Where(r => r.SiteId == siteId).Select(r => r.Id).ToListAsync();
            if (roundIds.Count > 0)
            {
                await db.PatrolScans.IgnoreQueryFilters().Where(s => roundIds.Contains(s.PatrolRoundId)).ExecuteDeleteAsync();
                await db.PatrolRounds.IgnoreQueryFilters().Where(r => r.SiteId == siteId).ExecuteDeleteAsync();
            }
            var routeIds = await db.PatrolRoutes.IgnoreQueryFilters().Where(r => r.SiteId == siteId).Select(r => r.Id).ToListAsync();
            if (routeIds.Count > 0)
                await db.PatrolRouteCheckpoints.Where(l => routeIds.Contains(l.PatrolRouteId)).ExecuteDeleteAsync();
            await db.PatrolRoutes.IgnoreQueryFilters().Where(r => r.SiteId == siteId).ExecuteDeleteAsync();
            await db.PatrolCheckpoints.IgnoreQueryFilters().Where(c => c.SiteId == siteId).ExecuteDeleteAsync();
        }
    }
}
