using System.Globalization;
using System.IO.Compression;
using System.Security.Claims;
using Microsoft.EntityFrameworkCore;
using Security_firm_project.Data;
using Security_firm_project.Models;

namespace Security_firm_project.Services
{
    /// <summary>
    /// The photos a property keeps (check-in, check-out, incident, resolution, incident update and patrol), shown as folders
    /// (type, then month, then day) on Settings → Photos. One place for listing, the due dates, deleting with a log row,
    /// zipping with a log row, the storage figures and the photo notices. Guard profile photos and logos are not part of it.
    /// </summary>
    public static class PhotoLibrary
    {
        // Log kinds (PhotoDeletionLog.PhotoKind).
        public const string KindCheckIn = "CheckIn";
        public const string KindIncident = "Incident";
        public const string KindResolution = "Resolution";
        public const string KindIncidentUpdate = "IncidentUpdate";
        public const string KindPatrol = "Patrol";
        public const string KindProfile = "Profile";

        // Deletion modes (PhotoDeletionLog.Mode).
        public const string ModeManual = "Manual";
        public const string ModeAutomatic = "Automatic";
        public const string ModeRecordDelete = "RecordDelete";
        public const string ModeOrphanSweep = "OrphanSweep";
        public const string ModeSettingChange = "SettingChange";

        // Property.PhotoDeletionMode values.
        public const string DeletionAuto = "Auto";
        public const string DeletionManual = "Manual";

        // Notice statuses.
        public const string NoticeNotified = "Notified";
        public const string NoticeHeld = "Held";
        public const string NoticeProceeded = "Proceeded";
        public const string NoticeCompleted = "Completed";
        public const string NoticeCancelled = "Cancelled";
        public const string NoticeReview = "Review";

        // Notification types (AdminNotification / UserNotification).
        public const string NotifAuto = "PhotoRetention";
        public const string NotifReview = "PhotoRetentionReview";
        public const string NotifStorage80 = "PhotoStorage80";
        public const string NotifStorage100 = "PhotoStorage100";
        public static readonly string[] NotifTypes = { NotifAuto, NotifReview, NotifStorage80, NotifStorage100 };

        public const int NoticeDaysAhead = 3;
        public static readonly int[] HoldChoices = { 7, 14, 30 };
        public const int MinLimitMb = 100;
        public const int MaxLimitMb = 20480;
        public const int DefaultLimitMb = 2048;

        public sealed record FolderDef(string Key, string Label, string Color, string Icon);

        /// <summary>Top-level folders, in display order. There is no Visitors folder.</summary>
        public static readonly FolderDef[] Folders =
        {
            new("checkin", "Check-in", "#3b6ea5", "bi-person-check"),
            new("incidents", "Incidents", "#b3261e", "bi-exclamation-triangle"),
            new("resolutions", "Resolutions", "#1e7a46", "bi-check2-circle"),
            new("patrol", "Patrol", "#8a5a00", "bi-signpost-split"),
        };

        public static FolderDef? Folder(string? key) => Folders.FirstOrDefault(f => string.Equals(f.Key, key, StringComparison.OrdinalIgnoreCase));

        public static string FolderOf(string kind) => kind switch
        {
            KindCheckIn => "checkin",
            KindIncident or KindIncidentUpdate => "incidents",
            KindResolution => "resolutions",
            _ => "patrol"
        };

        /// <summary>One stored photo. Key: a{id} check-in, c{id} check-out, o{id} incident, r{id} resolution, u{id} incident update, p{id} patrol scan.</summary>
        public sealed record PhotoItem(
            string Key, string Kind, int PropertyId, int OrganizationId, string SourceTable, int SourceId,
            string WebPath, string UploadFolder, DateTime TakenUtc, string Line1, string Line2,
            string? FullPath, long Bytes, bool Stamped)
        {
            public bool Exists => FullPath != null;
            public string Folder => FolderOf(Kind);
            public DateTime TakenEat => PatrolService.ToEat(TakenUtc);
            public string MonthKey => TakenEat.ToString("yyyy-MM", CultureInfo.InvariantCulture);
            public string DayKey => TakenEat.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
            public string Caption => Line1 + " / " + Line2;
        }

        /// <summary>Who did it, for the logs. Role is Operations Admin, Property admin, Admin or Automatic.</summary>
        public sealed record Actor(int? UserId, string Name, string Role)
        {
            public static readonly Actor Automatic = new(null, "Automatic", "Automatic");
        }

