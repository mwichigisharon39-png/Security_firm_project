using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Security_firm_project.Data;
using Security_firm_project.Services;

namespace Security_firm_project.Controllers
{
    /// <summary>
    /// NAN-43: "Extend shift" for supervisors (properties they cover), the operations admin (their company) and admins, plus the
    /// guard's "I agree" / "I can't stay" reply. Property admins extend through the property portal (PropertyPortalController).
    /// </summary>
    [Authorize]
    [Route("Shifts")]
    public class ShiftExtensionController : Controller
    {
        private readonly Security_firm_projectContext _db;
        public ShiftExtensionController(Security_firm_projectContext db) { _db = db; }

        private string Actor => User.FindFirstValue(ClaimTypes.Email) ?? User.Identity?.Name ?? "staff";

        [HttpPost("Extend")]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Extend(int attendanceId, int? addHours, string? until, string? reason, string? note, string? returnUrl)
        {
            var att = await _db.Attendance.IgnoreQueryFilters().Include(a => a.Property).FirstOrDefaultAsync(a => a.Id == attendanceId);
            string role;
            if (att?.Property == null) return Back(returnUrl, attendanceId, false, "That check-in was not found.");
            if (OpsAccess.IsOpsAdmin(User))
            {
                if (att.Property.OrganizationId != OpsAccess.OrgId(User)) return Forbid();
                role = "Ops Admin";
            }
            else if (User.IsInRole("Supervisor") || User.IsInRole("Admin"))
            {
                if (!await SupervisorScope.CanSeePropertyAsync(_db, User, att.PropertyId)) return Forbid();
                role = User.IsInRole("Supervisor") ? "Supervisor" : "Admin";
            }
            else return Forbid();

            var (ok, msg) = await ShiftExtension.ExtendAsync(_db, att, ShiftExtension.RequestedEndUtc(att, addHours, until), reason, note, Actor, role);
            return Back(returnUrl, attendanceId, ok, msg);
        }

        [HttpPost("ExtendReply")]
        [Authorize(Roles = "Guard")]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Reply(int attendanceId, string? reply)
        {
            var guard = await GuardIdentity.FindGuardAsync(_db, User.Identity?.Name);
            var att = await _db.Attendance.Include(a => a.Property).FirstOrDefaultAsync(a => a.Id == attendanceId);
            if (guard == null || att == null || !SupervisorPortal.MatchesGuard(guard, att.GuardId)) return Back(GuardUrls.Dashboard(User), attendanceId, false, "That shift is not yours.");
            var (ok, msg) = await ShiftExtension.ReplyAsync(_db, att, reply, GuardIdentity.CanonicalId(guard));
            return Back(GuardUrls.Dashboard(User), attendanceId, ok, msg);
        }

        private IActionResult Back(string? returnUrl, int attendanceId, bool ok, string msg)
        {
            TempData["ExtendFor"] = attendanceId;
            TempData["ExtendOk"] = ok;
            TempData["ExtendMsg"] = msg;
            var url = !string.IsNullOrWhiteSpace(returnUrl) && Url.IsLocalUrl(returnUrl) ? returnUrl : "/";
            return LocalRedirect(url);
        }
    }
}
