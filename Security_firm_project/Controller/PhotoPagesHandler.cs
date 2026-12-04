using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Security_firm_project.Data;
using Security_firm_project.Models;
using Security_firm_project.Services;

namespace Security_firm_project.Controllers
{
    public sealed class PhotoTypeTile
    {
        public PhotoLibrary.FolderDef Def { get; init; } = null!;
        public int Count { get; init; }
        public long Bytes { get; init; }
        public string Hint { get; init; } = "";
        public bool HintDue { get; init; }
        public int DueCount { get; init; }
    }

    public sealed class PhotoSubTile
    {
        public string Path { get; init; } = "";
        public string Label { get; init; } = "";
        public int Count { get; init; }
        public long Bytes { get; init; }
        public int DueCount { get; init; }
        public string? DeletesOn { get; init; }
    }

    public sealed class PhotoLogRow
    {
        public DateTime At { get; init; }
        public string What { get; init; } = "";
        public string Who { get; init; } = "";
        public string Role { get; init; } = "";
        public string How { get; init; } = "";
        public string? Detail { get; init; }
    }

    public sealed class PhotoPageVm
    {
        public bool IsOps { get; init; }
        public string Layout { get; init; } = "";
        public string Base { get; init; } = "";
        public string PropQs { get; init; } = "";
        public Property Property { get; init; } = null!;
        public List<Property> Properties { get; init; } = new();
        public string Tab { get; init; } = "folders";
        public PhotoLibrary.FolderPath Folder { get; init; } = new(null, null, null);
        public List<PhotoTypeTile> Types { get; init; } = new();
        public List<PhotoSubTile> Subs { get; init; } = new();
        public List<PhotoLibrary.PhotoItem> Photos { get; init; } = new();
        public HashSet<string> DueKeys { get; init; } = new();
        public PhotoRetentionNotice? Notice { get; init; }
        public int ManualDueCount { get; init; }
        public PhotoLibrary.Usage Usage { get; init; } = null!;
        public string? OrgName { get; init; }
        public List<PhotoLogRow> Log { get; init; } = new();
        public string? Ok { get; init; }
        public string? Err { get; init; }
        public bool Manual => PhotoLibrary.IsManual(Property);
        public int KeepDays => PhotoRetention.DaysOrDefault(Property.PhotoRetentionDays);

        public string Url(string? page = null, string? folder = null, string? tab = null)
        {
            var parts = new List<string>();
            if (!string.IsNullOrEmpty(PropQs)) parts.Add(PropQs);
            if (!string.IsNullOrEmpty(folder)) parts.Add("folder=" + Uri.EscapeDataString(folder));
            if (!string.IsNullOrEmpty(tab)) parts.Add("tab=" + tab);
            return Base + (string.IsNullOrEmpty(page) ? "" : "/" + page) + (parts.Count == 0 ? "" : "?" + string.Join("&", parts));
        }

        public string FileUrl(PhotoLibrary.PhotoItem i, bool download = false)
        {
            var u = Url(download ? "download" : "file");
            return u + (u.Contains('?') ? "&" : "?") + "key=" + i.Key;
        }
    }

    public sealed class PhotoReviewVm
    {
        public PhotoPageVm Page { get; init; } = null!;
        public List<PhotoLibrary.PhotoItem> Items { get; init; } = new();
        public string Back { get; init; } = "";
        public string? Source { get; init; }
    }

    public sealed class PhotoDueVm
    {
        public PhotoPageVm Page { get; init; } = null!;
        public PhotoRetentionNotice? Notice { get; init; }
        public List<PhotoLibrary.PhotoItem> Items { get; init; } = new();
    }

    /// <summary>
    /// Settings → Photos, shared by Operations (/Ops/Settings/Photos, any property in the company) and the property admin
    /// (/nanosec/{company}/{property}/settings/photos, own property only). The caller has already checked access to the property.
    /// Every delete goes through the review / approval screen, so a Manual property never loses a photo without that approval.
    /// </summary>
    public sealed class PhotoPagesHandler
    {
        private readonly Controller _c;
        private readonly Security_firm_projectContext _db;
        private readonly IUploadStorage _uploads;
        private readonly Property _p;
        private readonly bool _ops;
        private readonly string _base;
        private readonly string _propQs;
        private readonly List<Property> _pick;
        private readonly string _layout;