        public static Actor ActorOf(ClaimsPrincipal user)
        {
            int? id = int.TryParse(user.FindFirstValue(ClaimTypes.NameIdentifier), out var uid) && uid > 0 ? uid : null;
            var name = (user.FindFirstValue(ClaimTypes.Name) ?? user.Identity?.Name ?? "Unknown").Trim();
            var role = user.IsInRole(OpsAccess.OpsAdmin) ? "Operations Admin"
                : user.IsInRole(OpsAccess.PropertyAdmin) ? "Property admin"
                : user.IsInRole("Admin") ? "Admin" : "User";
            return new Actor(id, Trunc(name, 120), role);
        }

        // ------------------------------------------------------------------------------------------- listing

        /// <summary>
        /// Every photo path still recorded for these properties. Rows whose file is missing are included with FullPath null
        /// (the screens skip them; the cleaner clears their path).
        /// </summary>
        public static async Task<List<PhotoItem>> ListAsync(Security_firm_projectContext db, IUploadStorage uploads, IReadOnlyCollection<int> propertyIds, CancellationToken ct = default)
        {
            var result = new List<PhotoItem>();
            if (propertyIds.Count == 0) return result;
            var ids = propertyIds.Distinct().ToList();
            var orgOf = await db.Properties.IgnoreQueryFilters().AsNoTracking().Where(p => ids.Contains(p.Id))
                .ToDictionaryAsync(p => p.Id, p => p.OrganizationId, ct);
            if (orgOf.Count == 0) return result;
            var orgIds = orgOf.Values.Distinct().ToList();

            var att = await db.Attendance.IgnoreQueryFilters().AsNoTracking()
                .Where(a => a.PropertyId != null && ids.Contains(a.PropertyId.Value)
                    && ((a.PhotoPath != null && a.PhotoPath != "") || (a.CheckOutPhotoPath != null && a.CheckOutPhotoPath != "")))
                .Select(a => new { a.Id, PropertyId = a.PropertyId!.Value, a.GuardId, a.Timestamp, a.PhotoPath, a.CheckOutPhotoPath, a.CheckOutTimestamp })
                .ToListAsync(ct);
            var obs = await db.DigitalOB.IgnoreQueryFilters().AsNoTracking()
                .Where(d => ids.Contains(d.PropertyId)
                    && ((d.PhotoPath != null && d.PhotoPath != "") || (d.ResolutionPhotoPath != null && d.ResolutionPhotoPath != "")))
                .Select(d => new { d.Id, d.PropertyId, d.GuardId, d.Timestamp, d.PhotoPath, d.ResolutionPhotoPath, d.ResolvedAt, d.GuardResolvedAt, d.ResolvedBy })
                .ToListAsync(ct);
            var updates = await (from u in db.IncidentUpdates.IgnoreQueryFilters().AsNoTracking()
                                 join d in db.DigitalOB.IgnoreQueryFilters() on u.DigitalOBId equals d.Id
                                 where ids.Contains(d.PropertyId) && u.PhotoPath != null && u.PhotoPath != ""
                                 select new { u.Id, d.PropertyId, u.Author, u.CreatedAt, u.PhotoPath }).ToListAsync(ct);
            var scans = await (from s in db.PatrolScans.IgnoreQueryFilters().AsNoTracking()
                               join r in db.PatrolRounds.IgnoreQueryFilters() on s.PatrolRoundId equals r.Id
                               where ids.Contains(r.PropertyId) && s.PhotoPath != null && s.PhotoPath != ""
                               select new { s.Id, r.PropertyId, r.GuardId, r.GuardUserId, s.CheckpointName, s.ScannedAt, s.PhotoPath }).ToListAsync(ct);

            var guardKeys = att.Select(a => a.GuardId).Concat(obs.Select(o => o.GuardId)).Concat(scans.Select(s => s.GuardId))
                .Where(g => !string.IsNullOrWhiteSpace(g)).Select(g => g.Trim().ToLowerInvariant()).Distinct().ToList();
            var guardIds = scans.Where(s => s.GuardUserId != null).Select(s => s.GuardUserId!.Value).Distinct().ToList();
            var people = await db.Users.IgnoreQueryFilters().AsNoTracking()
                .Where(u => u.OrganizationId != null && orgIds.Contains(u.OrganizationId.Value)
                    && ((u.Username != null && guardKeys.Contains(u.Username.ToLower())) || guardIds.Contains(u.Id)))
                .ToListAsync(ct);
            var byName = people.Where(u => !string.IsNullOrEmpty(u.Username)).GroupBy(u => u.Username!.Trim().ToLowerInvariant())
                .ToDictionary(g => g.Key, g => g.First());
            var byId = people.ToDictionary(u => u.Id);
            User? Person(string? key) => !string.IsNullOrWhiteSpace(key) && byName.TryGetValue(key.Trim().ToLowerInvariant(), out var u) ? u : null;

            void Add(string key, string kind, int propertyId, string table, int sourceId, string path, string folder, DateTime at, string line1)
            {
                if (!orgOf.TryGetValue(propertyId, out var org)) return;
                var full = PhotoRetention.ResolveUploadFile(uploads, path, folder);
                long size = 0;
                if (full != null)
                {
                    var fi = new FileInfo(full);
                    if (fi.Exists) size = fi.Length; else full = null;
                }
                result.Add(new PhotoItem(key, kind, propertyId, org, table, sourceId, path, folder, CheckInPhoto.AsUtc(at),
                    line1, CheckInPhoto.FormatWhen(at), full, size, CheckInPhoto.HasDetailsStamp(path)));
            }

            foreach (var a in att)
            {
                var line = CheckInPhoto.GuardLine(Person(a.GuardId), a.GuardId);
                if (!string.IsNullOrEmpty(a.PhotoPath))
                    Add("a" + a.Id, KindCheckIn, a.PropertyId, "Attendance", a.Id, a.PhotoPath, PhotoRetention.AttendanceFolder, a.Timestamp, line);
                if (!string.IsNullOrEmpty(a.CheckOutPhotoPath))
                    Add("c" + a.Id, KindCheckIn, a.PropertyId, "Attendance.CheckOut", a.Id, a.CheckOutPhotoPath, PhotoRetention.AttendanceFolder,
                        a.CheckOutTimestamp ?? a.Timestamp, line);
            }
            foreach (var o in obs)
            {
                if (!string.IsNullOrEmpty(o.PhotoPath))
                {
                    var reporter = string.IsNullOrWhiteSpace(o.GuardId) ? "Unknown" : CheckInPhoto.PersonName(Person(o.GuardId), o.GuardId);
                    Add("o" + o.Id, KindIncident, o.PropertyId, "DigitalOB", o.Id, o.PhotoPath, PhotoRetention.IncidentFolder, o.Timestamp, "Reported by " + reporter);
                }
                if (!string.IsNullOrEmpty(o.ResolutionPhotoPath))
                    Add("r" + o.Id, KindResolution, o.PropertyId, "DigitalOB.Resolution", o.Id, o.ResolutionPhotoPath, PhotoRetention.ResolutionFolder,
                        o.ResolvedAt ?? o.GuardResolvedAt ?? o.Timestamp, "Resolved by " + CheckInPhoto.Pretty(o.ResolvedBy));
            }
            foreach (var u in updates)
                Add("u" + u.Id, KindIncidentUpdate, u.PropertyId, "IncidentUpdate", u.Id, u.PhotoPath!, PhotoRetention.ResolutionFolder, u.CreatedAt,
                    "Update by " + CheckInPhoto.Pretty(u.Author));
            foreach (var s in scans)
            {
                var guard = s.GuardUserId is int gid && byId.TryGetValue(gid, out var gu) ? gu : Person(s.GuardId);
                Add("p" + s.Id, KindPatrol, s.PropertyId, "PatrolScan", s.Id, s.PhotoPath!, "patrol", s.ScannedAt,
                    CheckInPhoto.PersonName(guard, s.GuardId) + " \u00B7 " + s.CheckpointName);
            }
            return result.OrderByDescending(i => i.TakenUtc).ToList();
        }

