using Microsoft.EntityFrameworkCore;
using Security_firm_project.Data;
using Security_firm_project.Models;

namespace Security_firm_project.Services
{
    /// <summary>
    /// The nightly photo pass (appsettings "PhotoRetention:CheckHours", default 24). A hosted service with no HTTP context,
    /// so tenant filters are open and every property follows its own keep period and Photo deletion mode:
    /// <list type="bullet">
    /// <item>Auto: a notice 3 days before photos are deleted; on the announced date the photos in that notice are deleted unless held.
    /// A hold (7, 14 or 30 days) moves the date, with a fresh notice 3 days before it.</item>
    /// <item>Manual: nothing is ever deleted here. Photos past the keep period are due for review, with a notice of how many.</item>
    /// <item>Storage: company usage against the photo storage limit, with a notice at 80% and at 100%, repeated daily while it stays at 80% or more.
    /// Uploads are never blocked.</item>
    /// </list>
    /// "PhotoRetention:OnlyPropertyIds" (comma list) limits a pass to those properties and their companies, for tests.
    /// The attendance row and the incident record stay; only the files and their paths go.
    /// </summary>
    public class PhotoRetentionMonitor : BackgroundService
    {
        private readonly IServiceScopeFactory _scopes;
        private readonly IUploadStorage _uploads;
        private readonly ILogger<PhotoRetentionMonitor> _logger;
        private readonly TimeSpan _interval;
        private readonly TimeSpan _startDelay;
        private readonly HashSet<int>? _only;

        public PhotoRetentionMonitor(IServiceScopeFactory scopes, IUploadStorage uploads, ILogger<PhotoRetentionMonitor> logger, IConfiguration config)
        {
            _scopes = scopes;
            _uploads = uploads;
            _logger = logger;
            var minutes = config.GetValue<int?>("PhotoRetention:CheckMinutes");
            _interval = minutes is int m && m > 0
                ? TimeSpan.FromMinutes(Math.Clamp(m, 1, 36 * 60))
                : TimeSpan.FromHours(Math.Clamp(config.GetValue<int?>("PhotoRetention:CheckHours") ?? 24, 12, 36));
            _startDelay = TimeSpan.FromMinutes(Math.Clamp(config.GetValue<int?>("PhotoRetention:StartDelayMinutes") ?? 2, 0, 60));
            var only = config["PhotoRetention:OnlyPropertyIds"];
            if (!string.IsNullOrWhiteSpace(only))
                _only = only.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                    .Select(x => int.TryParse(x, out var id) ? id : 0).Where(id => id > 0).ToHashSet();
        }

        protected override async Task ExecuteAsync(CancellationToken stoppingToken)
        {
            try { await Task.Delay(_startDelay, stoppingToken); }
            catch (OperationCanceledException) { return; }
            while (!stoppingToken.IsCancellationRequested)
            {
                try { await RunOnceAsync(stoppingToken); }
                catch (Exception ex) when (ex is not OperationCanceledException) { _logger.LogWarning(ex, "Photo retention pass failed"); }
                try { await Task.Delay(_interval, stoppingToken); }
                catch (OperationCanceledException) { return; }
            }
        }

        public async Task RunOnceAsync(CancellationToken ct = default)
        {
            using var scope = _scopes.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<Security_firm_projectContext>();
            var q = db.Properties.IgnoreQueryFilters().Include(p => p.Organization).AsQueryable();
            if (_only != null)
            {
                if (_only.Count == 0) return;
                var only = _only.ToList();
                q = q.Where(p => only.Contains(p.Id));
            }
            var properties = await q.ToListAsync(ct);
            var removed = 0;
            foreach (var p in properties)
            {
                ct.ThrowIfCancellationRequested();
                try { removed += await RunPropertyAsync(db, p, DateTime.UtcNow, ct); }
                catch (Exception ex) when (ex is not OperationCanceledException) { _logger.LogWarning(ex, "Photo pass failed for property {Id}", p.Id); }
                db.ChangeTracker.Clear();
            }
            foreach (var orgId in properties.Select(p => p.OrganizationId).Distinct())
            {
                try { await StorageAsync(db, orgId, properties.Where(p => p.OrganizationId == orgId).ToList(), DateTime.UtcNow, ct); }
                catch (Exception ex) when (ex is not OperationCanceledException) { _logger.LogWarning(ex, "Photo storage check failed for company {Id}", orgId); }
                db.ChangeTracker.Clear();
            }
            if (removed > 0)
                _logger.LogInformation("Photo retention removed {Count} photo(s) across {Properties} properties.", removed, properties.Count);
        }

