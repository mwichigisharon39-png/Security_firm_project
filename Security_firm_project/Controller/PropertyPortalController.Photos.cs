using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Security_firm_project.Models;
using Security_firm_project.Services;

namespace Security_firm_project.Controllers
{
    /// <summary>Property admin: Settings → Photos for their own property, the photo notice pages, and the property admin bell.</summary>
    public partial class PropertyPortalController
    {
        private async Task<(PhotoPagesHandler? H, IActionResult? Fail)> PhotoHandlerAsync(string slug)
        {
            var (c, fail) = await PaAsync(slug, "settings-photos", "Photos");
            if (c == null) return (null, fail);
            var p = await PhotoRetention.AuthorizedPropertyAsync(_db, User, c.P.Id);
            if (p == null || p.OrganizationId != c.OrgId) return (null, Forbid());
            // Load the company in this context (the portal session's property graph is a separate instance of the same rows).
            p.Organization ??= await _db.Organizations.IgnoreQueryFilters().FirstOrDefaultAsync(o => o.Id == p.OrganizationId);
            return (new PhotoPagesHandler(this, _db, Uploads, p, false, c.Base + "/settings/photos", "", new List<Property>(), "_PortalLayout"), null);
        }

        [HttpGet("/nanosec/{company}/{slug}/settings/photos")]
        public async Task<IActionResult> PaPhotos(string slug, string? folder, string? tab)
        {
            var (h, fail) = await PhotoHandlerAsync(slug);
            return h == null ? fail! : await h.IndexAsync(folder, tab);
        }

        [HttpGet("/nanosec/{company}/{slug}/settings/photos/file")]
        public async Task<IActionResult> PaPhotoFile(string slug, string? key)
        {
            var (h, fail) = await PhotoHandlerAsync(slug);
            return h == null ? fail! : await h.FileAsync(key, false);
        }

        [HttpGet("/nanosec/{company}/{slug}/settings/photos/download")]
        public async Task<IActionResult> PaPhotoDownload(string slug, string? key)
        {
            var (h, fail) = await PhotoHandlerAsync(slug);
            return h == null ? fail! : await h.FileAsync(key, true);
        }

        [HttpPost("/nanosec/{company}/{slug}/settings/photos/zip")]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> PaPhotoZip(string slug, string[]? keys, string? folder, string? label, string? back)
        {
            var (h, fail) = await PhotoHandlerAsync(slug);
            return h == null ? fail! : await h.ZipAsync(keys, folder, label, back);
        }

        [HttpPost("/nanosec/{company}/{slug}/settings/photos/review")]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> PaPhotoReview(string slug, string[]? keys, string? folder, string? back)
        {
            var (h, fail) = await PhotoHandlerAsync(slug);
            return h == null ? fail! : await h.ReviewAsync(keys, folder, back);
        }

        [HttpPost("/nanosec/{company}/{slug}/settings/photos/approve")]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> PaPhotoApprove(string slug, string[]? keys, string? reason, string? confirm, string? back)
        {
            var (h, fail) = await PhotoHandlerAsync(slug);
            return h == null ? fail! : await h.ApproveAsync(keys, reason, confirm, back);
        }

        [HttpGet("/nanosec/{company}/{slug}/settings/photos/due")]
        public async Task<IActionResult> PaPhotoDue(string slug)
        {
            var (h, fail) = await PhotoHandlerAsync(slug);
            return h == null ? fail! : await h.DueAsync();
        }

        [HttpPost("/nanosec/{company}/{slug}/settings/photos/due/proceed")]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> PaPhotoProceed(string slug, int noticeId)
        {
            var (h, fail) = await PhotoHandlerAsync(slug);
            return h == null ? fail! : await h.ProceedAsync(noticeId);
        }

        [HttpPost("/nanosec/{company}/{slug}/settings/photos/due/hold")]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> PaPhotoHold(string slug, int noticeId, int days)
        {
            var (h, fail) = await PhotoHandlerAsync(slug);
            return h == null ? fail! : await h.HoldAsync(noticeId, days);
        }

        /// <summary>Opens a property admin notification (own notifications only), marks it read, and follows its link.</summary>
        [HttpGet("/nanosec/{company}/{slug}/notifications/{id:int}")]
        public async Task<IActionResult> PaOpenNotification(string slug, int id)
        {
            var (c, fail) = await PaAsync(slug, "notifications", "Notifications");
            if (c == null) return fail!;
            var n = await _db.UserNotifications.IgnoreQueryFilters().FirstOrDefaultAsync(x => x.Id == id && x.UserId == c.U.Id && x.OrganizationId == c.OrgId);
            if (n == null) return NotFound();
            if (n.ReadAt == null) { n.ReadAt = DateTime.UtcNow; await _db.SaveChangesAsync(); }
            return !string.IsNullOrEmpty(n.Link) && Url.IsLocalUrl(n.Link) ? Redirect(n.Link) : Redirect(c.Base + "/overview");
        }

        [HttpPost("/nanosec/{company}/{slug}/notifications/read-all")]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> PaReadAllNotifications(string slug, string? returnUrl)
        {
            var (c, fail) = await PaAsync(slug, "notifications", "Notifications");
            if (c == null) return fail!;
            var now = DateTime.UtcNow;
            var types = PhotoLibrary.NotifTypes;
            await _db.UserNotifications.IgnoreQueryFilters().Where(x => x.UserId == c.U.Id && x.OrganizationId == c.OrgId && x.ReadAt == null && types.Contains(x.Type))
                .ExecuteUpdateAsync(s => s.SetProperty(x => x.ReadAt, now));
            return !string.IsNullOrEmpty(returnUrl) && Url.IsLocalUrl(returnUrl) ? LocalRedirect(returnUrl) : Redirect(c.Base + "/overview");
        }
    }
}