        // ------------------------------------------------------------------------------------------- keep period

        /// <summary>When a photo reaches the end of its keep period. Check-in photos are kept at least as long as clients may view them.</summary>
        public static DateTime DueAt(PhotoItem item, int keepDays, int clientHistoryDays)
        {
            var days = PhotoRetention.DaysOrDefault(keepDays);
            if (item.Kind == KindCheckIn && clientHistoryDays > 0 && clientHistoryDays + 1 > days) days = clientHistoryDays + 1;
            return item.TakenUtc.AddDays(days);
        }

        /// <summary>02:00 EAT on the Kenya date <paramref name="days"/> after today: the announced deletion time.</summary>
        public static DateTime AnnouncedDeleteUtc(DateTime nowUtc, int days)
        {
            var eatDate = PatrolService.ToEat(nowUtc).Date.AddDays(days);
            return PatrolService.FromEat(eatDate.AddHours(2));
        }

        public static string EatDay(DateTime utc) => PatrolService.ToEat(utc).ToString("dddd d MMM yyyy", CultureInfo.InvariantCulture);
        public static string EatShort(DateTime utc) => PatrolService.ToEat(utc).ToString("d MMM yyyy", CultureInfo.InvariantCulture);
        public static string EatStamp(DateTime utc) => PatrolService.ToEat(utc).ToString("d MMM yyyy, HH:mm", CultureInfo.InvariantCulture) + " EAT";