        public PhotoPagesHandler(Controller c, Security_firm_projectContext db, IUploadStorage uploads, Property p, bool isOps, string baseUrl,
            string propQs, List<Property> pick, string layout)
        {
            _c = c; _db = db; _uploads = uploads; _p = p; _ops = isOps; _base = baseUrl; _propQs = propQs; _pick = pick; _layout = layout;
        }

        private PhotoLibrary.Actor Me => PhotoLibrary.ActorOf(_c.User);

        private string Url(string? page = null, string? folder = null, string? tab = null) =>
            new PhotoPageVm { Base = _base, PropQs = _propQs }.Url(page, folder, tab);

        private IActionResult Back(string url, string? ok = null, string? err = null)
        {
            if (ok != null) _c.TempData["PhotoOk"] = ok;
            if (err != null) _c.TempData["PhotoErr"] = err;
            return _c.Redirect(url);
        }

        private string SafeBack(string? back) =>
            !string.IsNullOrEmpty(back) && back.StartsWith(_base, StringComparison.OrdinalIgnoreCase) && !back.Contains("//", StringComparison.Ordinal)
                ? back : Url();

        private async Task<(List<PhotoLibrary.PhotoItem> Items, int ClientDays)> LoadAsync()
        {
            var items = await PhotoLibrary.ListAsync(_db, _uploads, new[] { _p.Id });
            var clientDays = await _db.Organizations.IgnoreQueryFilters().Where(o => o.Id == _p.OrganizationId).Select(o => o.ClientPhotoHistoryDays).FirstOrDefaultAsync();
            return (items, clientDays);
        }

