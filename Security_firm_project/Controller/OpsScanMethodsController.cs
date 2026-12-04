using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Security_firm_project.Data;
using Security_firm_project.Models;
using Security_firm_project.Services;

namespace Security_firm_project.Controllers
{
    public sealed class OpsCardRow
    {
        public RfidTag Tag { get; set; } = null!;
        public string? CheckpointName { get; set; }
        public string? PropertyName { get; set; }
        /// <summary>The scan method in force at the checkpoint's property.</summary>
        public string EffectiveMethod { get; set; } = ScanMethods.Qr;
    }

    public sealed class OpsCardsVm
    {
        public List<OpsCardRow> Rows { get; set; } = new();
        public ScanMethods.Flags Flags { get; set; } = ScanMethods.Flags.Default;
        /// <summary>propertyId to the scan method in force there (its own, else the company default).</summary>
        public Dictionary<int, string> PropertyMethod { get; set; } = new();
        public string Status { get; set; } = "active";
        public string? Technology { get; set; }
        public string? Search { get; set; }
        public int ActiveCount { get; set; }
        public int InactiveCount { get; set; }
    }

    /// <summary>
    /// Ops Settings for patrol scan methods: the company's QR / RFID / NFC ticks (at least one stays on) and the
    /// "Register cards and fobs" overview, where Ops sees every card, fob and tag of the company and can switch one off.
    /// Linking happens on each property's Checkpoints page.
    /// </summary>
    [Authorize(Roles = "OpsAdmin")]
    [Route("Ops/Settings")]
    public class OpsScanMethodsController : Controller
    {
        private readonly Security_firm_projectContext _db;
        public OpsScanMethodsController(Security_firm_projectContext db) => _db = db;

        private int OrgId => OpsAccess.OrgId(User);
        private string Actor => OpsAccess.Actor(User);

        public override void OnActionExecuting(Microsoft.AspNetCore.Mvc.Filters.ActionExecutingContext context)
        {
            // Same layout values as the other Ops pages.
            ViewBag.OpsOrgName = OpsAccess.OrgName(User);
            ViewBag.OpsUserName = Actor;
            ViewBag.OpsRole = "Operations Admin";
            ViewBag.OpsNav = "settings";
            base.OnActionExecuting(context);
        }

        [HttpPost("ScanMethods")]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> SetScanMethods(string? defaultScanMethod)
        {
            const string back = "/Ops/Settings#scan-method";
            var org = await _db.Organizations.IgnoreQueryFilters().FirstOrDefaultAsync(o => o.Id == OrgId);
            if (org == null) return NotFound();
            var choice = ScanMethods.CleanChoice(defaultScanMethod);
            if (choice == null)
            {
                TempData["Error"] = "Choose one scan method: QR code, NFC tap or Handheld scanner (RFID).";
                return Redirect(back);
            }
            var before = ScanMethods.CleanChoice(org.DefaultScanMethod) ?? ScanMethods.Qr;
            if (before == choice)
            {
                TempData["Success"] = "No change.";
                return Redirect(back);
            }
            org.DefaultScanMethod = choice;
            AuditTrail.Add(_db, "Administration", "Scan Methods Changed", Actor,
                $"Company default scan method changed from {ScanMethods.ChoiceLabel(before)} to {ScanMethods.ChoiceLabel(choice)} ({org.Name}). Properties with their own setting keep it.", "Success", org.Id, null);
            await _db.SaveChangesAsync();
            TempData["Success"] = $"Saved: guards check checkpoints by {ScanMethods.ChoiceLabel(choice)} unless a property sets its own.";
            return Redirect(back);
        }

