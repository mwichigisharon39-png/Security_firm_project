using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Security_firm_project.Data;
using Security_firm_project.Models;
using Security_firm_project.Services;

namespace Security_firm_project.ViewComponents
{
    /// <summary>Guard home: "Hand over" banner near shift end, handover status, and the incoming guard's takeover card.</summary>
    public class GuardHandoverViewComponent : ViewComponent
    {
        private readonly Security_firm_projectContext _db;
        private readonly IConfiguration _config;
        public GuardHandoverViewComponent(Security_firm_projectContext db, IConfiguration config) { _db = db; _config = config; }

        public async Task<IViewComponentResult> InvokeAsync()
        {
            if (!User.IsInRole("Guard")) return Content("");
            try
            {
                var cx = await ShiftHandoverService.GuardContextAsync(_db, _config, User.Identity?.Name);
                // NAN-21: a substitute picked by a supervisor sees the assignment before checking in.
                if (cx?.Guard != null)
                {
                    var gid = cx.Guard.Id;
                    var since = DateTime.UtcNow.AddHours(-36);
                    ViewData["SubstituteFor"] = await _db.ShiftHandovers.Include(h => h.Property)
                        .Where(h => h.SubstituteGuardUserId == gid && h.IncomingAttendanceId == null && h.TakenOverAt == null && h.OverriddenAt == null
                            && h.ShiftEndUtc >= since && (h.Status == ShiftHandoverService.AwaitingSupervisor || h.Status == ShiftHandoverService.HeldBySupervisor))
                        .OrderByDescending(h => h.SubstituteAssignedAt).FirstOrDefaultAsync();
                }
                if (cx?.Open == null && ViewData["SubstituteFor"] == null) return Content("");
                return View(cx);
            }
            catch { return Content(""); }
        }
    }

    /// <summary>Supervisor dashboard: handovers to review / sign off in the supervisor's scope, plus open no-relief alerts.</summary>
    public class HandoverReviewViewComponent : ViewComponent
    {
        private readonly Security_firm_projectContext _db;
        public HandoverReviewViewComponent(Security_firm_projectContext db) { _db = db; }

        public sealed class Vm
        {
            public List<ShiftHandover> ToReview { get; set; } = new();
            public List<ShiftHandover> NoRelief { get; set; } = new();
            public List<ShiftHandover> Waiting { get; set; } = new();
            public Dictionary<int, string> CoverUrls { get; set; } = new();
            public Dictionary<int, HandoverPendingWork> Work { get; set; } = new();
        }

        public async Task<IViewComponentResult> InvokeAsync()
        {
            try
            {
                var q = await ShiftHandoverService.VisibleAsync(_db, HttpContext.User);
                var since = DateTime.UtcNow.AddDays(-7);
                var vm = new Vm
                {
                    ToReview = await q.Where(h => h.ReviewedAt == null && h.Status != ShiftHandoverService.Submitted
                            && h.Status != ShiftHandoverService.AwaitingSupervisor && h.Status != ShiftHandoverService.HeldBySupervisor && h.ShiftEndUtc >= since)
                        .OrderByDescending(h => h.Status == ShiftHandoverService.AcceptedWithIssues).ThenByDescending(h => h.ShiftEndUtc).Take(10).ToListAsync(),
                    NoRelief = await q.Where(h => h.Status == ShiftHandoverService.NoRelief).OrderBy(h => h.ShiftEndUtc).Take(10).ToListAsync(),
                    Waiting = await q.Where(h => (h.Status == ShiftHandoverService.Submitted || h.Status == ShiftHandoverService.AwaitingSupervisor || h.Status == ShiftHandoverService.HeldBySupervisor) && h.ShiftEndUtc >= since).OrderBy(h => h.ShiftEndUtc).Take(10).ToListAsync()
                };
                foreach (var h in vm.NoRelief)
                {
                    var (d, n) = await ShiftHandoverService.NextShiftAsync(_db, h.OrganizationId, h);
                    vm.CoverUrls[h.Id] = $"/Roster?propertyId={h.PropertyId}&shiftName={Uri.EscapeDataString(n)}&date={d:yyyy-MM-dd}";
                }
                vm.Work = await SupervisorPortal.HandoverWorkAsync(_db, vm.ToReview.Select(h => h.Id).Concat(vm.NoRelief.Select(h => h.Id)));
                return View(vm);
            }
            catch { return Content(""); }
        }
    }