        private async Task<PhotoPageVm> PageAsync(List<PhotoLibrary.PhotoItem> all, int clientDays, string? folder, string? tab)
        {
            var now = DateTime.UtcNow;
            var items = all.Where(i => i.Exists).ToList();
            var f = PhotoLibrary.ParseFolder(folder);
            var notice = await PhotoLibrary.OpenNotices(_db, _p.Id).OrderByDescending(n => n.Id).FirstOrDefaultAsync();
            var manual = PhotoLibrary.IsManual(_p);
            var due = manual
                ? items.Where(i => PhotoLibrary.DueAt(i, _p.PhotoRetentionDays, clientDays) <= now).Select(i => i.Key).ToHashSet()
                : (notice?.PhotoKeys ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries).ToHashSet();
            string? deletesOn = !manual && notice != null && notice.Status == PhotoLibrary.NoticeNotified && notice.ScheduledDeleteAt is DateTime d
                ? PhotoLibrary.EatShort(d) : null;
            string? heldTo = !manual && notice != null && notice.Status == PhotoLibrary.NoticeHeld && notice.HeldUntil is DateTime h
                ? PhotoLibrary.EatShort(h) : null;

            var types = PhotoLibrary.Folders.Select(def =>
            {
                var inType = items.Where(i => i.Folder == def.Key).ToList();
                var dueCount = inType.Count(i => due.Contains(i.Key));
                string hint; bool hot;
                if (manual) { hint = dueCount > 0 ? $"{dueCount} due for review" : "Nothing due for review"; hot = dueCount > 0; }
                else if (dueCount > 0 && deletesOn != null) { hint = "Deletes on " + deletesOn; hot = true; }
                else if (dueCount > 0 && heldTo != null) { hint = "Kept until " + heldTo; hot = false; }
                else
                {
                    var weekEnd = now.AddDays(7);
                    var soon = inType.Any(i => PhotoLibrary.DueAt(i, _p.PhotoRetentionDays, clientDays) <= weekEnd);
                    hint = soon ? "Notice coming this week" : "No deletions due this week"; hot = false;
                }
                return new PhotoTypeTile { Def = def, Count = inType.Count, Bytes = inType.Sum(i => i.Bytes), Hint = hint, HintDue = hot, DueCount = dueCount };
            }).ToList();

            var subs = new List<PhotoSubTile>();
            var photos = new List<PhotoLibrary.PhotoItem>();
            if (f.Type != null && f.Month == null)
                subs = PhotoLibrary.InFolder(items, f).GroupBy(i => i.MonthKey).OrderByDescending(g => g.Key).Select(g => new PhotoSubTile
                {
                    Path = $"{f.Type.Key}/{g.Key}", Label = PhotoLibrary.MonthLabel(g.Key), Count = g.Count(), Bytes = g.Sum(i => i.Bytes),
                    DueCount = g.Count(i => due.Contains(i.Key)), DeletesOn = g.Any(i => due.Contains(i.Key)) ? deletesOn : null
                }).ToList();
            else if (f.Type != null && f.Day == null)
                subs = PhotoLibrary.InFolder(items, f).GroupBy(i => i.DayKey).OrderByDescending(g => g.Key).Select(g => new PhotoSubTile
                {
                    Path = $"{f.Type.Key}/{g.Key}", Label = PhotoLibrary.DayLabel(g.Key), Count = g.Count(), Bytes = g.Sum(i => i.Bytes),
                    DueCount = g.Count(i => due.Contains(i.Key)), DeletesOn = g.Any(i => due.Contains(i.Key)) ? deletesOn : null
                }).ToList();
            else if (f.Day != null)
                photos = PhotoLibrary.InFolder(items, f).OrderBy(i => i.TakenUtc).ToList();

            var org = await _db.Organizations.IgnoreQueryFilters().AsNoTracking().FirstOrDefaultAsync(o => o.Id == _p.OrganizationId);
            var usage = await PhotoLibrary.UsageAsync(_db, _uploads, _p.OrganizationId);
            var log = tab == "log" ? await LogAsync() : new List<PhotoLogRow>();
            return new PhotoPageVm
            {
                IsOps = _ops, Layout = _layout, Base = _base, PropQs = _propQs, Property = _p, Properties = _pick, Tab = tab == "log" ? "log" : "folders",
                Folder = f, Types = types, Subs = subs, Photos = photos, DueKeys = due, Notice = notice,
                ManualDueCount = manual ? due.Count : 0, Usage = usage, OrgName = org?.Name, Log = log,
                Ok = _c.TempData["PhotoOk"] as string, Err = _c.TempData["PhotoErr"] as string
            };
        }

        private async Task<List<PhotoLogRow>> LogAsync()
        {
            var del = await _db.PhotoDeletionLogs.IgnoreQueryFilters().AsNoTracking()
                .Where(l => l.PropertyId == _p.Id && l.OrganizationId == _p.OrganizationId)
                .OrderByDescending(l => l.DeletedAt).Take(300).ToListAsync();
            var dl = await _db.PhotoDownloadLogs.IgnoreQueryFilters().AsNoTracking()
                .Where(l => l.PropertyId == _p.Id && l.OrganizationId == _p.OrganizationId)
                .OrderByDescending(l => l.DownloadedAt).Take(150).ToListAsync();
            static string KindLabel(string? k) => k switch
            {
                PhotoLibrary.KindCheckIn => "Check-in", PhotoLibrary.KindIncident => "Incident", PhotoLibrary.KindResolution => "Resolution",
                PhotoLibrary.KindIncidentUpdate => "Incident update", PhotoLibrary.KindPatrol => "Patrol", PhotoLibrary.KindProfile => "Guard profile", _ => "Photo"
            };
            static string HowLabel(string m) => m switch
            {
                PhotoLibrary.ModeAutomatic => "Automatic", PhotoLibrary.ModeRecordDelete => "Record removed", PhotoLibrary.ModeOrphanSweep => "Leftover-file sweep",
                PhotoLibrary.ModeSettingChange => "Setting change", _ => "Manual"
            };
            var rows = del.Select(l => new PhotoLogRow
            {
                At = l.DeletedAt,
                What = l.Mode == PhotoLibrary.ModeSettingChange ? "Setting" : $"{KindLabel(l.PhotoKind)} \u00B7 {l.StampCaption ?? l.SubjectLabel}"
                    + (l.TakenAt is DateTime t ? $" \u00B7 {PhotoLibrary.FolderLabel(new PhotoLibrary.FolderPath(PhotoLibrary.Folder(PhotoLibrary.FolderOf(l.PhotoKind ?? "")), PatrolService.ToEat(t).ToString("yyyy-MM"), PatrolService.ToEat(t).ToString("yyyy-MM-dd")))}" : ""),
                Who = l.DeletedByName, Role = l.DeletedByRole, How = HowLabel(l.Mode), Detail = l.Reason
            }).Concat(dl.Select(l => new PhotoLogRow
            {
                At = l.DownloadedAt,
                What = (l.Kind switch { "Single" => "Single photo", "FolderZip" => "Folder ZIP", "SelectionZip" => "Selection ZIP", _ => "Date-range ZIP" })
                    + (l.FolderPath == null ? "" : " \u00B7 " + l.FolderPath),
                Who = l.DownloadedByName, Role = l.DownloadedByRole, How = "Download",
                Detail = $"{PhotoLibrary.Count(l.PhotoCount)}, {PhotoLibrary.Size(l.ByteCount)}"
            })).OrderByDescending(r => r.At).ToList();
            return rows;
        }