        [HttpGet("Cards")]
        public async Task<IActionResult> Cards(string? status = "active", string? technology = null, string? q = null)
        {
            var orgId = OrgId;
            var vm = new OpsCardsVm
            {
                Flags = await ScanMethods.FlagsAsync(_db, orgId),
                Status = status is "inactive" or "all" ? status : "active",
                Technology = ScanMethods.CleanTechnology(technology),
                Search = string.IsNullOrWhiteSpace(q) ? null : q.Trim()
            };
            var all = _db.RfidTags.IgnoreQueryFilters().AsNoTracking().Where(t => t.OrganizationId == orgId);
            vm.ActiveCount = await all.CountAsync(t => t.IsActive);
            vm.InactiveCount = await all.CountAsync(t => !t.IsActive);
            var list = all;
            if (vm.Status == "active") list = list.Where(t => t.IsActive);
            else if (vm.Status == "inactive") list = list.Where(t => !t.IsActive);
            if (vm.Technology != null) list = list.Where(t => t.Technology == vm.Technology);
            if (vm.Search != null)
            {
                var uid = ScanMethods.NormalizeUid(vm.Search);
                list = list.Where(t => (uid.Length > 0 && t.Uid.Contains(uid)) || (t.Label != null && t.Label.Contains(vm.Search))
                    || (t.PatrolCheckpoint != null && t.PatrolCheckpoint.Name.Contains(vm.Search)));
            }
            var tags = await list.OrderByDescending(t => t.IsActive).ThenByDescending(t => t.AddedAt).Take(500).ToListAsync();
            var cpIds = tags.Where(t => t.PatrolCheckpointId != null).Select(t => t.PatrolCheckpointId!.Value).Distinct().ToList();
            var cps = await _db.PatrolCheckpoints.IgnoreQueryFilters().AsNoTracking().Where(c => c.OrganizationId == orgId && cpIds.Contains(c.Id))
                .Select(c => new { c.Id, c.Name, c.PropertyId }).ToDictionaryAsync(c => c.Id);
            var propIds = tags.Where(t => t.PropertyId != null).Select(t => t.PropertyId!.Value).Concat(cps.Values.Select(c => c.PropertyId)).Distinct().ToList();
            var props = await _db.Properties.IgnoreQueryFilters().AsNoTracking().Where(p => p.OrganizationId == orgId && propIds.Contains(p.Id))
                .ToDictionaryAsync(p => p.Id, p => p.Name);
            var own = await _db.Properties.IgnoreQueryFilters().AsNoTracking().Where(p => p.OrganizationId == orgId && propIds.Contains(p.Id))
                .ToDictionaryAsync(p => p.Id, p => p.ScanMethod);
            foreach (var pid in propIds) vm.PropertyMethod[pid] = ScanMethods.CleanChoice(own.GetValueOrDefault(pid)) ?? vm.Flags.Method;
            foreach (var t in tags)
            {
                var cp = t.PatrolCheckpointId is int id && cps.TryGetValue(id, out var c) ? c : null;
                var pid = cp?.PropertyId ?? t.PropertyId;
                vm.Rows.Add(new OpsCardRow { Tag = t, CheckpointName = cp?.Name, PropertyName = pid is int p && props.TryGetValue(p, out var pn) ? pn : null,
                    EffectiveMethod = pid is int pp && vm.PropertyMethod.TryGetValue(pp, out var em) ? em : vm.Flags.Method });
            }
            ViewData["Title"] = "Register cards and fobs";
            return View("~/Views/OpsScanMethods/Cards.cshtml", vm);
        }

        /// <summary>Switch a card / fob / tag off (lost, damaged, not used). It stops working on patrol at once; the row stays for history.</summary>
        [HttpPost("Cards/{id:int}/Deactivate")]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Deactivate(int id, string? reason, string? returnUrl = null)
        {
            var back = !string.IsNullOrEmpty(returnUrl) && Url.IsLocalUrl(returnUrl) ? returnUrl : "/Ops/Settings/Cards";
            var tag = await _db.RfidTags.IgnoreQueryFilters().FirstOrDefaultAsync(t => t.Id == id && t.OrganizationId == OrgId);
            if (tag == null || !tag.IsActive)
            {
                TempData["Error"] = "That card or fob is not active.";
                return LocalRedirect(back);
            }
            var why = reason?.Trim() switch { "Lost" => "Lost", "Damaged" => "Damaged", "Not used" => "Not used", _ => "Deactivated by Ops" };
            var cpName = tag.PatrolCheckpointId is int cid
                ? await _db.PatrolCheckpoints.IgnoreQueryFilters().AsNoTracking().Where(c => c.Id == cid).Select(c => c.Name).FirstOrDefaultAsync()
                : null;
            ScanMethods.Deactivate(tag, Actor, why);
            AuditTrail.Add(_db, "Administration", "Card Or Fob Deactivated", Actor,
                $"{ScanMethods.Describe(tag)}{(cpName != null ? $" on checkpoint '{cpName}'" : "")} switched off ({why.ToLowerInvariant()}).", "Success", OrgId, tag.PropertyId);
            await _db.SaveChangesAsync();
            TempData["Success"] = $"{ScanMethods.Describe(tag)} switched off. It no longer works on patrol.";
            return LocalRedirect(back);
        }
    }
}
