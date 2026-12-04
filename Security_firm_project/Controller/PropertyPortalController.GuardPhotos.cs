using System.Globalization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Security_firm_project.Models;
using Security_firm_project.Services;

namespace Security_firm_project.Controllers
{
    /// <summary>
    /// Guard photos in the property portal.
    /// Client (owner): "Compare photos" on the Guards page: the guard's registered photo next to their check-in photos, today and the
    /// past days the company allows (Organization.ClientPhotoHistoryDays), plus "Report: not the right guard". Only guards and check-ins
    /// at the client's own properties, same company. Pictures come only from these routes.
    /// Property admin: the guard photo card on the guard detail page (view, add, replace).
    /// </summary>
    public partial class PropertyPortalController
    {
        private IUploadStorage Uploads => HttpContext.RequestServices.GetRequiredService<IUploadStorage>();

        private static int HistoryDays(ClientCtx c) => Math.Max(0, c.Current.Organization?.ClientPhotoHistoryDays ?? 0);

        /// <summary>A night guard still on post from last evening counts as "today" for the client.</summary>
        private static DateTime OpenFromUtc() => KenyaTime.TodayStartUtc().AddHours(-18);

        private IQueryable<Attendance> ClientCheckIns(ClientCtx c)
        {
            var ids = c.Mine.Select(x => x.Id).ToList();
            var fromUtc = GuardIdentityChecks.ClientWindowStartUtc(HistoryDays(c));
            var openFrom = OpenFromUtc();
            return _db.Attendance.IgnoreQueryFilters().AsNoTracking()
                .Where(a => a.PropertyId != null && ids.Contains(a.PropertyId.Value)
                    && (a.Timestamp >= fromUtc || (a.CheckOutTimestamp == null && a.Timestamp >= OnDuty.HardCutUtc() && (a.ExtendedUntilUtc ?? a.PlannedEndUtc ?? a.Timestamp.AddHours(OnDuty.FallbackShiftHours)) >= OnDuty.GraceCutUtc())));
        }

        /// <summary>The guard, when they work (or worked inside the photo window) at one of this client's properties.</summary>
        private async Task<User?> ClientGuardAsync(ClientCtx c, int userId)
        {
            var orgId = c.Current.OrganizationId;
            var ids = c.Mine.Select(x => x.Id).ToList();
            var g = await _db.Users.IgnoreQueryFilters().AsNoTracking()
                .FirstOrDefaultAsync(u => u.Id == userId && u.Role == "Guard" && u.OrganizationId == orgId);
            if (g == null) return null;
            if (g.AssignedPropertyId is int ap && ids.Contains(ap)) return g;
            var today = KenyaTime.Today();
            var fromDate = GuardIdentityChecks.ClientWindowStartDate(HistoryDays(c));
            if (await _db.ShiftAssignments.IgnoreQueryFilters().AnyAsync(a => a.GuardUserId == g.Id && a.OrganizationId == orgId
                    && ids.Contains(a.PropertyId) && a.Date >= fromDate && a.Date <= today)) return g;
            if (g.Username != null && await ClientCheckIns(c).AnyAsync(a => a.GuardId == g.Username)) return g;
            return null;
        }

        [HttpGet("/nanosec/{company}/{slug}/guards/{userId:int}/profile-photo")]
        public async Task<IActionResult> ClientGuardProfilePhoto(string slug, int userId, string? view)
        {
            var (s, c, fail) = await ClientAsync(slug, view, "guards", "guards");
            if (c == null) return fail!;
            var g = await ClientGuardAsync(c, userId);
            var file = GuardProfilePhotos.FileFor(Uploads, g?.ProfilePhotoPath);
            if (file == null) return NotFound();
            Response.Headers.CacheControl = "private, no-store";
            return PhysicalFile(file, GuardProfilePhotos.MimeFor(file));
        }

        [HttpGet("/nanosec/{company}/{slug}/guards/check-in-photo/{attendanceId:int}")]
        public async Task<IActionResult> ClientCheckInPhoto(string slug, int attendanceId, string? view)
        {
            var (s, c, fail) = await ClientAsync(slug, view, "guards", "guards");
            if (c == null) return fail!;
            var att = await ClientCheckIns(c).FirstOrDefaultAsync(a => a.Id == attendanceId);
            if (att == null) return NotFound();
            var orgId = c.Current.OrganizationId;
            if (!await _db.Users.IgnoreQueryFilters().AnyAsync(u => u.Role == "Guard" && u.OrganizationId == orgId && u.Username == att.GuardId)) return NotFound();
            var file = GuardIdentityChecks.CheckInPhotoFile(Uploads, att.PhotoPath);
            if (file == null) return NotFound();
            Response.Headers.CacheControl = "private, no-store";
            return PhysicalFile(file, GuardProfilePhotos.MimeFor(file));
        }

