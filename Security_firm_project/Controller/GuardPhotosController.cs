using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Security_firm_project.Data;
using Security_firm_project.Models;
using Security_firm_project.Services;

namespace Security_firm_project.Controllers
{
    /// <summary>
    /// Guard photos (staff side): the registered photo of a guard and the "Not the right guard" answers.
    /// Every picture is served here after an access check; /uploads/guard-profile is never a static file.
    /// Clients use their own routes in the property portal (PropertyPortalController.GuardPhotos.cs).
    /// </summary>
    [Authorize]
    public class GuardPhotosController : Controller
    {
        private readonly Security_firm_projectContext _db;
        private readonly IUploadStorage _uploads;

        public GuardPhotosController(Security_firm_projectContext db, IUploadStorage uploads)
        {
            _db = db;
            _uploads = uploads;
        }

        private string Actor => User.FindFirstValue(ClaimTypes.Name) ?? User.Identity?.Name ?? "unknown";

        private static bool IsCompanyStaff(ClaimsPrincipal u) =>
            u.IsInRole("OpsAdmin") || u.IsInRole("Admin") || u.IsInRole("Office");

        private async Task<User?> GuardInMyCompanyAsync(int userId)
        {
            var org = OpsAccess.OrgId(User);
            if (org <= 0) return null;
            return await _db.Users.IgnoreQueryFilters().FirstOrDefaultAsync(u => u.Id == userId && u.Role == "Guard" && u.OrganizationId == org);
        }

        /// <summary>Supervisor: the guard is allocated to a property they cover, or checked in at one in the last 30 days.</summary>
        private async Task<bool> SupervisorCoversGuardAsync(User g)
        {
            var visible = await SupervisorScope.VisiblePropertyIdsAsync(_db, User);
            if (visible == null) return true;
            if (g.AssignedPropertyId is int ap && visible.Contains(ap)) return true;
            var since = DateTime.UtcNow.AddDays(-30);
            return await _db.Attendance.IgnoreQueryFilters().AnyAsync(a => a.GuardId == g.Username && a.PropertyId != null
                && visible.Contains(a.PropertyId.Value) && a.Timestamp >= since);
        }

        private async Task<bool> CanSeeAsync(User g)
        {
            if (PropertyPortal.PortalSessionSlug(User) != null && !OpsAccess.IsOpsAdmin(User)) return false; // portal sessions use portal routes
            if (IsCompanyStaff(User)) return true;
            if (User.IsInRole("Supervisor")) return await SupervisorCoversGuardAsync(g);
            return User.IsInRole("Guard") && PropertyPortal.UserId(User) == g.Id; // a guard may see their own photo
        }

        private async Task<bool> CanManageAsync(User g)
        {
            if (PropertyPortal.PortalSessionSlug(User) != null && !OpsAccess.IsOpsAdmin(User)) return false;
            if (IsCompanyStaff(User)) return true;
            if (User.IsInRole("Supervisor")) return await SupervisorCoversGuardAsync(g);
            return false;
        }

        [HttpGet("/GuardPhotos/{userId:int}/profile")]
        public async Task<IActionResult> Profile(int userId)
        {
            var g = await GuardInMyCompanyAsync(userId);
            if (g == null || !await CanSeeAsync(g)) return NotFound();
            var file = GuardProfilePhotos.FileFor(_uploads, g.ProfilePhotoPath);
            if (file == null) return NotFound();
            Response.Headers.CacheControl = "private, no-store";
            return PhysicalFile(file, GuardProfilePhotos.MimeFor(file));
        }

        [HttpPost("/GuardPhotos/{userId:int}/profile")]
        [ValidateAntiForgeryToken]
        [RequestSizeLimit(12 * 1024 * 1024)]
        public async Task<IActionResult> SaveProfile(int userId, IFormFile? GuardPhotoFile, string? GuardPhotoBase64, IFormFile? GuardPhotoUpload, string? returnUrl)
        {
            var back = !string.IsNullOrEmpty(returnUrl) && Url.IsLocalUrl(returnUrl) ? returnUrl : "/";
            _back = back;
            var g = await GuardInMyCompanyAsync(userId);
            if (g == null || !await CanManageAsync(g)) return NotFound();
            var (photo, err) = await GuardProfilePhotos.ReadAsync(GuardPhotoFile, GuardPhotoBase64, GuardPhotoUpload);
            if (photo == null)
            {
                Flash(false, err ?? "Take or upload a photo first.");
                return LocalRedirect(back);
            }
            var had = !string.IsNullOrEmpty(g.ProfilePhotoPath);
            await GuardProfilePhotos.ApplyAsync(_db, _uploads, g, photo, Actor, "from the guard profile");
            await _db.SaveChangesAsync();
            Flash(true, had ? "Guard photo replaced." : "Guard photo added.");
            return LocalRedirect(back);
        }

        private string? _back;

        // Ops pages read Success / Error; Supervisor pages read StatusMessage / IsSuccess.
        private void Flash(bool ok, string msg)
        {
            var back = _back ?? "";
            if (back.StartsWith("/Supervisor", StringComparison.OrdinalIgnoreCase) || (!back.StartsWith("/Ops", StringComparison.OrdinalIgnoreCase) && !User.IsInRole("OpsAdmin") && User.IsInRole("Supervisor")))
            {
                TempData["StatusMessage"] = msg;
                TempData["IsSuccess"] = ok;
            }
            else TempData[ok ? "Success" : "Error"] = msg;
        }

