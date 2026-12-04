using System.Text;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.EntityFrameworkCore;
using Security_firm_project.Data;
using Security_firm_project.Models;
using Security_firm_project.Services;

namespace Security_firm_project.Controllers
{
    public class OpsHandoversVm
    {
        public List<ShiftHandover> Rows { get; set; } = new();
        public ShiftHandoverService.Stats Stats { get; set; } = new();
        public ShiftHandoverService.Settings Settings { get; set; } = new();
        public OpsScopeLookups Lookups { get; set; } = new();
        public DateTime From { get; set; }
        public DateTime To { get; set; }
        public string? Status { get; set; }
        /// <summary>NAN-21: GuardToGuard / ViaSupervisor filter (empty = all).</summary>
        public string? Type { get; set; }
        public int? PropertyId { get; set; }
        public int? RegionId { get; set; }
        public List<OpsHandoverPropertyRow> ByProperty { get; set; } = new();
    }

    public record OpsHandoverPropertyRow(Property Property, ShiftHandoverService.Stats Stats);

    public class OpsHandoverDetailVm
    {
        public ShiftHandover H { get; set; } = null!;
        public string? CoverUrl { get; set; }
        public ShiftHandoverService.ViaPanelVm? Via { get; set; }
        public ShiftExtension.FormVm? Extend { get; set; }
    }

    public class OpsHandoverChecklistVm
    {
        public Property? Property { get; set; }
        public string ItemsText { get; set; } = "";
        public string DefaultText { get; set; } = "";
        public bool UsingDefault { get; set; }
        public ShiftHandoverService.Settings Settings { get; set; } = new();
        public List<Property> Properties { get; set; } = new();
        public Dictionary<int, int> PropertyCounts { get; set; } = new();
    }

    /// <summary>
    /// Ops portal shift handovers: company-wide list with sign-off, detail, escalation alerts (no relief / urgent),
    /// the Shift handovers report (+CSV), default checklist + alert settings, and each property's checklist.
    /// Guards hand over on their own portal; property supervisors sign off on their dashboard.
    /// </summary>
    [Authorize(Roles = "OpsAdmin,PropertyAdmin")]
    [Route("Ops")]
    public class OpsHandoversController : Controller
    {
        private readonly Security_firm_projectContext _db;
        private readonly IConfiguration _config;
        public OpsHandoversController(Security_firm_projectContext db, IConfiguration config) { _db = db; _config = config; }

        private int OrgId => OpsAccess.OrgId(User);

        public override void OnActionExecuting(ActionExecutingContext context)
        {
            if (!OpsAccess.IsOpsAdmin(User))
            {
                context.Result = Redirect("/Ops/Properties");
                return;
            }
            ViewBag.OpsOrgName = OpsAccess.OrgName(User);
            ViewBag.OpsUserName = OpsAccess.Actor(User);
            ViewBag.OpsRole = "Operations Admin";
            ViewBag.OpsNav = "handovers";
            base.OnActionExecuting(context);
        }

        private IQueryable<ShiftHandover> Org() =>
            _db.ShiftHandovers.Include(h => h.Property).ThenInclude(s => s!.Zone).ThenInclude(z => z!.Region)
                .Where(h => h.OrganizationId == OrgId);