        /// <summary>JSON for the Compare photos pop-up: registered photo, the day's check-ins at the client's properties, previous/next day.</summary>
        [HttpGet("/nanosec/{company}/{slug}/guards/{userId:int}/compare")]
        public async Task<IActionResult> ClientCompare(string slug, int userId, string? date, string? view)
        {
            var (s, c, fail) = await ClientAsync(slug, view, "guards", "guards");
            if (c == null) return fail!;
            var g = await ClientGuardAsync(c, userId);
            if (g == null) return NotFound();
            var days = HistoryDays(c);
            var today = KenyaTime.Today();
            var first = GuardIdentityChecks.ClientWindowStartDate(days);
            var day = DateTime.TryParseExact(date, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d) ? d.Date : today;
            if (day > today) day = today;
            if (day < first) day = first;
            var dayFrom = KenyaTime.EatDateStartUtc(day);
            var dayTo = KenyaTime.EatDateStartUtc(day.AddDays(1));
            var openFrom = OpenFromUtc();
            var isToday = day == today;
            var names = c.Mine.ToDictionary(p => p.Id, p => p.Name);

            var list = await ClientCheckIns(c)
                .Where(a => a.GuardId == g.Username && ((a.Timestamp >= dayFrom && a.Timestamp < dayTo)
                    || (isToday && a.CheckOutTimestamp == null && a.Timestamp >= OnDuty.HardCutUtc() && (a.ExtendedUntilUtc ?? a.PlannedEndUtc ?? a.Timestamp.AddHours(OnDuty.FallbackShiftHours)) >= OnDuty.GraceCutUtc())))
                .OrderByDescending(a => a.Timestamp).Take(10).ToListAsync();
            var obIds = list.Where(a => a.IdentityCheckIncidentId != null).Select(a => a.IdentityCheckIncidentId!.Value).ToList();
            var updates = await _db.IncidentUpdates.IgnoreQueryFilters().AsNoTracking()
                .Where(u => obIds.Contains(u.DigitalOBId) && GuardIdentityChecks.ClientVisibleTypes.Contains(u.Type))
                .OrderBy(u => u.CreatedAt).ToListAsync();
            var company = c.Current.Organization?.Name ?? "Security company";
            var basePath = c.Base + "/guards";
            var vq = c.Qs.Length > 0 ? c.Qs.Replace("?", "&") : "";
            var post = await GuardIdentityChecks.PostOfAsync(_db, g.Id, list.FirstOrDefault()?.PropertyId ?? g.AssignedPropertyId);
            var assist = await AssistedCheckIn.MarksAsync(_db, list);

            return Json(new
            {
                name = ClientPortal.GuardName(g.Username ?? g.Email),
                workId = g.WorkId ?? "",
                post,
                profileUrl = string.IsNullOrEmpty(g.ProfilePhotoPath) ? null : $"{basePath}/{g.Id}/profile-photo?v={g.ProfilePhotoUpdatedAt?.Ticks ?? 0}{vq}",
                profileWhen = string.IsNullOrEmpty(g.ProfilePhotoPath) ? null : GuardProfilePhotos.Eat(g.ProfilePhotoUpdatedAt),
                date = day.ToString("yyyy-MM-dd"),
                dateLabel = isToday ? "Today, " + day.ToString("ddd d MMM", CultureInfo.InvariantCulture) : day.ToString("ddd d MMM yyyy", CultureInfo.InvariantCulture),
                prev = day > first ? day.AddDays(-1).ToString("yyyy-MM-dd") : null,
                prevLabel = day > first ? day.AddDays(-1).ToString("ddd d MMM", CultureInfo.InvariantCulture) : null,
                next = day < today ? day.AddDays(1).ToString("yyyy-MM-dd") : null,
                nextLabel = day < today ? day.AddDays(1).ToString("ddd d MMM", CultureInfo.InvariantCulture) : null,
                historyDays = days,
                checkIns = list.Select(a => new
                {
                    id = a.Id,
                    time = ClientPortal.Eat(a.Timestamp, "HH:mm"),
                    when = ClientPortal.Eat(a.Timestamp, "ddd d MMM HH:mm") + " EAT",
                    property = a.PropertyId is int pid && names.TryGetValue(pid, out var pn) ? pn : "",
                    inside = a.IsWithinGeofence,
                    checkedOut = a.CheckOutTimestamp == null ? null : ClientPortal.Eat(a.CheckOutTimestamp, "HH:mm"),
                    photoUrl = string.IsNullOrEmpty(a.PhotoPath) ? null : $"{basePath}/check-in-photo/{a.Id}{(vq.Length > 0 ? "?" + vq[1..] : "")}",
                    photoRemoved = string.IsNullOrEmpty(a.PhotoPath) && a.PhotoRemoved,
                    assisted = assist.GetValueOrDefault(a.Id)?.InBy != null ? assist[a.Id].InLabel : null,
                    assistConfirmed = assist.GetValueOrDefault(a.Id)?.InBy != null && assist[a.Id].Confirmed,
                    check = a.IdentityCheckStatus,
                    checkLabel = GuardIdentityChecks.StatusLabel(a.IdentityCheckStatus),
                    canReport = a.IdentityCheckStatus is not (GuardIdentityChecks.Reported or GuardIdentityChecks.Disputed),
                    updates = updates.Where(u => u.DigitalOBId == a.IdentityCheckIncidentId).Select(u => new
                    {
                        at = ClientPortal.Eat(u.CreatedAt, "d MMM HH:mm"),
                        who = u.AuthorRole == "Client" ? "You" : company,
                        title = u.Type,
                        note = u.Note ?? ""
                    })
                })
            });
        }