    /// <summary>Ops Home / admin dashboard card: today's handovers (pending sign-off, with issues, no relief, extra time).</summary>
    public class HandoverOpsCardViewComponent : ViewComponent
    {
        private readonly Security_firm_projectContext _db;
        private readonly IConfiguration _config;
        public HandoverOpsCardViewComponent(Security_firm_projectContext db, IConfiguration config) { _db = db; _config = config; }

        public sealed class Vm
        {
            public ShiftHandoverService.Stats Today { get; set; } = new();
            public int PendingReviewAll { get; set; }
            public List<ShiftHandover> NoReliefOpen { get; set; } = new();
            public string BaseUrl { get; set; } = "/Ops/Handovers";
            public bool Ops { get; set; }
        }

        public async Task<IViewComponentResult> InvokeAsync(bool ops = true)
        {
            try
            {
                var q = await ShiftHandoverService.VisibleAsync(_db, HttpContext.User);
                var today = KenyaTime.Today();
                var rows = await q.Where(h => h.ShiftDate == today || (h.ShiftDate == today.AddDays(-1) && h.ShiftEndUtc >= DateTime.UtcNow.AddHours(-12))).ToListAsync();
                var since = DateTime.UtcNow.AddDays(-7);
                return View(new Vm
                {
                    Today = ShiftHandoverService.StatsOf(rows, ShiftHandoverService.Load(_config)),
                    PendingReviewAll = await q.CountAsync(h => h.ReviewedAt == null && h.Status != ShiftHandoverService.Submitted
                        && h.Status != ShiftHandoverService.AwaitingSupervisor && h.Status != ShiftHandoverService.HeldBySupervisor && h.ShiftEndUtc >= since),
                    NoReliefOpen = await q.Where(h => h.Status == ShiftHandoverService.NoRelief).OrderBy(h => h.ShiftEndUtc).Take(5).ToListAsync(),
                    BaseUrl = ops ? "/Ops/Handovers" : "/Handovers",
                    Ops = ops
                });
            }
            catch { return Content(""); }
        }
    }

    /// <summary>Property / client dashboard: read-only latest handover per property.</summary>
    public class HandoverPropertySummaryViewComponent : ViewComponent
    {
        private readonly Security_firm_projectContext _db;
        public HandoverPropertySummaryViewComponent(Security_firm_projectContext db) { _db = db; }

        public sealed record Row(Property Property, ShiftHandover? Last, int Today, int IssuesToday, int NoReliefToday);

        public async Task<IViewComponentResult> InvokeAsync(List<int> propertyIds)
        {
            try
            {
                propertyIds ??= new();
                if (propertyIds.Count == 0) return Content("");
                var properties = await _db.Properties.Where(s => propertyIds.Contains(s.Id)).OrderBy(s => s.Name).ToListAsync();
                var since = DateTime.UtcNow.AddDays(-2);
                var today = KenyaTime.Today();
                var hs = await _db.ShiftHandovers.Where(h => propertyIds.Contains(h.PropertyId) && h.ShiftEndUtc >= since).ToListAsync();
                var rows = properties.Select(s =>
                {
                    var mine = hs.Where(h => h.PropertyId == s.Id).ToList();
                    var t = mine.Where(h => h.ShiftDate == today).ToList();
                    return new Row(s, mine.OrderByDescending(h => h.ShiftEndUtc).FirstOrDefault(), t.Count, t.Count(ShiftHandoverService.HasIssues), t.Count(h => h.NoReliefAt != null));
                }).ToList();
                return View(rows);
            }
            catch { return Content(""); }
        }
    }
}