        // ------------------------------------------------------------------------------------------- folders

        /// <summary>A folder address: "checkin", "checkin/2026-12" or "checkin/2026-12-03". Null parts when absent or invalid.</summary>
        public sealed record FolderPath(FolderDef? Type, string? Month, string? Day)
        {
            public string Value => Type == null ? "" : Day != null ? $"{Type.Key}/{Day}" : Month != null ? $"{Type.Key}/{Month}" : Type.Key;
        }

        public static FolderPath ParseFolder(string? value)
        {
            var parts = (value ?? "").Trim().Trim('/').Split('/', StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length == 0) return new FolderPath(null, null, null);
            var type = Folder(parts[0]);
            if (type == null || parts.Length == 1) return new FolderPath(type, null, null);
            var p = parts[1];
            if (DateTime.TryParseExact(p, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d))
                return new FolderPath(type, d.ToString("yyyy-MM", CultureInfo.InvariantCulture), d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
            if (DateTime.TryParseExact(p, "yyyy-MM", CultureInfo.InvariantCulture, DateTimeStyles.None, out var m))
                return new FolderPath(type, m.ToString("yyyy-MM", CultureInfo.InvariantCulture), null);
            return new FolderPath(type, null, null);
        }

        public static IEnumerable<PhotoItem> InFolder(IEnumerable<PhotoItem> items, FolderPath f)
        {
            var q = items.Where(i => i.Exists);
            if (f.Type != null) q = q.Where(i => i.Folder == f.Type.Key);
            if (f.Month != null) q = q.Where(i => i.MonthKey == f.Month);
            if (f.Day != null) q = q.Where(i => i.DayKey == f.Day);
            return q;
        }

        public static string MonthLabel(string monthKey) =>
            DateTime.ParseExact(monthKey, "yyyy-MM", CultureInfo.InvariantCulture).ToString("MMM yyyy", CultureInfo.InvariantCulture);
        public static string DayLabel(string dayKey) =>
            DateTime.ParseExact(dayKey, "yyyy-MM-dd", CultureInfo.InvariantCulture).ToString("d MMM", CultureInfo.InvariantCulture);

        /// <summary>"Check-in / Nov 2026 / 6 Nov".</summary>
        public static string FolderLabel(FolderPath f)
        {
            if (f.Type == null) return "Photos";
            var s = f.Type.Label;
            if (f.Month != null) s += " / " + MonthLabel(f.Month);
            if (f.Day != null) s += " / " + DayLabel(f.Day);
            return s;
        }

        public static string FolderLabelOf(PhotoItem i) => FolderLabel(new FolderPath(Folder(i.Folder), i.MonthKey, i.DayKey));

        public static string Size(long bytes)
        {
            if (bytes >= 1024L * 1024 * 1024) return (bytes / 1024d / 1024 / 1024).ToString("0.00", CultureInfo.InvariantCulture) + " GB";
            if (bytes >= 1024L * 1024) return (bytes / 1024d / 1024).ToString("0.#", CultureInfo.InvariantCulture) + " MB";
            return Math.Max(1, (long)Math.Ceiling(bytes / 1024d)).ToString(CultureInfo.InvariantCulture) + " KB";
        }

        public static string Count(int n, string what = "photo") => $"{n} {what}{(n == 1 ? "" : "s")}";

        /// <summary>The oldest month folder with photos still on file, or null.</summary>
        public static PhotoItem? Oldest(IEnumerable<PhotoItem> items) => items.Where(i => i.Exists).OrderBy(i => i.TakenUtc).FirstOrDefault();

        /// <summary>Resolves posted keys (and/or a folder) to photos of this property that are still on file.</summary>
        public static List<PhotoItem> Pick(IEnumerable<PhotoItem> items, IEnumerable<string>? keys, string? folder)
        {
            var list = items.Where(i => i.Exists).ToList();
            var set = new HashSet<string>((keys ?? Array.Empty<string>()).SelectMany(k => (k ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)),
                StringComparer.OrdinalIgnoreCase);
            var picked = list.Where(i => set.Contains(i.Key)).ToList();
            var f = ParseFolder(folder);
            if (f.Type != null && f.Month != null)   // whole type folders are not deleted in one go; a month or a day is
                picked.AddRange(InFolder(list, f));
            return picked.DistinctBy(i => i.Key).OrderBy(i => i.TakenUtc).ToList();
        }

        // ------------------------------------------------------------------------------------------- delete

        /// <summary>
        /// Deletes the files, clears the stored paths (with the PhotoRemoved flags), and writes one deletion log row per photo.
        /// Returns how many were removed. Saves the context.
        /// </summary>
        public static async Task<int> DeleteAsync(Security_firm_projectContext db, IUploadStorage uploads, IReadOnlyCollection<PhotoItem> items,
            Actor actor, string mode, string? reason, string? batchId = null, CancellationToken ct = default)
        {
            if (items.Count == 0) return 0;
            batchId ??= Guid.NewGuid().ToString("N");
            reason = string.IsNullOrWhiteSpace(reason) ? null : Trunc(reason.Trim(), 500);
            // The record and the log are saved first, then the files go: a failed save never leaves a row pointing at a deleted file.
            var done = new List<(PhotoItem Item, PhotoDeletionLog Log)>();
            foreach (var item in items)
            {
                if (PhotoRetention.ResolveUploadFile(uploads, item.WebPath, item.UploadFolder) == null) continue; // not an upload path: leave the row alone
                var cleared = await ClearPathAsync(db, item, ct);
                if (!cleared) continue;
                var log = db.PhotoDeletionLogs.Add(new PhotoDeletionLog
                {
                    OrganizationId = item.OrganizationId, PropertyId = item.PropertyId, BatchId = batchId, DeletedAt = DateTime.UtcNow,
                    DeletedByUserId = actor.UserId, DeletedByName = Trunc(actor.Name, 120), DeletedByRole = Trunc(actor.Role, 40), Mode = mode,
                    Reason = item.Exists ? reason : Trunc((reason == null ? "" : reason + " ") + "(file was already missing)", 500),
                    PhotoKind = item.Kind, SourceTable = item.SourceTable, SourceId = item.SourceId, TakenAt = item.TakenUtc,
                    SubjectLabel = Trunc(item.Line1, 200), OriginalPath = Trunc(item.WebPath, 300), StampCaption = Trunc(item.Caption, 300)
                }).Entity;
                done.Add((item, log));
            }
            if (done.Count == 0) return 0;
            await db.SaveChangesAsync(ct);
            var stuck = false;
            foreach (var (item, log) in done)
            {
                if (PhotoRetention.TryDeleteStoredFile(uploads, item.WebPath, item.UploadFolder)) continue;
                log.Reason = Trunc((log.Reason == null ? "" : log.Reason + " ") + "(the file could not be removed and will show in the leftover-file list)", 500);
                stuck = true;
            }
            if (stuck) await db.SaveChangesAsync(ct);
            return done.Count;
        }

        private static async Task<bool> ClearPathAsync(Security_firm_projectContext db, PhotoItem item, CancellationToken ct)
        {
            switch (item.Key[0])
            {
                case 'a':
                case 'c':
                    var a = await db.Attendance.IgnoreQueryFilters().FirstOrDefaultAsync(x => x.Id == item.SourceId, ct);
                    if (a == null) return false;
                    if (item.Key[0] == 'a') { a.PhotoPath = null; a.PhotoRemoved = true; } else a.CheckOutPhotoPath = null;
                    return true;
                case 'o':
                case 'r':
                    var d = await db.DigitalOB.IgnoreQueryFilters().FirstOrDefaultAsync(x => x.Id == item.SourceId, ct);
                    if (d == null) return false;
                    if (item.Key[0] == 'o') { d.PhotoPath = null; d.PhotoRemoved = true; } else { d.ResolutionPhotoPath = null; d.ResolutionPhotoRemoved = true; }
                    return true;
                case 'u':
                    var u = await db.IncidentUpdates.IgnoreQueryFilters().FirstOrDefaultAsync(x => x.Id == item.SourceId, ct);
                    if (u == null) return false;
                    u.PhotoPath = null; u.PhotoRemoved = true;
                    return true;
                case 'p':
                    var s = await db.PatrolScans.IgnoreQueryFilters().FirstOrDefaultAsync(x => x.Id == item.SourceId, ct);
                    if (s == null) return false;
                    s.PhotoPath = null; s.PhotoRemoved = true;
                    return true;
            }
            return false;
        }

        /// <summary>
        /// A record (OB entry, a property's patrol scans) is being deleted: delete its photo files and log them (RecordDelete).
        /// The caller removes the record; this only adds log rows to the context (no save).
        /// </summary>
        public static void DeleteFilesForRecord(Security_firm_projectContext db, IUploadStorage uploads, int orgId, int? propertyId, Actor actor,
            string kind, string table, int sourceId, string? webPath, string folder, DateTime? takenUtc, string? subject, string reason, string batchId)
        {
            if (string.IsNullOrWhiteSpace(webPath)) return;
            var full = PhotoRetention.ResolveUploadFile(uploads, webPath, folder);
            var existed = full != null && File.Exists(full);
            if (!PhotoRetention.TryDeleteStoredFile(uploads, webPath, folder)) return;
            db.PhotoDeletionLogs.Add(new PhotoDeletionLog
            {
                OrganizationId = orgId, PropertyId = propertyId, BatchId = batchId, DeletedAt = DateTime.UtcNow,
                DeletedByUserId = actor.UserId, DeletedByName = Trunc(actor.Name, 120), DeletedByRole = Trunc(actor.Role, 40),
                Mode = ModeRecordDelete, Reason = Trunc(existed ? reason : reason + " (file was already missing)", 500),
                PhotoKind = kind, SourceTable = table, SourceId = sourceId, TakenAt = takenUtc,
                SubjectLabel = subject == null ? null : Trunc(subject, 200), OriginalPath = Trunc(webPath, 300)
            });
        }

        /// <summary>Incident, resolution and timeline photos of an OB entry that is being deleted.</summary>
        public static async Task DeleteForObAsync(Security_firm_projectContext db, IUploadStorage uploads, DigitalOB entry, Actor actor, CancellationToken ct = default)
        {
            var orgId = await db.Properties.IgnoreQueryFilters().Where(p => p.Id == entry.PropertyId).Select(p => p.OrganizationId).FirstOrDefaultAsync(ct);
            var batch = Guid.NewGuid().ToString("N");
            const string why = "Record removed: OB entry deleted.";
            DeleteFilesForRecord(db, uploads, orgId, entry.PropertyId, actor, KindIncident, "DigitalOB", entry.Id, entry.PhotoPath,
                PhotoRetention.IncidentFolder, entry.Timestamp, "OB entry " + entry.Id, why, batch);
            DeleteFilesForRecord(db, uploads, orgId, entry.PropertyId, actor, KindResolution, "DigitalOB.Resolution", entry.Id, entry.ResolutionPhotoPath,
                PhotoRetention.ResolutionFolder, entry.ResolvedAt, "OB entry " + entry.Id, why, batch);
            var updates = await db.IncidentUpdates.IgnoreQueryFilters().Where(u => u.DigitalOBId == entry.Id && u.PhotoPath != null && u.PhotoPath != "")
                .ToListAsync(ct);
            foreach (var u in updates)
            {
                DeleteFilesForRecord(db, uploads, orgId, entry.PropertyId, actor, KindIncidentUpdate, "IncidentUpdate", u.Id, u.PhotoPath,
                    PhotoRetention.ResolutionFolder, u.CreatedAt, "OB entry " + entry.Id, why, batch);
                u.PhotoPath = null; u.PhotoRemoved = true;
            }
        }

        // ------------------------------------------------------------------------------------------- download

        public sealed record ZipResult(byte[] Bytes, int Count, long ByteCount);

        /// <summary>Zip of the photos as stored (new photos already carry the stamp; older ones download as they are).</summary>
        public static async Task<ZipResult> ZipAsync(IEnumerable<PhotoItem> items, CancellationToken ct = default)
        {
            var list = items.Where(i => i.Exists).OrderBy(i => i.TakenUtc).ToList();
            var ms = new MemoryStream();
            long total = 0;
            var count = 0;
            using (var zip = new ZipArchive(ms, ZipArchiveMode.Create, leaveOpen: true))
            {
                var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (var i in list)
                {
                    if (!File.Exists(i.FullPath!)) continue;
                    var ext = Path.GetExtension(i.FullPath!).ToLowerInvariant();
                    if (ext.Length is < 2 or > 5) ext = ".jpg";
                    var label = FolderOf(i.Kind) switch { "checkin" => "check-in", "incidents" => i.Kind == KindIncidentUpdate ? "incident-update" : "incident", "resolutions" => "resolution", _ => "patrol" };
                    var baseName = $"{Folder(i.Folder)!.Label}/{i.TakenEat:yyyyMMdd_HHmm}_{label}_{SafeToken(i.Line1)}_{i.SourceId}";
                    var name = baseName + ext;
                    var n = 2;
                    while (!used.Add(name)) name = $"{baseName}-{n++}{ext}";
                    var entry = zip.CreateEntry(name, CompressionLevel.Fastest);
                    await using var input = File.OpenRead(i.FullPath!);
                    await using var output = entry.Open();
                    await input.CopyToAsync(output, ct);
                    total += i.Bytes;
                    count++;
                }
            }
            return new ZipResult(ms.ToArray(), count, total);
        }

        public static void LogDownload(Security_firm_projectContext db, int orgId, int? propertyId, Actor actor, string kind, string? folderPath, int count, long bytes, string? originalPath = null)
        {
            db.PhotoDownloadLogs.Add(new PhotoDownloadLog
            {
                OrganizationId = orgId, PropertyId = propertyId, DownloadedAt = DateTime.UtcNow, DownloadedByUserId = actor.UserId,
                DownloadedByName = Trunc(actor.Name, 120), DownloadedByRole = Trunc(actor.Role, 40), Kind = kind,
                FolderPath = folderPath == null ? null : Trunc(folderPath, 200), PhotoCount = count, ByteCount = bytes,
                OriginalPath = originalPath == null ? null : Trunc(originalPath, 300)
            });
        }

        // ------------------------------------------------------------------------------------------- storage

        public sealed record Usage(long OrgBytes, long LimitBytes, int LimitMb, Dictionary<string, long> OrgByFolder, Dictionary<int, long> ByProperty, PhotoItem? OldestInOrg)
        {
            public double Percent => LimitBytes <= 0 ? 0 : OrgBytes * 100.0 / LimitBytes;
            public long PropertyBytes(int id) => ByProperty.TryGetValue(id, out var b) ? b : 0;
        }

        public static async Task<Usage> UsageAsync(Security_firm_projectContext db, IUploadStorage uploads, int orgId, CancellationToken ct = default)
        {
            var org = await db.Organizations.IgnoreQueryFilters().AsNoTracking().FirstOrDefaultAsync(o => o.Id == orgId, ct);
            var limitMb = org == null ? DefaultLimitMb : LimitOrDefault(org.PhotoStorageLimitMb);
            var ids = await db.Properties.IgnoreQueryFilters().Where(p => p.OrganizationId == orgId).Select(p => p.Id).ToListAsync(ct);
            var items = (await ListAsync(db, uploads, ids, ct)).Where(i => i.Exists).ToList();
            return UsageOf(items, limitMb);
        }

        public static Usage UsageOf(List<PhotoItem> existing, int limitMb)
        {
            var byFolder = Folders.ToDictionary(f => f.Key, f => existing.Where(i => i.Folder == f.Key).Sum(i => i.Bytes));
            var byProperty = existing.GroupBy(i => i.PropertyId).ToDictionary(g => g.Key, g => g.Sum(i => i.Bytes));
            return new Usage(existing.Sum(i => i.Bytes), limitMb * 1024L * 1024L, limitMb, byFolder, byProperty, Oldest(existing));
        }

        public static int LimitOrDefault(int mb) => mb >= MinLimitMb && mb <= MaxLimitMb ? mb : DefaultLimitMb;

        // ------------------------------------------------------------------------------------------- settings and notices

        public static string OpsPhotosUrl(int propertyId, string? folder = null, string? page = null) =>
            "/Ops/Settings/Photos" + (page == null ? "" : "/" + page) + "?property=" + propertyId + (string.IsNullOrEmpty(folder) ? "" : "&folder=" + Uri.EscapeDataString(folder));

        public static string PaPhotosUrl(Property p, string? folder = null, string? page = null) =>
            PropertyPortal.Url(p) + "/settings/photos" + (page == null ? "" : "/" + page) + (string.IsNullOrEmpty(folder) ? "" : "?folder=" + Uri.EscapeDataString(folder));

        /// <summary>Same wording to Operations (AdminNotification for the company) and to each property admin of the property (UserNotification).</summary>
        public static async Task NotifyAsync(Security_firm_projectContext db, Property p, string type, string message, string? folder, string? page, bool urgent = false, CancellationToken ct = default)
        {
            if (p.Organization == null)
                p.Organization = await db.Organizations.IgnoreQueryFilters().FirstOrDefaultAsync(o => o.Id == p.OrganizationId, ct);
            message = Trunc(message, 300);
            db.AdminNotifications.Add(new AdminNotification
            {
                OrganizationId = p.OrganizationId, Type = type, Message = message, Link = Trunc(OpsPhotosUrl(p.Id, folder, page), 300),
                CreatedBy = "Photo cleaner", CreatedAt = DateTime.UtcNow
            });
            var admins = await db.PropertyAdmins.IgnoreQueryFilters().Where(a => a.PropertyId == p.Id).Select(a => a.UserId).Distinct().ToListAsync(ct);
            foreach (var uid in admins)
                db.UserNotifications.Add(new UserNotification
                {
                    OrganizationId = p.OrganizationId, UserId = uid, Type = type, Message = message,
                    Link = Trunc(PaPhotosUrl(p, folder, page), 300), IsUrgent = urgent, CreatedAt = DateTime.UtcNow
                });
        }

        /// <summary>Logs a keep-days or Photo deletion change as a setting-change row on the deletion log.</summary>
        public static void LogSetting(Security_firm_projectContext db, Property p, Actor actor, string what)
        {
            db.PhotoDeletionLogs.Add(new PhotoDeletionLog
            {
                OrganizationId = p.OrganizationId, PropertyId = p.Id, DeletedAt = DateTime.UtcNow, DeletedByUserId = actor.UserId,
                DeletedByName = Trunc(actor.Name, 120), DeletedByRole = Trunc(actor.Role, 40), Mode = ModeSettingChange, Reason = Trunc(what, 500)
            });
        }

        public static string NormalizeMode(string? mode) =>
            string.Equals(mode?.Trim(), DeletionManual, StringComparison.OrdinalIgnoreCase) ? DeletionManual : DeletionAuto;

        public static bool IsManual(Property p) => string.Equals(p.PhotoDeletionMode, DeletionManual, StringComparison.OrdinalIgnoreCase);

        /// <summary>
        /// Switches Photo deletion. Auto → Manual cancels an open 3-day notice (those photos become due for review on the next pass).
        /// Manual → Auto closes the review notice (photos already past the keep period get a fresh 3-day notice on the next pass).
        /// Returns false when nothing changed. Does not save.
        /// </summary>
        public static async Task<bool> SetModeAsync(Security_firm_projectContext db, Property p, string? mode, Actor actor, CancellationToken ct = default)
        {
            var next = NormalizeMode(mode);
            var was = NormalizeMode(p.PhotoDeletionMode);
            if (next == was) return false;
            p.PhotoDeletionMode = next;
            var open = await db.PhotoRetentionNotices.IgnoreQueryFilters()
                .Where(n => n.PropertyId == p.Id && (n.Status == NoticeNotified || n.Status == NoticeHeld || n.Status == NoticeReview)).ToListAsync(ct);
            foreach (var n in open)
            {
                n.Status = NoticeCancelled;
                n.RespondedAt = DateTime.UtcNow; n.RespondedByUserId = actor.UserId; n.RespondedByName = Trunc(actor.Name, 120);
            }
            LogSetting(db, p, actor, $"Photo deletion set to {next} \u00B7 Was {was}");
            return true;
        }

        public static IQueryable<PhotoRetentionNotice> OpenNotices(Security_firm_projectContext db, int propertyId) =>
            db.PhotoRetentionNotices.IgnoreQueryFilters()
                .Where(n => n.PropertyId == propertyId && (n.Status == NoticeNotified || n.Status == NoticeHeld || n.Status == NoticeReview));

        public static string Trunc(string? s, int max) => string.IsNullOrEmpty(s) ? "" : s.Length <= max ? s : s[..max];

        private static string SafeToken(string? value)
        {
            var raw = string.IsNullOrWhiteSpace(value) ? "photo" : value.Trim();
            var token = new string(raw.Select(c => char.IsLetterOrDigit(c) || c is '-' or '_' ? c : '_').ToArray()).Trim('_');
            while (token.Contains("__")) token = token.Replace("__", "_");
            if (token.Length == 0) token = "photo";
            return token.Length <= 40 ? token : token[..40];
        }
    }
}