        [HttpPost("/nanosec/{company}/{slug}/guards/report")]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> ClientReportGuard(string slug, int attendanceId, int userId, string? date, string? note, string? view)
        {
            var (s, c, fail) = await ClientAsync(slug, view, "guards", "guards");
            if (c == null) return fail!;
            var (ok, msg) = await GuardIdentityChecks.ReportAsync(_db, c, attendanceId, note);
            TempData[ok ? "PortalSuccess" : "PortalError"] = msg;
            var extra = "compare=" + userId + (string.IsNullOrEmpty(date) ? "" : "&date=" + Uri.EscapeDataString(date));
            return Redirect(ClientUrl(c, "guards", extra));
        }

        // ---------------------------------------------------------------- property admin: guard photo card

        [HttpGet("/nanosec/{company}/{slug}/users/guards/{id:int}/photo")]
        public async Task<IActionResult> PaGuardPhoto(string slug, int id)
        {
            var (c, fail) = await PaAsync(slug, "users-guards", "Guard");
            if (c == null) return fail!;
            var guard = (await TiedGuardsAsync(c)).FirstOrDefault(g => g.Id == id);
            var file = GuardProfilePhotos.FileFor(Uploads, guard?.ProfilePhotoPath);
            if (file == null) return NotFound();
            Response.Headers.CacheControl = "private, no-store";
            return PhysicalFile(file, GuardProfilePhotos.MimeFor(file));
        }

        [HttpPost("/nanosec/{company}/{slug}/users/guards/{id:int}/photo")]
        [ValidateAntiForgeryToken]
        [RequestSizeLimit(12 * 1024 * 1024)]
        public async Task<IActionResult> PaSaveGuardPhoto(string slug, int id, IFormFile? GuardPhotoFile, string? GuardPhotoBase64, IFormFile? GuardPhotoUpload)
        {
            var (c, fail) = await PaAsync(slug, "users-guards", "Guard");
            if (c == null) return fail!;
            if (!(await TiedGuardsAsync(c)).Any(g => g.Id == id)) return PaBack(c, "/users/guards", err: "That guard does not work at this property.");
            var guard = await _db.Users.IgnoreQueryFilters().FirstOrDefaultAsync(u => u.Id == id && u.Role == "Guard" && u.OrganizationId == c.OrgId);
            if (guard == null) return PaBack(c, "/users/guards", err: "That guard does not work at this property.");
            var (photo, err) = await GuardProfilePhotos.ReadAsync(GuardPhotoFile, GuardPhotoBase64, GuardPhotoUpload);
            if (photo == null) return PaBack(c, $"/users/guards/{id}", err: err ?? "Take or upload a photo first.");
            var had = !string.IsNullOrEmpty(guard.ProfilePhotoPath);
            await GuardProfilePhotos.ApplyAsync(_db, Uploads, guard, photo, DisplayName(c.U), $"in the {c.P.Name} property admin area");
            await _db.SaveChangesAsync();
            return PaBack(c, $"/users/guards/{id}", ok: had ? "Guard photo replaced." : "Guard photo added.");
        }
    }
}