        // ------------------------------------------------------------------------------------- pages

        public async Task<IActionResult> IndexAsync(string? folder, string? tab)
        {
            var (items, cd) = await LoadAsync();
            var vm = await PageAsync(items, cd, folder, tab);
            return _c.View("~/Views/Shared/Photos/Index.cshtml", vm);
        }

        public async Task<IActionResult> FileAsync(string? key, bool download)
        {
            var (items, _) = await LoadAsync();
            var item = items.FirstOrDefault(i => i.Exists && string.Equals(i.Key, key, StringComparison.OrdinalIgnoreCase));
            if (item == null) return _c.NotFound();
            var ext = Path.GetExtension(item.FullPath!).ToLowerInvariant();
            var type = ext switch { ".png" => "image/png", ".webp" => "image/webp", ".jpg" or ".jpeg" => "image/jpeg", _ => "application/octet-stream" };
            _c.Response.Headers.CacheControl = "no-store";
            var bytes = await System.IO.File.ReadAllBytesAsync(item.FullPath!);
            if (!download) return _c.File(bytes, type);
            PhotoLibrary.LogDownload(_db, _p.OrganizationId, _p.Id, Me, "Single", PhotoLibrary.FolderLabelOf(item), 1, bytes.LongLength, item.WebPath);
            await _db.SaveChangesAsync();
            var name = $"{item.TakenEat:yyyyMMdd_HHmm}_{item.Kind.ToLowerInvariant()}_{item.SourceId}{(ext.Length is >= 2 and <= 5 ? ext : ".jpg")}";
            return _c.File(bytes, type, name);
        }

        public async Task<IActionResult> ZipAsync(string[]? keys, string? folder, string? label, string? back)
        {
            var (items, _) = await LoadAsync();
            var picked = PhotoLibrary.Pick(items, keys, folder);
            var f = PhotoLibrary.ParseFolder(folder);
            if (picked.Count == 0 && f.Type != null && f.Month == null) picked = PhotoLibrary.InFolder(items, f).ToList(); // a whole type folder may be downloaded
            if (picked.Count == 0) return Back(SafeBack(back), err: "No photos are still on file for that choice.");
            var zip = await PhotoLibrary.ZipAsync(picked);
            var isFolder = (keys == null || keys.Length == 0) && f.Type != null;
            var path = isFolder ? PhotoLibrary.FolderLabel(f) : (string.IsNullOrWhiteSpace(label) ? "Selection" : label.Trim());
            PhotoLibrary.LogDownload(_db, _p.OrganizationId, _p.Id, Me, isFolder ? "FolderZip" : "SelectionZip", path, zip.Count, zip.ByteCount);
            await _db.SaveChangesAsync();
            _c.Response.Headers.CacheControl = "no-store";
            var stem = isFolder ? f.Value.Replace('/', '-') : "selection";
            return _c.File(zip.Bytes, "application/zip", $"{(_p.Slug ?? "property-" + _p.Id)}-photos-{stem}-{KenyaTime.Now():yyyyMMdd_HHmm}.zip");
        }

