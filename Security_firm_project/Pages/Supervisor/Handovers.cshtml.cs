using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;
using Security_firm_project.Data;
using Security_firm_project.Models;
using Security_firm_project.Services;

namespace Security_firm_project.Pages.Supervisor
{
    /// <summary>Handovers in scope, with tasks and incident acknowledgements. Sign-off posts to the existing handover handler.</summary>
    [Authorize(Roles = "Supervisor,Admin")]
    public class HandoversModel : PageModel
    {
        private readonly Security_firm_projectContext _db;
        public HandoversModel(Security_firm_projectContext db) => _db = db;

        public List<ShiftHandover> Rows { get; set; } = new();
        public Dictionary<int, HandoverPendingWork> Work { get; set; } = new();
        public bool CanSignOff => ShiftHandoverService.CanSignOff(User);
        [TempData] public string? StatusMessage { get; set; }
        public int PendingCount { get; set; }
        public int OverdueCount { get; set; }
        public int AcceptedTodayCount { get; set; }
        public int IssuesCount { get; set; }
        public int OverdueMinutes { get; set; } = 10;
        /// <summary>Open handovers whose incoming guard already checked out without accepting ("Relief left").</summary>
        public HashSet<int> ReliefLeftIds { get; set; } = new();
        public int ReliefLeftCount => ReliefLeftIds.Count;

        /// <summary>Handover still waiting on a guard (hand over, accept or no relief) and not approved by staff.</summary>
        public static bool IsOpen(ShiftHandover h) =>
            h.TakenOverAt == null && h.OverriddenAt == null
            && (h.Status == ShiftHandoverService.Pending || h.Status == ShiftHandoverService.Submitted || h.Status == ShiftHandoverService.NoRelief
                || ShiftHandoverService.IsHeldStatus(h.Status));

        /// <summary>NAN-21: type filter (all / GuardToGuard / ViaSupervisor).</summary>
        [BindProperty(SupportsGet = true)] public string? Type { get; set; }
        /// <summary>NAN-21: acknowledge / substitute panels for open supervisor-held handovers.</summary>
        public Dictionary<int, ShiftHandoverService.ViaPanelVm> Via { get; set; } = new();
        /// <summary>NAN-21: per-property leave rules the caller may edit (linked property supervisors; admins = every property).</summary>
        public List<Property> RuleProperties { get; set; } = new();

        private async Task<List<Property>> EditablePropertiesAsync()
        {
            var orgId = ShiftResolver.OrgIdOf(User);
            if (User.IsInRole("Admin")) return await _db.Properties.Where(p => p.OrganizationId == orgId).OrderBy(p => p.Name).ToListAsync();
            var sup = await SupervisorScope.FindAsync(_db, User.Identity?.Name);
            if (sup == null) return new();
            var ids = await PropertySupervisorLinks.PropertyIdsAsync(_db, sup.Id);
            var linked = await _db.Properties.Where(p => ids.Contains(p.Id) || p.SupervisorUserId == sup.Id).OrderBy(p => p.Name).ToListAsync();
            // NAN-26/27: only properties visible in the "Viewing" switcher. A chosen property this supervisor only covers through a zone
            // (not linked) gives an empty list, never the other linked properties.
            var visible = await SupervisorScope.VisiblePropertyIdsAsync(_db, User);
            return visible == null ? linked : linked.Where(p => visible.Contains(p.Id)).ToList();
        }

        /// <summary>NAN-21: save a property's LeaveMode and UncoveredAlertMinutes (linked supervisors and admins).</summary>
        public async Task<IActionResult> OnPostRulesAsync(int propertyId, string? leaveMode, int uncoveredAlertMinutes)
        {
            var p = (await EditablePropertiesAsync()).FirstOrDefault(x => x.Id == propertyId);
            if (p == null) { StatusMessage = "You can only change the rules of properties you supervise."; return RedirectToPage(new { Type }); }
            if (uncoveredAlertMinutes < 5 || uncoveredAlertMinutes > 1440) { StatusMessage = "The alert time must be between 5 and 1440 minutes."; return RedirectToPage(new { Type }); }
            var oldMode = p.LeaveMode; var oldMins = p.UncoveredAlertMinutes;
            p.LeaveMode = ShiftHandoverService.NormalizeLeaveMode(leaveMode);
            p.UncoveredAlertMinutes = uncoveredAlertMinutes;
            _db.AuditLogs.Add(new AuditLog { Actor = EmergencyExitService.Trunc(User.Identity?.Name ?? "unknown", 256), Category = "Handover", Action = "Handover Rules Changed",
                Detail = EmergencyExitService.Trunc($"{p.Name}: leave mode {oldMode} -> {p.LeaveMode}; uncovered alert {oldMins} -> {p.UncoveredAlertMinutes} min.", 1000),
                Status = "Success", Timestamp = DateTime.UtcNow, OrganizationId = p.OrganizationId > 0 ? p.OrganizationId : null, PropertyId = p.Id });
            await _db.SaveChangesAsync();
            StatusMessage = $"Saved handover rules for {p.Name}: {(p.LeaveMode == ShiftHandoverService.LeaveAutomatic ? "automatic leave" : "leave after a supervisor acknowledges")}, alert after {p.UncoveredAlertMinutes} min uncovered.";
            return RedirectToPage(new { Type });
        }