        private async Task<int> RunPropertyAsync(Security_firm_projectContext db, Property p, DateTime now, CancellationToken ct)
        {
            var property = await db.Properties.IgnoreQueryFilters().Include(x => x.Organization).FirstAsync(x => x.Id == p.Id, ct);
            var clientDays = property.Organization?.ClientPhotoHistoryDays ?? 0;
            var items = await PhotoLibrary.ListAsync(db, _uploads, new[] { property.Id }, ct);
            DateTime Due(PhotoLibrary.PhotoItem i) => PhotoLibrary.DueAt(i, property.PhotoRetentionDays, clientDays);
            var notices = await PhotoLibrary.OpenNotices(db, property.Id).OrderByDescending(n => n.Id).ToListAsync(ct);

            if (PhotoLibrary.IsManual(property))
            {
                // Manual: never delete. Close any Auto notice; keep one review notice with the current count.
                foreach (var n in notices.Where(n => n.Status != PhotoLibrary.NoticeReview)) n.Status = PhotoLibrary.NoticeCancelled;
                var due = items.Where(i => i.Exists && Due(i) <= now).ToList();
                var review = notices.FirstOrDefault(n => n.Status == PhotoLibrary.NoticeReview);
                if (due.Count == 0)
                {
                    if (review != null) review.Status = PhotoLibrary.NoticeCompleted;
                }
                else
                {
                    var isNew = review == null;
                    var grew = review != null && due.Count > review.PhotoCount;
                    review ??= db.PhotoRetentionNotices.Add(new PhotoRetentionNotice
                    {
                        OrganizationId = property.OrganizationId, PropertyId = property.Id, Status = PhotoLibrary.NoticeReview
                    }).Entity;
                    Fill(review, due);
                    if (isNew || grew)
                    {
                        review.NoticeSentAt = now;
                        var first = due.OrderBy(i => i.TakenUtc).First();
                        await PhotoLibrary.NotifyAsync(db, property, PhotoLibrary.NotifReview,
                            $"{PhotoLibrary.Count(due.Count)} at {property.Name} {(due.Count == 1 ? "is" : "are")} due for review.",
                            $"{first.Folder}/{first.DayKey}", "due", ct: ct);
                    }
                }
                await db.SaveChangesAsync(ct);
                return 0;
            }

            // Auto.
            var removed = 0;
            foreach (var n in notices.Where(n => n.Status == PhotoLibrary.NoticeReview)) n.Status = PhotoLibrary.NoticeCancelled;
            var open = notices.FirstOrDefault(n => n.Status is PhotoLibrary.NoticeNotified or PhotoLibrary.NoticeHeld);

            // Rows whose file is already gone: clear the path (nothing to announce), as before.
            var missing = items.Where(i => !i.Exists && Due(i) <= now).ToList();
            if (missing.Count > 0)
                removed += await PhotoLibrary.DeleteAsync(db, _uploads, missing, PhotoLibrary.Actor.Automatic, PhotoLibrary.ModeAutomatic,
                    "Keep period ended.", ct: ct);

            if (open != null && open.Status == PhotoLibrary.NoticeHeld && open.HeldUntil is DateTime until)
            {
                // A fresh notice 3 days before the new date.
                if (now >= until.AddDays(-PhotoLibrary.NoticeDaysAhead))
                {
                    var batch = items.Where(i => i.Exists && Due(i) <= until).ToList();
                    if (batch.Count == 0) open.Status = PhotoLibrary.NoticeCompleted;
                    else
                    {
                        open.Status = PhotoLibrary.NoticeNotified;
                        open.ScheduledDeleteAt = until;
                        open.NoticeSentAt = now;
                        Fill(open, batch);
                        await NotifyAutoAsync(db, property, open, batch, ct);
                    }
                }
                await db.SaveChangesAsync(ct);
                return removed;
            }

            if (open != null && open.Status == PhotoLibrary.NoticeNotified)
            {
                if (open.ScheduledDeleteAt is DateTime at && now >= at)
                {
                    // Announced date passed with no hold: delete the photos in this notice that are still on file and past the keep period.
                    var keys = (open.PhotoKeys ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries).ToHashSet(StringComparer.OrdinalIgnoreCase);
                    var batch = items.Where(i => i.Exists && keys.Contains(i.Key) && Due(i) <= now).ToList();
                    removed += await PhotoLibrary.DeleteAsync(db, _uploads, batch, PhotoLibrary.Actor.Automatic, PhotoLibrary.ModeAutomatic,
                        $"Announced date passed with no reply (notice of {PhotoLibrary.EatShort(open.NoticeSentAt)}).", "notice-" + open.Id, ct);
                    open.Status = PhotoLibrary.NoticeCompleted;
                    await db.SaveChangesAsync(ct);
                    open = null;
                    items = await PhotoLibrary.ListAsync(db, _uploads, new[] { property.Id }, ct);
                }
                else
                {
                    await db.SaveChangesAsync(ct);
                    return removed;
                }
            }

            if (open == null)
            {
                var deleteAt = PhotoLibrary.AnnouncedDeleteUtc(now, PhotoLibrary.NoticeDaysAhead);
                var upcoming = items.Where(i => i.Exists && Due(i) <= deleteAt).ToList();
                if (upcoming.Count > 0)
                {
                    var n = db.PhotoRetentionNotices.Add(new PhotoRetentionNotice
                    {
                        OrganizationId = property.OrganizationId, PropertyId = property.Id, Status = PhotoLibrary.NoticeNotified,
                        NoticeSentAt = now, ScheduledDeleteAt = deleteAt
                    }).Entity;
                    Fill(n, upcoming);
                    await NotifyAutoAsync(db, property, n, upcoming, ct);
                }
            }
            await db.SaveChangesAsync(ct);
            return removed;
        }