        private async Task<OpsHandoversVm> LoadAsync(DateTime? from, DateTime? to, string? status, int? propertyId, int? regionId, int take = 500, string? type = null, bool recentOnly = false)
        {
            var today = KenyaTime.Today();
            DateTime f, t;
            if (recentOnly)
            {
                var horizonStart = today.AddDays(-2).Date;
                var horizonEnd = today.Date;
                f = (from ?? horizonStart).Date;
                t = (to ?? horizonEnd).Date;
                if (f < horizonStart) f = horizonStart;
                if (t > horizonEnd) t = horizonEnd;
                if (t < f) t = f;
            }
            else
            {
                f = (from ?? (status == "review" ? today.AddDays(-7) : today)).Date;
                t = (to ?? today).Date;
                if (t < f) t = f;
            }
            var q = Org().Where(h => h.ShiftDate >= f && h.ShiftDate <= t);
            if (propertyId is int sid) q = q.Where(h => h.PropertyId == sid);
            if (regionId is int rid) q = q.Where(h => h.Property != null && h.Property.Zone != null && h.Property.Zone.RegionId == rid);
            if (type == ShiftHandoverService.TypeViaSupervisor) q = q.Where(h => h.HandoverType == ShiftHandoverService.TypeViaSupervisor);
            else if (type == ShiftHandoverService.TypeGuardToGuard) q = q.Where(h => h.HandoverType != ShiftHandoverService.TypeViaSupervisor);
            q = status switch
            {
                "review" => q.Where(h => h.ReviewedAt == null && h.Status != ShiftHandoverService.Submitted
                    && h.Status != ShiftHandoverService.AwaitingSupervisor && h.Status != ShiftHandoverService.HeldBySupervisor),
                "issues" => q.Where(h => h.Status == ShiftHandoverService.AcceptedWithIssues || h.PropertyStatus == "Issues"),
                "norelief" => q.Where(h => h.NoReliefAt != null),
                "escalated" => q.Where(h => h.UrgentAlertedAt != null),
                "waiting" => q.Where(h => h.Status == ShiftHandoverService.Submitted || h.Status == ShiftHandoverService.AwaitingSupervisor || h.Status == ShiftHandoverService.HeldBySupervisor),
                _ => q
            };
            var rows = await q.OrderByDescending(h => h.ShiftEndUtc).Take(take).ToListAsync();
            var set = ShiftHandoverService.Load(_config);
            return new OpsHandoversVm
            {
                Rows = rows, Stats = ShiftHandoverService.StatsOf(rows, set), Settings = set,
                Lookups = await OpsScopeLookups.LoadAsync(_db, OrgId),
                From = f, To = t, Status = status, Type = type, PropertyId = propertyId, RegionId = regionId,
                ByProperty = rows.Where(h => h.Property != null).GroupBy(h => h.PropertyId)
                    .Select(g => new OpsHandoverPropertyRow(g.First().Property!, ShiftHandoverService.StatsOf(g.ToList(), set)))
                    .OrderBy(r => r.Property.Name).ToList()
            };
        }

        [HttpGet("Handovers")]
        public async Task<IActionResult> Index(DateTime? from, DateTime? to, string? status, int? propertyId, int? regionId, string? type)
        {
            var vm = await LoadAsync(from, to, status, propertyId, regionId, type: type, recentOnly: true);
            ViewBag.Alerts = await Org().Where(h => h.Status == ShiftHandoverService.NoRelief || h.Status == ShiftHandoverService.AwaitingSupervisor || (h.UrgentAlertedAt != null && h.ShiftEndUtc >= DateTime.UtcNow.AddHours(-24)))
                .OrderByDescending(h => h.UrgentAlertedAt != null).ThenBy(h => h.ShiftEndUtc).Take(20).ToListAsync();
            return View(vm);
        }

        [HttpGet("Handovers/{id:int}")]
        public async Task<IActionResult> Detail(int id)
        {
            var h = await Org().FirstOrDefaultAsync(x => x.Id == id);
            if (h == null) return NotFound();
            var vm = new OpsHandoverDetailVm { H = h };
            if (ShiftHandoverService.IsVia(h) && ShiftHandoverService.IsHeldStatus(h.Status))
                vm.Via = new ShiftHandoverService.ViaPanelVm { H = h, CanAct = await ShiftHandoverService.CanHandleAsync(_db, User, h) == null,
                    Options = await ShiftHandoverService.SubstituteOptionsAsync(_db, User, h), ReturnUrl = $"/Ops/Handovers/{h.Id}" };
            if (h.Status == ShiftHandoverService.NoRelief)
            {
                var (d, n) = await ShiftHandoverService.NextShiftAsync(_db, OrgId, h);
                vm.CoverUrl = $"/Ops/Roster?propertyId={h.PropertyId}&shiftName={Uri.EscapeDataString(n)}&date={d:yyyy-MM-dd}";
                vm.Extend = await ShiftExtension.OutgoingFormAsync(_db, h, $"/Ops/Handovers/{h.Id}", "ops");
            }
            return View(vm);
        }

        [HttpPost("Handovers/{id:int}/SignOff")]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> SignOff(int id, string? note, string? returnUrl)
        {
            var h = await Org().FirstOrDefaultAsync(x => x.Id == id);
            if (h == null) return NotFound();
            var (_, msg) = await ShiftHandoverService.SignOffAsync(_db, User, h, note);
            TempData["Success"] = msg;
            if (!string.IsNullOrEmpty(returnUrl) && Url.IsLocalUrl(returnUrl)) return LocalRedirect(returnUrl);
            return Redirect($"/Ops/Handovers/{id}");
        }

