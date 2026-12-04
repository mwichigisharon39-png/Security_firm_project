using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.EntityFrameworkCore;
using Security_firm_project.Data;
using Security_firm_project.Models;
using Security_firm_project.Services;

namespace Security_firm_project.Controllers
{
    /// <summary>
    /// Operations: Settings → Photos for any property in the company (property picker), the photo notice pages,
    /// the company photo storage limit, and the Operations notification bell.
    /// </summary>
    [Authorize(Roles = "OpsAdmin")]
    [Route("Ops")]
    public class OpsPhotosController : Controller
    {
        private readonly Security_firm_projectContext _db;
        private readonly IUploadStorage _uploads;

        public OpsPhotosController(Security_firm_projectContext db, IUploadStorage uploads)
        {
            _db = db;
            _uploads = uploads;
        }

        private int OrgId => OpsAccess.OrgId(User);

        public override void OnActionExecuting(ActionExecutingContext context)
        {
            ViewBag.OpsOrgName = OpsAccess.OrgName(User);
            ViewBag.OpsUserName = OpsAccess.Actor(User);
            ViewBag.OpsRole = "Operations Admin";
            ViewBag.OpsNav = "photos";
            ViewData["Title"] = "Photos";
            base.OnActionExecuting(context);
        }

        private async Task<(PhotoPagesHandler? H, IActionResult? Fail)> HandlerAsync(int? property)
        {
            var orgId = OrgId;
            if (orgId <= 0) return (null, Forbid());
            var props = await _db.Properties.IgnoreQueryFilters().Include(p => p.Organization)
                .Where(p => p.OrganizationId == orgId).OrderBy(p => p.Name).ToListAsync();
            if (props.Count == 0) return (null, View("~/Views/Shared/Photos/NoProperties.cshtml"));
            var pick = property is int id ? props.FirstOrDefault(p => p.Id == id) : props[0];
            if (pick == null) return (null, NotFound());
            var p = await PhotoRetention.AuthorizedPropertyAsync(_db, User, pick.Id);
            if (p == null) return (null, Forbid());
            p.Organization ??= pick.Organization;
            return (new PhotoPagesHandler(this, _db, _uploads, p, true, "/Ops/Settings/Photos", "property=" + p.Id, props, "_OpsLayout"), null);
        }

        [HttpGet("Settings/Photos")]
        public async Task<IActionResult> Index(int? property, string? folder, string? tab)
        {
            var (h, fail) = await HandlerAsync(property);
            return h == null ? fail! : await h.IndexAsync(folder, tab);
        }

        [HttpGet("Settings/Photos/file")]
        public async Task<IActionResult> PhotoFile(int? property, string? key)
        {
            var (h, fail) = await HandlerAsync(property);
            return h == null ? fail! : await h.FileAsync(key, false);
        }

        [HttpGet("Settings/Photos/download")]
        public async Task<IActionResult> Download(int? property, string? key)
        {
            var (h, fail) = await HandlerAsync(property);
            return h == null ? fail! : await h.FileAsync(key, true);
        }

        [HttpPost("Settings/Photos/zip")]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Zip(int? property, string[]? keys, string? folder, string? label, string? back)
        {
            var (h, fail) = await HandlerAsync(property);
            return h == null ? fail! : await h.ZipAsync(keys, folder, label, back);
        }

        [HttpPost("Settings/Photos/review")]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Review(int? property, string[]? keys, string? folder, string? back)
        {
            var (h, fail) = await HandlerAsync(property);
            return h == null ? fail! : await h.ReviewAsync(keys, folder, back);
        }

        [HttpPost("Settings/Photos/approve")]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Approve(int? property, string[]? keys, string? reason, string? confirm, string? back)
        {
            var (h, fail) = await HandlerAsync(property);
            return h == null ? fail! : await h.ApproveAsync(keys, reason, confirm, back);
        }

        [HttpGet("Settings/Photos/due")]
        public async Task<IActionResult> Due(int? property)
        {
            var (h, fail) = await HandlerAsync(property);
            return h == null ? fail! : await h.DueAsync();
        }

        [HttpPost("Settings/Photos/due/proceed")]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Proceed(int? property, int noticeId)
        {
            var (h, fail) = await HandlerAsync(property);
            return h == null ? fail! : await h.ProceedAsync(noticeId);
        }

        [HttpPost("Settings/Photos/due/hold")]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Hold(int? property, int noticeId, int days)
        {
            var (h, fail) = await HandlerAsync(property);
            return h == null ? fail! : await h.HoldAsync(noticeId, days);
        }

        [HttpPost("Settings/Photos/limit")]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Limit(int? property, int limitMb)
        {
            var (h, fail) = await HandlerAsync(property);
            return h == null ? fail! : await h.LimitAsync(limitMb);
        }

        // ---- notification bell (company notices for Operations) ------------------------------------------------

        [HttpGet("Notifications/Open/{id:int}")]
        public async Task<IActionResult> OpenNotification(int id)
        {
            var n = await _db.AdminNotifications.IgnoreQueryFilters().FirstOrDefaultAsync(x => x.Id == id && x.OrganizationId == OrgId);
            if (n == null) return NotFound();
            if (n.ReadAt == null) { n.ReadAt = DateTime.UtcNow; n.ReadBy = User.Identity?.Name; await _db.SaveChangesAsync(); }
            return !string.IsNullOrEmpty(n.Link) && Url.IsLocalUrl(n.Link) ? Redirect(n.Link) : Redirect("/Ops/Home");
        }

        [HttpPost("Notifications/ReadAll")]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> ReadAllNotifications(string? returnUrl)
        {
            var orgId = OrgId;
            var now = DateTime.UtcNow; var me = User.Identity?.Name;
            await _db.AdminNotifications.IgnoreQueryFilters().Where(Security_firm_projectContext.AdminBellAllowed)
                .Where(x => x.OrganizationId == orgId && x.ReadAt == null)
                .ExecuteUpdateAsync(s => s.SetProperty(x => x.ReadAt, now).SetProperty(x => x.ReadBy, me));
            return !string.IsNullOrEmpty(returnUrl) && Url.IsLocalUrl(returnUrl) ? LocalRedirect(returnUrl) : Redirect("/Ops/Home");
        }
    }
}