        // ---------------------------------------------------------------- "Not the right guard" answers (Ops Admin, Admin, Supervisor)

        [HttpGet("/PhotoChecks/{attendanceId:int}/check-in-photo")]
        [Authorize(Roles = "OpsAdmin,Admin,Supervisor")]
        public async Task<IActionResult> CheckInPhoto(int attendanceId)
        {
            var att = await _db.Attendance.IgnoreQueryFilters().Include(a => a.Property).FirstOrDefaultAsync(a => a.Id == attendanceId);
            if (att == null || att.IdentityCheckIncidentId == null || !await GuardIdentityChecks.StaffCanActAsync(_db, User, att)) return NotFound();
            var file = GuardIdentityChecks.CheckInPhotoFile(_uploads, att.PhotoPath);
            if (file == null) return NotFound();
            Response.Headers.CacheControl = "private, no-store";
            return PhysicalFile(file, GuardProfilePhotos.MimeFor(file));
        }

        [HttpGet("/PhotoChecks/{attendanceId:int}/profile-photo")]
        [Authorize(Roles = "OpsAdmin,Admin,Supervisor")]
        public async Task<IActionResult> CheckProfilePhoto(int attendanceId)
        {
            var att = await _db.Attendance.IgnoreQueryFilters().Include(a => a.Property).FirstOrDefaultAsync(a => a.Id == attendanceId);
            if (att == null || att.IdentityCheckIncidentId == null || !await GuardIdentityChecks.StaffCanActAsync(_db, User, att)) return NotFound();
            var g = await GuardIdentityChecks.GuardOfAsync(_db, att, att.Property!.OrganizationId);
            var file = GuardProfilePhotos.FileFor(_uploads, g?.ProfilePhotoPath);
            if (file == null) return NotFound();
            Response.Headers.CacheControl = "private, no-store";
            return PhysicalFile(file, GuardProfilePhotos.MimeFor(file));
        }

        [HttpPost("/PhotoChecks/{attendanceId:int}/confirm")]
        [Authorize(Roles = "OpsAdmin,Admin,Supervisor")]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Confirm(int attendanceId, string? note, string? returnUrl)
        {
            _back = SafeBack(returnUrl);
            var (ok, msg) = await GuardIdentityChecks.ConfirmAsync(_db, User, attendanceId, note, Actor);
            Flash(ok, msg);
            return LocalRedirect(SafeBack(returnUrl));
        }

        [HttpPost("/PhotoChecks/{attendanceId:int}/wrong")]
        [Authorize(Roles = "OpsAdmin,Admin,Supervisor")]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Wrong(int attendanceId, string? note, int? reliefUserId, string? clientMessage, bool confirmWrong, string? returnUrl)
        {
            _back = SafeBack(returnUrl);
            if (!confirmWrong)
            {
                Flash(false, "Nothing changed. Tick the box to confirm this is the wrong guard.");
                return LocalRedirect(SafeBack(returnUrl));
            }
            var (ok, msg) = await GuardIdentityChecks.WrongAsync(_db, User, attendanceId, note, reliefUserId, clientMessage, Actor);
            Flash(ok, msg);
            return LocalRedirect(SafeBack(returnUrl));
        }

        private string SafeBack(string? returnUrl) =>
            !string.IsNullOrEmpty(returnUrl) && Url.IsLocalUrl(returnUrl) ? returnUrl
            : User.IsInRole("OpsAdmin") ? GuardIdentityChecks.OpsLink : GuardIdentityChecks.SupervisorLink;
    }

    /// <summary>Guard photos: Ops Admin list of client "Not the right guard" reports (unanswered first).</summary>
    [Authorize(Roles = "OpsAdmin")]
    [Route("Ops")]
    public class OpsPhotoChecksController : Controller
    {
        private readonly Security_firm_projectContext _db;
        public OpsPhotoChecksController(Security_firm_projectContext db) => _db = db;

        public override void OnActionExecuting(Microsoft.AspNetCore.Mvc.Filters.ActionExecutingContext context)
        {
            ViewBag.OpsOrgName = OpsAccess.OrgName(User);
            ViewBag.OpsUserName = OpsAccess.Actor(User);
            ViewBag.OpsRole = "Operations Admin";
            ViewBag.OpsNav = "photochecks";
            base.OnActionExecuting(context);
        }

        [HttpGet("PhotoChecks")]
        public async Task<IActionResult> Index()
        {
            var orgId = OpsAccess.OrgId(User);
            if (orgId <= 0) return NotFound();
            var rows = await GuardIdentityChecks.LoadAsync(_db, orgId, null);
            var relief = new Dictionary<int, List<GuardCoverAssignment.Candidate>>();
            foreach (var r in rows.Where(r => r.Waiting))
                relief[r.Att.Id] = await GuardIdentityChecks.ReliefCandidatesAsync(_db, User, r.Property, r.Att.GuardId);
            ViewBag.Relief = relief;
            return View("~/Views/Ops/PhotoChecks.cshtml", rows);
        }
    }
}