        [HttpGet("Handovers/Report")]
        public async Task<IActionResult> Report(DateTime? from, DateTime? to, int? propertyId, int? regionId)
        {
            ViewBag.OpsNav = "handoverreport";
            return View(await LoadAsync(from, to, null, propertyId, regionId, 5000));
        }

        [HttpGet("Handovers/Report.csv")]
        public async Task<IActionResult> ReportCsv(DateTime? from, DateTime? to, int? propertyId, int? regionId)
        {
            var vm = await LoadAsync(from, to, null, propertyId, regionId, 20000);
            var sb = new StringBuilder();
            sb.AppendLine("Id,Shift date,Shift,Property,Region,Zone,Outgoing guard,Submitted (EAT),Property status,Incoming guard,Relief check-in (EAT),Taken over (EAT),Status,On time,Items with problems,No relief alert (EAT),Escalated (EAT),Time to cover (min),Extra time (min),Signed off by,Signed off (EAT),Outgoing note,Incoming issues");
            foreach (var h in vm.Rows.OrderBy(r => r.ShiftEndUtc))
            {
                var bad = ShiftHandoverService.Answers(h.IncomingChecklistJson ?? h.OutgoingChecklistJson).Count(a => a.Status != ShiftHandoverService.Present);
                string E(DateTime? d) => d == null ? "" : ShiftHandoverService.Eat(d, "yyyy-MM-dd HH:mm");
                var cells = new[]
                {
                    h.Id.ToString(), h.ShiftDate.ToString("yyyy-MM-dd"), h.ShiftName, h.Property?.Name, h.Property?.Zone?.Region?.Name, h.Property?.Zone?.Name,
                    h.OutgoingGuardId, E(h.SubmittedAt), h.PropertyStatus, h.IncomingGuardId, E(h.IncomingCheckedInAt), E(h.TakenOverAt),
                    ShiftHandoverService.StatusText(h), ShiftHandoverService.IsOnTime(h, vm.Settings) ? "Yes" : "No", bad.ToString(),
                    E(h.NoReliefAt), E(h.UrgentAlertedAt), h.TimeToCoverMinutes?.ToString(), h.ExtraMinutes?.ToString(),
                    h.ReviewedBy, E(h.ReviewedAt), h.OutgoingNotes, h.IncomingNotes
                };
                sb.AppendLine(string.Join(",", cells.Select(Csv)));
            }
            var name = $"shift-handovers_{vm.From:yyyyMMdd}-{vm.To:yyyyMMdd}.csv";
            return File(Encoding.UTF8.GetPreamble().Concat(Encoding.UTF8.GetBytes(sb.ToString())).ToArray(), "text/csv", name);
        }

        /// <summary>NAN7: same rows and filters as Report.csv, as a PDF.</summary>
        [HttpGet("Handovers/Report.pdf")]
        public async Task<IActionResult> ReportPdf(DateTime? from, DateTime? to, int? propertyId, int? regionId) =>
            Security_firm_project.Services.ReportPdf.FromCsvResult(await ReportCsv(from, to, propertyId, regionId),
                await Security_firm_project.Services.ReportPdf.OrgNameAsync(_db, User), "Shift handovers");

        private static string Csv(string? v)
        {
            v ??= "";
            // Neutralise spreadsheet formulas, then quote.
            if (v.Length > 0 && "=+-@".Contains(v[0])) v = "'" + v;
            return "\"" + v.Replace("\"", "\"\"").Replace("\r", " ").Replace("\n", " ") + "\"";
        }