        /// <summary>The confirm (Auto) or final approval (Manual) screen. Nothing is deleted here.</summary>
        public async Task<IActionResult> ReviewAsync(string[]? keys, string? folder, string? back)
        {
            var (items, cd) = await LoadAsync();
            var picked = PhotoLibrary.Pick(items, keys, folder);
            var backUrl = SafeBack(back);
            if (picked.Count == 0) return Back(backUrl, err: "Choose at least one photo, a day or a month to delete.");
            var vm = await PageAsync(items, cd, null, null);
            var f = PhotoLibrary.ParseFolder(folder);
            return _c.View("~/Views/Shared/Photos/Review.cshtml", new PhotoReviewVm
            {
                Page = vm, Items = picked, Back = backUrl, Source = f.Month != null ? PhotoLibrary.FolderLabel(f) : null
            });
        }

        /// <summary>Approve deletion: removes the files, clears the paths and writes the deletion log.</summary>
        public async Task<IActionResult> ApproveAsync(string[]? keys, string? reason, string? confirm, string? back)
        {
            var backUrl = SafeBack(back);
            if (!string.Equals(confirm, "yes", StringComparison.Ordinal))
                return Back(backUrl, err: "Nothing was deleted. Approve the deletion on the approval screen.");
            var (items, _) = await LoadAsync();
            var picked = PhotoLibrary.Pick(items, keys, null);
            if (picked.Count == 0) return Back(backUrl, err: "Those photos are no longer on file.");
            var n = await PhotoLibrary.DeleteAsync(_db, _uploads, picked, Me, PhotoLibrary.ModeManual, reason);
            AuditTrail.Add(_db, "Photos", "Photos deleted", Me.Name, $"{_p.Name}: {PhotoLibrary.Count(n)} deleted on Settings \u2192 Photos.", "Warning", _p.OrganizationId, _p.Id);
            await _db.SaveChangesAsync();
            // If the open notice no longer has photos on file, close it.
            await CloseEmptyNoticeAsync();
            return Back(backUrl, ok: $"{PhotoLibrary.Count(n)} deleted. A record is kept in the deletion log.");
        }

        private async Task CloseEmptyNoticeAsync()
        {
            var open = await PhotoLibrary.OpenNotices(_db, _p.Id).ToListAsync();
            if (open.Count == 0) return;
            var (items, cd) = await LoadAsync();
            var onFile = items.Where(i => i.Exists).Select(i => i.Key).ToHashSet();
            foreach (var n in open)
            {
                var keys = (n.PhotoKeys ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries);
                var left = keys.Where(onFile.Contains).ToList();
                if (left.Count == 0) n.Status = PhotoLibrary.NoticeCompleted;
                else if (left.Count != keys.Length)
                {
                    var batch = items.Where(i => left.Contains(i.Key)).ToList();
                    n.PhotoKeys = string.Join(",", left);
                    n.PhotoCount = left.Count;
                    n.CheckInCount = batch.Count(i => i.Folder == "checkin");
                    n.IncidentCount = batch.Count(i => i.Folder == "incidents");
                    n.ResolutionCount = batch.Count(i => i.Folder == "resolutions");
                    n.PatrolCount = batch.Count(i => i.Folder == "patrol");
                }
            }
            await _db.SaveChangesAsync();
        }

        /// <summary>The notice page: Auto (photos due for deletion on a date) or Manual (photos due for review).</summary>
        public async Task<IActionResult> DueAsync()
        {
            var (items, cd) = await LoadAsync();
            var vm = await PageAsync(items, cd, null, null);
            var keys = vm.DueKeys;
            var dueItems = items.Where(i => i.Exists && keys.Contains(i.Key)).OrderBy(i => i.TakenUtc).ToList();
            return _c.View("~/Views/Shared/Photos/Due.cshtml", new PhotoDueVm { Page = vm, Notice = vm.Notice, Items = dueItems });
        }