        public async Task OnGetAsync([FromServices] IConfiguration config)
        {
            OverdueMinutes = ShiftHandoverService.Load(config).PendingReminderMinutes;
            var q = await ShiftHandoverService.VisibleAsync(_db, User);
            var since = KenyaTime.Today().AddDays(-14);
            if (Type == ShiftHandoverService.TypeViaSupervisor) q = q.Where(h => h.HandoverType == ShiftHandoverService.TypeViaSupervisor);
            else if (Type == ShiftHandoverService.TypeGuardToGuard) q = q.Where(h => h.HandoverType != ShiftHandoverService.TypeViaSupervisor);
            Rows = await q.Where(h => h.ShiftDate >= since)
                .OrderBy(h => h.ReviewedAt.HasValue).ThenByDescending(h => h.ShiftEndUtc).Take(40).ToListAsync();
            // Relief left: the incoming guard checked out (e.g. before accepting) while the handover is still open.
            var incIds = Rows.Where(h => IsOpen(h) && h.IncomingAttendanceId != null).Select(h => h.IncomingAttendanceId!.Value).Distinct().ToList();
            var leftAtt = incIds.Count == 0 ? new HashSet<int>() : (await _db.Attendance.AsNoTracking()
                .Where(a => incIds.Contains(a.Id) && a.CheckOutTimestamp != null).Select(a => a.Id).ToListAsync()).ToHashSet();
            ReliefLeftIds = Rows.Where(h => IsOpen(h) && h.IncomingAttendanceId != null && leftAtt.Contains(h.IncomingAttendanceId.Value)).Select(h => h.Id).ToHashSet();
            Rows = Rows.OrderByDescending(h => ReliefLeftIds.Contains(h.Id)).ToList();   // stable: relief-left first, rest keep their order
            Work = await SupervisorPortal.HandoverWorkAsync(_db, Rows.Select(h => h.Id));
            Rows = Rows.OrderByDescending(h => ShiftHandoverService.IsVia(h) && h.HeldAt == null && IsOpen(h)).ToList();   // unacknowledged supervisor-held first
            foreach (var h in Rows.Where(h => ShiftHandoverService.IsVia(h) && IsOpen(h)))
                Via[h.Id] = new ShiftHandoverService.ViaPanelVm { H = h, Compact = true, ReturnUrl = "/Supervisor/Handovers",
                    CanAct = CanSignOff && await ShiftHandoverService.CanHandleAsync(_db, User, h) == null,
                    Options = CanSignOff ? await ShiftHandoverService.SubstituteOptionsAsync(_db, User, h) : new() };
            RuleProperties = await EditablePropertiesAsync();

            var now = DateTime.UtcNow;
            var todayStart = PatrolService.FromEat(PatrolService.ToEat(now).Date);
            PendingCount = Rows.Count(IsOpen);
            OverdueCount = Rows.Count(h => IsOpen(h) && (h.Status == ShiftHandoverService.NoRelief || ReliefLeftIds.Contains(h.Id)
                || (h.SubmittedAt ?? h.IncomingCheckedInAt ?? h.CreatedAt) <= now.AddMinutes(-OverdueMinutes)));
            AcceptedTodayCount = Rows.Count(h => h.TakenOverAt != null && h.TakenOverAt >= todayStart);
            IssuesCount = Rows.Count(h => h.CreatedAt >= todayStart && ShiftHandoverService.HasIssues(h));
        }
    }
}