        // ---------------------------------------------------------------- checklists + settings
        private async Task<OpsHandoverChecklistVm> ChecklistVmAsync(int? propertyId)
        {
            var vm = new OpsHandoverChecklistVm { Settings = ShiftHandoverService.Load(_config) };
            vm.Properties = await _db.Properties.Where(s => s.OrganizationId == OrgId).OrderBy(s => s.Name).ToListAsync();
            vm.PropertyCounts = await _db.PropertyHandoverItems.Where(i => i.OrganizationId == OrgId && i.PropertyId != null && i.IsActive)
                .GroupBy(i => i.PropertyId!.Value).Select(g => new { g.Key, C = g.Count() }).ToDictionaryAsync(x => x.Key, x => x.C);
            var def = await ShiftHandoverService.OrgDefaultItemsAsync(_db, OrgId);
            vm.DefaultText = def.Count > 0 ? ShiftHandoverService.ItemsText(def) : string.Join("\n", ShiftHandoverService.BuiltInItems);
            if (propertyId is int sid)
            {
                vm.Property = vm.Properties.FirstOrDefault(s => s.Id == sid);
                var own = await ShiftHandoverService.PropertyItemsAsync(_db, OrgId, sid);
                vm.UsingDefault = own.Count == 0;
                vm.ItemsText = ShiftHandoverService.ItemsText(own);
            }
            else vm.ItemsText = vm.DefaultText;
            return vm;
        }

        [HttpGet("Handovers/Settings")]
        public async Task<IActionResult> Settings()
        {
            ViewBag.OpsNav = "settings";
            return View(await ChecklistVmAsync(null));
        }

        [HttpPost("Handovers/Settings")]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> SaveSettings(string? itemsText)
        {
            var n = await ShiftHandoverService.SaveItemsAsync(_db, OrgId, null, itemsText);
            TempData["Success"] = $"Default handover checklist saved ({(n == 0 ? "built-in list" : n + " items")}).";
            return Redirect("/Ops/Handovers/Settings");
        }

        /// <summary>NAN-21: per-property leave rule and uncovered-alert time for supervisor-held handovers.</summary>
        [HttpPost("Handovers/Rules")]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> SaveRules(int propertyId, string? leaveMode, int uncoveredAlertMinutes)
        {
            var p = await _db.Properties.FirstOrDefaultAsync(s => s.Id == propertyId && s.OrganizationId == OrgId);
            if (p == null) return NotFound();
            if (uncoveredAlertMinutes < 5 || uncoveredAlertMinutes > 1440)
            {
                TempData["Error"] = "The uncovered alert time must be between 5 and 1440 minutes.";
                return Redirect("/Ops/Handovers/Settings#rules");
            }
            var oldMode = p.LeaveMode; var oldMins = p.UncoveredAlertMinutes;
            p.LeaveMode = ShiftHandoverService.NormalizeLeaveMode(leaveMode);
            p.UncoveredAlertMinutes = uncoveredAlertMinutes;
            _db.AuditLogs.Add(new AuditLog { Actor = EmergencyExitService.Trunc(User.Identity?.Name ?? "unknown", 256), Category = "Handover", Action = "Handover Rules Changed",
                Detail = EmergencyExitService.Trunc($"{p.Name}: leave mode {oldMode} -> {p.LeaveMode}; uncovered alert {oldMins} -> {p.UncoveredAlertMinutes} min.", 1000),
                Status = "Success", Timestamp = DateTime.UtcNow, OrganizationId = OrgId, PropertyId = p.Id });
            await _db.SaveChangesAsync();
            TempData["Success"] = $"{p.Name}: {(p.LeaveMode == ShiftHandoverService.LeaveAutomatic ? "automatic leave" : "leave after a supervisor acknowledges")}, uncovered alert after {p.UncoveredAlertMinutes} min.";
            return Redirect("/Ops/Handovers/Settings#rules");
        }

        [HttpGet("Properties/{propertyId:int}/Handover")]
        public async Task<IActionResult> PropertyChecklist(int propertyId)
        {
            var vm = await ChecklistVmAsync(propertyId);
            if (vm.Property == null) return NotFound();
            ViewBag.OpsNav = "properties";
            return View(vm);
        }

        [HttpPost("Properties/{propertyId:int}/Handover")]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> SavePropertyChecklist(int propertyId, string? itemsText)
        {
            var property = await _db.Properties.FirstOrDefaultAsync(s => s.Id == propertyId && s.OrganizationId == OrgId);
            if (property == null) return NotFound();
            var n = await ShiftHandoverService.SaveItemsAsync(_db, OrgId, propertyId, itemsText);
            TempData["Success"] = n == 0 ? $"{property.Name} now uses the company default checklist." : $"{property.Name} handover checklist saved ({n} items).";
            return Redirect($"/Ops/Properties/{propertyId}/Handover");
        }
    }
}
