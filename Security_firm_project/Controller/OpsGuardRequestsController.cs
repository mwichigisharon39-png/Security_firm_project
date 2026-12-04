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
    /// Ops portal "Guard allocation": Summary (all properties + required headcount editor), Allocate, Requests (approve / fulfil / decline /
    /// notify property admin) and Missing &amp; cover. Client requests arrive here first and only here.
    /// </summary>
    [Authorize(Roles = "OpsAdmin,PropertyAdmin")]
    [Route("Ops")]
    public class OpsGuardRequestsController : Controller
    {
        private readonly Security_firm_projectContext _db;
        private readonly IConfiguration _config;
        public OpsGuardRequestsController(Security_firm_projectContext db, IConfiguration config) { _db = db; _config = config; }

        private int OrgId => OpsAccess.OrgId(User);
        private string Me => OpsAccess.Actor(User);

        public override void OnActionExecuting(ActionExecutingContext context)
        {
            if (!OpsAccess.IsOpsAdmin(User)) { context.Result = Redirect("/Ops/Properties"); return; }
            ViewBag.OpsOrgName = OpsAccess.OrgName(User);
            ViewBag.OpsUserName = OpsAccess.Actor(User);
            ViewBag.OpsRole = "Operations Admin";
            ViewBag.OpsNav = "guardrequests";
            base.OnActionExecuting(context);
        }

        [HttpGet("GuardRequests")]
        public async Task<IActionResult> Index(int? propertyId, string? tab, string? date, string? status, bool cross, string? missFrom, string? missTo)
        {
            var props = await _db.Properties.Where(p => p.OrganizationId == OrgId && p.IsActive).OrderBy(p => p.Name).ToListAsync();
            var chosen = props.FirstOrDefault(x => x.Id == propertyId);
            var p = chosen ?? props.FirstOrDefault();
            if (p == null) return View(new GuardAllocationService.Vm { Property = null! });
            var t = GuardAllocationService.NormTab(tab);
            var vm = new GuardAllocationService.Vm
            {
                Host = "ops", Property = p, Properties = props, Tab = t,
                AllMode = chosen == null && props.Count > 1, ScopePropertyIds = props.Select(x => x.Id).ToList(), Cross = cross, AllowCross = true,
                Date = GuardAllocationService.ParseDate(date) ?? KenyaTime.Today(),
                PageUrl = "/Ops/GuardRequests", PostUrlFormat = "/Ops/GuardRequests/{0}",
                CanRequest = false, CanManageRequests = true, CanEditRequirements = true,
                StatusFilter = t == "requests" ? (string.IsNullOrWhiteSpace(status) ? "Open" : status) : null,
                MissFrom = GuardAllocationService.ParseDate(missFrom), MissTo = GuardAllocationService.ParseDate(missTo),
                Actor = Me, Ok = TempData["GaOk"] as string, Err = TempData["GaErr"] as string,
                OpenFulfilId = TempData["GaFulfil"] is int fid ? fid : (int.TryParse(TempData["GaFulfil"]?.ToString(), out var fid2) ? fid2 : null)
            };
            await GuardAllocationService.FillAsync(_db, _config, vm);
            // NAN-43: client guard-requirement requests (change the headcount a property needs) are reviewed here too, same logic as the Admin page.
            if (t == "requests")
            {
                var (pend, recent) = await GuardRequirementReview.ListAsync(_db, OrgId, 8);
                ViewData["ClientReqs"] = pend; ViewData["ClientReqsRecent"] = recent;
            }
            // NAN-34: "On duty now" (open check-ins) for the property selected in the Coverage dropdown. Read-only.
            if (!vm.AllMode && t == "summary")
            {
                var open = await _db.Attendance.AsNoTracking().Where(a => a.PropertyId == p.Id && a.CheckOutTimestamp == null && a.Timestamp >= OnDuty.HardCutUtc() && (a.ExtendedUntilUtc ?? a.PlannedEndUtc ?? a.Timestamp.AddHours(OnDuty.FallbackShiftHours)) >= OnDuty.GraceCutUtc()).OrderBy(a => a.Timestamp).ToListAsync();
                if (open.Count > 0)
                {
                    var gs = await _db.Users.AsNoTracking().Where(u => u.OrganizationId == OrgId && u.Role == "Guard").ToListAsync();
                    var list = new List<string[]>();
                    foreach (var a in open)
                    {
                        var g = gs.FirstOrDefault(u => OpsSupport.MatchesGuard(OpsSupport.GuardKeys(u), a.GuardId));
                        if (g == null) continue;
                        list.Add(new[] { g.Username ?? g.Email ?? a.GuardId, a.Shift ?? "", KenyaTime.ToEat(a.Timestamp).ToString("HH:mm"),
                            g.AssignedPropertyId == p.Id ? "" : (g.AssignedPropertyId == null ? "no home property" : "home property elsewhere") });
                    }
                    ViewData["OnDutyNow"] = list;
                }
            }
            return View(vm);
        }

        private IActionResult Back(string? returnUrl, bool ok, string msg)
        {
            TempData[ok ? "GaOk" : "GaErr"] = msg;
            return Redirect(GuardAllocationService.SafeReturn(returnUrl, "/Ops/GuardRequests"));
        }

        /// <summary>NAN-43: approve a client's guard-requirement request: applies the day / night headcount to the property.</summary>
        [HttpPost("GuardRequests/requirements/approve"), ValidateAntiForgeryToken]
        public async Task<IActionResult> ApproveRequirement(int id, string? note, string? returnUrl)
        {
            var (ok, msg) = await GuardRequirementReview.ApproveAsync(_db, OrgId, id, Me, note);
            return Back(returnUrl, ok, msg);
        }

        [HttpPost("GuardRequests/requirements/decline"), ValidateAntiForgeryToken]
        public async Task<IActionResult> DeclineRequirement(int id, string? note, string? returnUrl)
        {
            var (ok, msg) = await GuardRequirementReview.RejectAsync(_db, OrgId, id, Me, note);
            return Back(returnUrl, ok, msg);
        }

        private Task<GuardShiftRequest?> Req(int id) => _db.GuardShiftRequests.FirstOrDefaultAsync(r => r.Id == id && r.OrganizationId == OrgId);

        [HttpPost("GuardRequests/approve"), ValidateAntiForgeryToken]
        public async Task<IActionResult> Approve(int id, string? note, bool notifyPa, string? returnUrl)
        {
            var r = await Req(id); if (r == null) return Back(returnUrl, false, "Request not found.");
            var (ok, msg) = await GuardAllocationService.ApproveAsync(_db, Me, r, note, notifyPa);
            // NAN-15: the Action pop-up approves in place and goes straight to the guard picker (no page bounce).
            if (Request.Headers["X-Requested-With"] == "fetch") return Json(new { ok, message = msg, fulfil = ok && GuardAllocationService.IsNewStyle(r) });
            if (ok && GuardAllocationService.IsNewStyle(r)) TempData["GaFulfil"] = r.Id; // opens the guard picker after the redirect
            return Back(returnUrl, ok, msg);
        }

        [HttpPost("GuardRequests/decline"), ValidateAntiForgeryToken]
        public async Task<IActionResult> Decline(int id, string? note, bool notifyPa, string? returnUrl)
        {
            var r = await Req(id); if (r == null) return Back(returnUrl, false, "Request not found.");
            var (ok, msg) = await GuardAllocationService.DeclineAsync(_db, Me, r, note, notifyPa);
            return Back(returnUrl, ok, msg);
        }

        [HttpPost("GuardRequests/fulfil"), ValidateAntiForgeryToken]
        public async Task<IActionResult> Fulfil(int id, int[]? guardIds, string? note, bool notifyPa, string? returnUrl)
        {
            var r = await Req(id); if (r == null) return Back(returnUrl, false, "Request not found.");
            var (ok, msg) = await GuardAllocationService.FulfilAsync(_db, User, _config, r, (guardIds ?? Array.Empty<int>()).Distinct().ToList(), note, notifyPa);
            return Back(returnUrl, ok, msg);
        }

        /// <summary>Temporary guards due back: per guard "Return" (to the unassigned pool) or "Keep" (stays on the property). Form fields d_{guardUserId}.</summary>
        [HttpPost("GuardRequests/dueback"), ValidateAntiForgeryToken]
        public async Task<IActionResult> DueBack(int id, string? returnUrl)
        {
            var r = await Req(id); if (r == null) return Back(returnUrl, false, "Request not found.");
            var decisions = new Dictionary<int, string>();
            foreach (var key in Request.Form.Keys.Where(k => k.StartsWith("d_")))
                if (int.TryParse(key[2..], out var gid)) { var v = Request.Form[key].ToString(); if (v is "Return" or "Keep") decisions[gid] = v; }
            var (ok, msg) = await GuardAllocationService.DecideAsync(_db, Me, r, decisions);
            return Back(returnUrl, ok, msg);
        }

        [HttpPost("GuardRequests/extend"), ValidateAntiForgeryToken]
        public async Task<IActionResult> Extend(int id, DateTime? endDate, string? returnUrl)
        {
            var r = await Req(id); if (r == null) return Back(returnUrl, false, "Request not found.");
            var (ok, msg) = await GuardAllocationService.ExtendAsync(_db, Me, r, endDate);
            return Back(returnUrl, ok, msg);
        }

        [HttpPost("GuardRequests/notifypa"), ValidateAntiForgeryToken]
        public async Task<IActionResult> NotifyPa(int id, string? message, string? returnUrl)
        {
            var r = await Req(id); if (r == null) return Back(returnUrl, false, "Request not found.");
            var (ok, msg) = await GuardAllocationService.NotifyPropertyAsync(_db, Me, r, message);
            return Back(returnUrl, ok, msg);
        }

        [HttpPost("GuardRequests/requirement"), ValidateAntiForgeryToken]
        public async Task<IActionResult> Requirement(int propertyId, string? shift, string? dayType, int required, int? postId, DateTime? from, string? returnUrl)
        {
            var p = await _db.Properties.FirstOrDefaultAsync(x => x.Id == propertyId && x.OrganizationId == OrgId);
            if (p == null) return Back(returnUrl, false, "Property not found.");
            var (ok, msg) = await GuardAllocationService.SaveRequirementAsync(_db, Me, p, shift, dayType, required, postId, from);
            return Back(returnUrl, ok, msg);
        }

        [HttpPost("GuardRequests/assign"), ValidateAntiForgeryToken]
        public async Task<IActionResult> Assign(int propertyId, string? date, string? shift, int[]? guardIds, bool asCover, string? returnUrl, string? warningNote = null)
        {
            if (!await _db.Properties.AnyAsync(x => x.Id == propertyId && x.OrganizationId == OrgId)) return Back(returnUrl, false, "Property not found.");
            if (!DateTime.TryParseExact(date, "yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out var day))
                return Back(returnUrl, false, "Choose a date.");
            var (ok, msg, _) = await ShiftRoster.AssignAsync(_db, User, _config, propertyId, day, shift ?? "", (guardIds ?? Array.Empty<int>()).Distinct().ToList(), asCover, null, warningNote);
            return Back(returnUrl, ok, msg);
        }

        [HttpPost("GuardRequests/remove"), ValidateAntiForgeryToken]
        public async Task<IActionResult> Remove(int id, string? returnUrl)
        {
            if (!await _db.ShiftAssignments.AnyAsync(a => a.Id == id && a.OrganizationId == OrgId)) return Back(returnUrl, false, "Roster entry not found.");
            var (ok, msg) = await ShiftRoster.RemoveAsync(_db, User, id);
            return Back(returnUrl, ok, msg);
        }
    }
}