        private static void Fill(PhotoRetentionNotice n, List<PhotoLibrary.PhotoItem> batch)
        {
            n.PhotoCount = batch.Count;
            n.CheckInCount = batch.Count(i => i.Folder == "checkin");
            n.IncidentCount = batch.Count(i => i.Folder == "incidents");
            n.ResolutionCount = batch.Count(i => i.Folder == "resolutions");
            n.PatrolCount = batch.Count(i => i.Folder == "patrol");
            n.PhotoKeys = string.Join(",", batch.Select(i => i.Key));
        }

        private static Task NotifyAutoAsync(Security_firm_projectContext db, Property p, PhotoRetentionNotice n, List<PhotoLibrary.PhotoItem> batch, CancellationToken ct)
        {
            var first = batch.OrderBy(i => i.TakenUtc).First();
            return PhotoLibrary.NotifyAsync(db, p, PhotoLibrary.NotifAuto,
                $"{PhotoLibrary.Count(batch.Count)} at {p.Name} will be deleted on {PhotoLibrary.EatDay(n.ScheduledDeleteAt!.Value)}.",
                $"{first.Folder}/{first.DayKey}", "due", ct: ct);
        }

        /// <summary>Company storage against the limit: notices at 80% and 100%, daily while it stays at 80% or more. Never blocks uploads.</summary>
        private async Task StorageAsync(Security_firm_projectContext db, int orgId, List<Property> scope, DateTime now, CancellationToken ct)
        {
            var org = await db.Organizations.IgnoreQueryFilters().FirstOrDefaultAsync(o => o.Id == orgId, ct);
            if (org == null) return;
            var usage = await PhotoLibrary.UsageAsync(db, _uploads, orgId, ct);
            var pct = usage.Percent;
            var today = PatrolService.ToEat(now).Date;
            bool SentToday(DateTime? at) => at is DateTime t && PatrolService.ToEat(t).Date >= today;
            if (pct < 80)
            {
                org.PhotoStorageNotified80At = null;
                org.PhotoStorageNotified100At = null;
                await db.SaveChangesAsync(ct);
                return;
            }
            if (pct < 100) org.PhotoStorageNotified100At = null;
            var full = pct >= 100;
            if (full ? SentToday(org.PhotoStorageNotified100At) : SentToday(org.PhotoStorageNotified80At)) { await db.SaveChangesAsync(ct); return; }

            var type = full ? PhotoLibrary.NotifStorage100 : PhotoLibrary.NotifStorage80;
            var used = PhotoLibrary.Size(usage.OrgBytes);
            var limit = PhotoLibrary.Size(usage.LimitBytes);
            var msg = full
                ? $"Photo storage is full: {used} of {limit} ({pct:0}%). Download or delete older photos now. Guards can still take photos."
                : $"Photo storage is at {pct:0}% ({used} of {limit}). Download or delete older photos. Guards can still take photos.";
            // One notice per property in this pass (so each property admin gets it with their own oldest folder); Operations gets one.
            var props = await db.Properties.IgnoreQueryFilters().Where(p => p.OrganizationId == orgId).ToListAsync(ct);
            if (_only != null) props = props.Where(p => scope.Any(s => s.Id == p.Id)).ToList();
            var all = await PhotoLibrary.ListAsync(db, _uploads, props.Select(p => p.Id).ToList(), ct);
            var oldest = PhotoLibrary.Oldest(all);
            var opsProperty = oldest == null ? props.FirstOrDefault() : props.First(p => p.Id == oldest.PropertyId);
            if (opsProperty == null) return;
            db.AdminNotifications.Add(new AdminNotification
            {
                OrganizationId = orgId, Type = type, Message = PhotoLibrary.Trunc(msg, 300), CreatedBy = "Photo cleaner", CreatedAt = now,
                Link = PhotoLibrary.OpsPhotosUrl(opsProperty.Id, oldest == null ? null : $"{oldest.Folder}/{oldest.MonthKey}")
            });
            foreach (var p in props)
            {
                var o = PhotoLibrary.Oldest(all.Where(i => i.PropertyId == p.Id));
                p.Organization ??= org;
                var admins = await db.PropertyAdmins.IgnoreQueryFilters().Where(a => a.PropertyId == p.Id).Select(a => a.UserId).Distinct().ToListAsync(ct);
                foreach (var uid in admins)
                    db.UserNotifications.Add(new UserNotification
                    {
                        OrganizationId = orgId, UserId = uid, Type = type, Message = PhotoLibrary.Trunc(msg, 300), IsUrgent = full, CreatedAt = now,
                        Link = PhotoLibrary.Trunc(PhotoLibrary.PaPhotosUrl(p, o == null ? null : $"{o.Folder}/{o.MonthKey}"), 300)
                    });
            }
            if (full) org.PhotoStorageNotified100At = now;
            org.PhotoStorageNotified80At = now;
            await db.SaveChangesAsync(ct);
        }
    }
}