        public async Task<IActionResult> ProceedAsync(int noticeId)
        {
            if (PhotoLibrary.IsManual(_p)) return Back(Url("due"), err: "Photo deletion is set to Manual. Use the approval screen.");
            var n = await PhotoLibrary.OpenNotices(_db, _p.Id).FirstOrDefaultAsync(x => x.Id == noticeId && x.OrganizationId == _p.OrganizationId);
            if (n == null || n.Status == PhotoLibrary.NoticeReview) return Back(Url("due"), err: "That notice is no longer open.");
            var (items, _) = await LoadAsync();
            var keys = (n.PhotoKeys ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries).ToHashSet(StringComparer.OrdinalIgnoreCase);
            var batch = items.Where(i => i.Exists && keys.Contains(i.Key)).ToList();
            var me = Me;
            var removed = await PhotoLibrary.DeleteAsync(_db, _uploads, batch, me, PhotoLibrary.ModeAutomatic,
                $"Proceed with deletion pressed by {me.Name}.", "notice-" + n.Id);
            n.Status = PhotoLibrary.NoticeProceeded;
            n.RespondedAt = DateTime.UtcNow; n.RespondedByUserId = me.UserId; n.RespondedByName = PhotoLibrary.Trunc(me.Name, 120);
            AuditTrail.Add(_db, "Photos", "Photo notice proceeded", me.Name, $"{_p.Name}: {PhotoLibrary.Count(removed)} deleted early from the notice.", "Warning", _p.OrganizationId, _p.Id);
            await _db.SaveChangesAsync();
            return Back(Url(), ok: $"{PhotoLibrary.Count(removed)} deleted. A record is kept in the deletion log.");
        }

        public async Task<IActionResult> HoldAsync(int noticeId, int days)
        {
            if (!PhotoLibrary.HoldChoices.Contains(days)) return Back(Url("due"), err: "Choose 7, 14 or 30 days.");
            var n = await PhotoLibrary.OpenNotices(_db, _p.Id).FirstOrDefaultAsync(x => x.Id == noticeId && x.OrganizationId == _p.OrganizationId);
            if (n == null || n.Status == PhotoLibrary.NoticeReview) return Back(Url("due"), err: "That notice is no longer open.");
            var me = Me;
            var until = PhotoLibrary.AnnouncedDeleteUtc(DateTime.UtcNow, days);
            n.Status = PhotoLibrary.NoticeHeld;
            n.HeldDays = days;
            n.HeldUntil = until;
            n.ScheduledDeleteAt = until;
            n.RespondedAt = DateTime.UtcNow; n.RespondedByUserId = me.UserId; n.RespondedByName = PhotoLibrary.Trunc(me.Name, 120);
            AuditTrail.Add(_db, "Photos", "Photo notice held", me.Name, $"{_p.Name}: kept for another {days} days, now due {PhotoLibrary.EatDay(until)}.", "Success", _p.OrganizationId, _p.Id);
            await _db.SaveChangesAsync();
            return Back(Url("due"), ok: $"Kept for another {days} days. They are now due on {PhotoLibrary.EatDay(until)}; you will get another notice 3 days before.");
        }

        public async Task<IActionResult> LimitAsync(int limitMb)
        {
            if (!_ops) return _c.Forbid();
            if (limitMb < PhotoLibrary.MinLimitMb || limitMb > PhotoLibrary.MaxLimitMb)
                return Back(Url(), err: "Set a limit between 100 MB and 20,480 MB (20 GB).");
            var org = await _db.Organizations.IgnoreQueryFilters().FirstOrDefaultAsync(o => o.Id == _p.OrganizationId);
            if (org == null) return _c.NotFound();
            var was = org.PhotoStorageLimitMb;
            org.PhotoStorageLimitMb = limitMb;
            AuditTrail.Add(_db, "Photos", "Photo storage limit updated", Me.Name, $"Company photo storage limit {was} MB \u2192 {limitMb} MB.", "Success", org.Id, null);
            await _db.SaveChangesAsync();
            return Back(Url(), ok: $"Company photo storage limit set to {limitMb:N0} MB.");
        }
    }
}
