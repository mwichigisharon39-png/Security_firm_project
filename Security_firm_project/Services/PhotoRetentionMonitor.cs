using Microsoft.EntityFrameworkCore;
using Security_firm_project.Data;

namespace Security_firm_project.Services
{
    /// <summary>
    /// Deletes expired check-in, incident, and resolution photos about once a night
    /// (appsettings "PhotoRetention:CheckHours", default 24). Same shape as PatrolMonitor:
    /// a hosted service with no HTTP context, so tenant filters are open and every property
    /// is cleaned with its own retention days. The attendance row and the incident record stay.
    /// </summary>
    public class PhotoRetentionMonitor : BackgroundService
    {
        private readonly IServiceScopeFactory _scopes;
        private readonly IUploadStorage _uploads;
        private readonly ILogger<PhotoRetentionMonitor> _logger;
        private readonly TimeSpan _interval;

        public PhotoRetentionMonitor(IServiceScopeFactory scopes, IUploadStorage uploads, ILogger<PhotoRetentionMonitor> logger, IConfiguration config)
        {
            _scopes = scopes;
            _uploads = uploads;
            _logger = logger;
            var hours = config.GetValue<int?>("PhotoRetention:CheckHours") ?? 24;
            _interval = TimeSpan.FromHours(Math.Clamp(hours, 12, 36));
        }

        protected override async Task ExecuteAsync(CancellationToken stoppingToken)
        {
            try { await Task.Delay(TimeSpan.FromMinutes(2), stoppingToken); }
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
            var properties = await db.Properties.IgnoreQueryFilters()
                .Select(p => new { p.Id, p.OrganizationId, p.PhotoRetentionDays })
                .ToListAsync(ct);

            var removed = 0;
            foreach (var property in properties)
            {
                ct.ThrowIfCancellationRequested();
                var days = PhotoRetention.DaysOrDefault(property.PhotoRetentionDays);
                var cutoff = DateTime.UtcNow.AddDays(-days);
                removed += await PurgeCheckInsAsync(db, property.Id, property.OrganizationId, cutoff, ct);
                db.ChangeTracker.Clear();
                removed += await PurgeIncidentPhotosAsync(db, property.Id, property.OrganizationId, cutoff, ct);
                db.ChangeTracker.Clear();
                removed += await PurgeResolutionPhotosAsync(db, property.Id, property.OrganizationId, cutoff, ct);
                db.ChangeTracker.Clear();
            }
            if (removed > 0)
                _logger.LogInformation("Photo retention removed {Count} photo(s) across {Properties} properties.", removed, properties.Count);
        }

        private async Task<int> PurgeCheckInsAsync(Security_firm_projectContext db, int propertyId, int orgId, DateTime cutoff, CancellationToken ct)
        {
            var removed = 0;
            var lastId = 0;
            while (!ct.IsCancellationRequested)
            {
                var batch = await db.Attendance.IgnoreQueryFilters()
                    .Where(a => a.PropertyId == propertyId && a.Id > lastId
                        && a.PhotoPath != null && a.PhotoPath != "" && a.Timestamp < cutoff
                        && db.Properties.IgnoreQueryFilters().Any(p => p.Id == a.PropertyId && p.OrganizationId == orgId))
                    .OrderBy(a => a.Id)
                    .Take(100)
                    .ToListAsync(ct);
                if (batch.Count == 0) break;
                lastId = batch[^1].Id;
                var changed = false;
                foreach (var row in batch)
                {
                    if (!PhotoRetention.TryDeleteStoredFile(_uploads, row.PhotoPath, PhotoRetention.AttendanceFolder))
                    {
                        _logger.LogWarning("Could not delete check-in photo for attendance {Id}.", row.Id);
                        continue;
                    }
                    row.PhotoPath = null;
                    row.PhotoRemoved = true;
                    changed = true;
                    removed++;
                }
                if (changed) await db.SaveChangesAsync(ct);
            }
            return removed;
        }

        private async Task<int> PurgeIncidentPhotosAsync(Security_firm_projectContext db, int propertyId, int orgId, DateTime cutoff, CancellationToken ct)
        {
            var removed = 0;
            var lastId = 0;
            while (!ct.IsCancellationRequested)
            {
                var batch = await db.DigitalOB.IgnoreQueryFilters()
                    .Where(d => d.PropertyId == propertyId && d.Id > lastId
                        && d.PhotoPath != null && d.PhotoPath != "" && d.Timestamp < cutoff
                        && d.Property != null && d.Property.OrganizationId == orgId)
                    .OrderBy(d => d.Id)
                    .Take(100)
                    .ToListAsync(ct);
                if (batch.Count == 0) break;
                lastId = batch[^1].Id;
                var changed = false;
                foreach (var row in batch)
                {
                    if (!PhotoRetention.TryDeleteStoredFile(_uploads, row.PhotoPath, PhotoRetention.IncidentFolder))
                    {
                        _logger.LogWarning("Could not delete incident photo for OB {Id}.", row.Id);
                        continue;
                    }
                    row.PhotoPath = null;
                    row.PhotoRemoved = true;
                    changed = true;
                    removed++;
                }
                if (changed) await db.SaveChangesAsync(ct);
            }
            return removed;
        }

        private async Task<int> PurgeResolutionPhotosAsync(Security_firm_projectContext db, int propertyId, int orgId, DateTime cutoff, CancellationToken ct)
        {
            var removed = 0;
            var lastId = 0;
            while (!ct.IsCancellationRequested)
            {
                var batch = await db.DigitalOB.IgnoreQueryFilters()
                    .Where(d => d.PropertyId == propertyId && d.Id > lastId
                        && d.ResolutionPhotoPath != null && d.ResolutionPhotoPath != ""
                        && d.ResolvedAt != null && d.ResolvedAt < cutoff
                        && d.Property != null && d.Property.OrganizationId == orgId)
                    .OrderBy(d => d.Id)
                    .Take(100)
                    .ToListAsync(ct);
                if (batch.Count == 0) break;
                lastId = batch[^1].Id;
                var changed = false;
                foreach (var row in batch)
                {
                    if (!PhotoRetention.TryDeleteStoredFile(_uploads, row.ResolutionPhotoPath, PhotoRetention.ResolutionFolder))
                    {
                        _logger.LogWarning("Could not delete resolution photo for OB {Id}.", row.Id);
                        continue;
                    }
                    row.ResolutionPhotoPath = null;
                    row.ResolutionPhotoRemoved = true;
                    changed = true;
                    removed++;
                }
                if (changed) await db.SaveChangesAsync(ct);
            }
            return removed;
        }
    }
}
