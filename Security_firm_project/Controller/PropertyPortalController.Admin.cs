using System.Globalization;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Security_firm_project.Models;
using Security_firm_project.Services;

namespace Security_firm_project.Controllers
{
    // ---- view models for the property admin dashboard -------------------------------------------------------

    public sealed class PaGuardRow
    {
        public User User { get; set; } = null!;
        public string Id { get; set; } = "";
        public string? HomeProperty { get; set; }
        public bool OnDuty { get; set; }
        public string? OnDutyProperty { get; set; }
        public DateTime? LastCheckIn { get; set; }
        public int RosteredThisWeek { get; set; }
    }

    public sealed class PaSupervisorRow
    {
        public User User { get; set; } = null!;
        public List<string> Properties { get; set; } = new();
        public SupervisorVisit? LastVisit { get; set; }
    }

    public sealed class PaPropertyNow
    {
        public Property Property { get; set; } = null!;
        public string Shift { get; set; } = "";
        public List<string> OnDuty { get; set; } = new();
        public int Required { get; set; }
        public string? Supervisor { get; set; }
    }

    public sealed class PaDayRow
    {
        public DateTime Day { get; set; }
        public int CheckIns { get; set; }
        public int Late { get; set; }
        public int RoundsDone { get; set; }
        public int RoundsMissed { get; set; }
        public int Handovers { get; set; }
        public int Incidents { get; set; }
    }

    public sealed class PaAttendanceRow
    {
        public string Guard { get; set; } = "";
        public string Properties { get; set; } = "";
        public int Shifts { get; set; }
        public int OnTime { get; set; }
        public int Late { get; set; }
        public int OutsideGeofence { get; set; }
        public int ClosedByAdmin { get; set; }
        public TimeSpan Worked { get; set; }
    }

    public sealed class PaLogRow
    {
        public Attendance A { get; set; } = null!;
        public int? LateMinutes { get; set; }
        /// <summary>True when this check-in is the outgoing attendance of a submitted shift handover.</summary>
        public bool HandoverSubmitted { get; set; }
        /// <summary>True when this check-in is the incoming side of a handover not yet accepted or approved (sign-out needs a reason).</summary>
        public bool IncomingUnaccepted { get; set; }
    }

    public sealed class PaInspectionRow
    {
        public SupervisorVisit Visit { get; set; } = null!;
        public int Passed { get; set; }
        public int Checked { get; set; }
        public bool HasChecklist { get; set; }
    }

    public sealed class PaAttention
    {
        public string Kind { get; set; } = "";
        public string Badge { get; set; } = "open";
        public string Text { get; set; } = "";
    }

    public sealed class PaNotice
    {
        public string Title { get; set; } = "";
        public string Text { get; set; } = "";
    }

    public sealed class PropertyAdminVm
    {
        public Property Property { get; set; } = null!;
        public List<Property> Properties { get; set; } = new();
        public string Base { get; set; } = "";
        public string? Ok { get; set; }
        public string? Err { get; set; }
        public string UserName { get; set; } = "";

        // Overview
        public int OnDutyNow { get; set; }
        public int OnDutyGuards { get; set; }
        public int ScheduledToday { get; set; }
        public int PostCount { get; set; }
        public int OpenIncidentEntries { get; set; }
        public int RoundsTotalToday { get; set; }
        public int RoundsDoneShown { get; set; }
        public List<SecurityPost> Posts { get; set; } = new();
        /// <summary>checkpointId to the security post linked to it (checkpoint that is also a post).</summary>
        public Dictionary<int, SecurityPost> CheckpointPosts { get; set; } = new();
        /// <summary>postId to the guard ids stationed at it.</summary>
        public Dictionary<int, List<int>> PostGuardIds { get; set; } = new();
        /// <summary>Per post: its day guards and night guards (post id to lists).</summary>
        public Dictionary<int, PatrolAllocation.ShiftGuards> PostGuardShifts { get; set; } = new();
        /// <summary>routeId to the guard ids allocated to it (several guards per route; none = any guard on duty).</summary>
        public Dictionary<int, List<int>> RouteGuardIds { get; set; } = new();
        /// <summary>Recent patrol rounds at the property (newest first), for the Patrol routes status card.</summary>
        public List<PatrolRound> RecentRounds { get; set; } = new();
        public List<PatrolRound> RoundsTodayList { get; set; } = new();
        public List<PaNotice> Critical { get; set; } = new();
        public DigitalOB? LatestIncident { get; set; }
        public DigitalOB? LatestComplaint { get; set; }
        public DigitalOB? LatestOccurrence { get; set; }
        public ClientComplaints? LatestClientComplaint { get; set; }
        public int CheckInsToday { get; set; }
        public int GuardsTied { get; set; }
        public int Late7 { get; set; }
        public int RoundsDoneToday { get; set; }
        public int RoundsMissedToday { get; set; }
        public int OpenIncidents { get; set; }
        public int HandoversToday { get; set; }
        public int HandoverIssuesToday { get; set; }
        public PaInspectionRow? LastInspection { get; set; }
        public List<PaPropertyNow> PropertiesNow { get; set; } = new();
        public List<PaAttention> Attention { get; set; } = new();
        public List<PaDayRow> Last7 { get; set; } = new();

        // Users
        public List<PaGuardRow> Guards { get; set; } = new();
        public List<PaSupervisorRow> Supervisors { get; set; } = new();
        public PaGuardRow? Guard { get; set; }
        /// <summary>NAN-43: off days &amp; leave for the guard detail page.</summary>
        public GuardTimeOffService.Vm? OffDays { get; set; }
        public List<Attendance> GuardAttendance { get; set; } = new();
        public List<ShiftAssignment> GuardRoster { get; set; } = new();
        public List<PatrolRound> GuardRounds { get; set; } = new();
        public List<DigitalOB> GuardIncidents { get; set; } = new();

        // Shifts
        public List<ShiftDefinition> PropertyShifts { get; set; } = new();
        public List<ShiftResolver.ShiftSlotOption> CompanyShifts { get; set; } = new();
        public Dictionary<int, int> RoutesUsingShift { get; set; } = new();
        public DateTime WeekStart { get; set; }
        public List<DateTime> Days { get; set; } = new();
        public Dictionary<DateTime, List<ShiftRoster.SlotInfo>> SlotsByDay { get; set; } = new();
        public List<ShiftAssignment> Assignments { get; set; } = new();
        public List<User> TiedGuards { get; set; } = new();
        public List<ShiftHandover> Handovers { get; set; } = new();

        // Security operations
        public DateTime From { get; set; }
        public DateTime To { get; set; }
        public int? PropertyId { get; set; }
        public List<PaAttendanceRow> AttendanceRows { get; set; } = new();
        public List<PaLogRow> Log { get; set; } = new();
        public int ShiftsWorked { get; set; }
        public int LateCount { get; set; }
        public int OutsideCount { get; set; }
        public int AdminClosedCount { get; set; }
        public List<PropertyInspectionItem> Items { get; set; } = new();
        public List<PaInspectionRow> Inspections { get; set; } = new();
        public SupervisorVisit? Visit { get; set; }
        public List<PropertyPortalController.ChecklistAnswer> Answers { get; set; } = new();
        public List<string> GuardOptions { get; set; } = new();
        public string? DefaultGuard { get; set; }

        // Security management
        public List<PatrolCheckpoint> Checkpoints { get; set; } = new();
        public List<PatrolRoute> Routes { get; set; } = new();
        /// <summary>checkpointId to the routes it is on (route, stop, shift, guard count); every checkpoint has an entry.</summary>
        public Dictionary<int, List<PatrolPostLinks.RouteChip>> CheckpointRoutes { get; set; } = new();
        /// <summary>checkpointId to its QR image (data URI) for the Checkpoints page.</summary>
        public Dictionary<int, string> CheckpointQr { get; set; } = new();
        /// <summary>checkpointId to its active cards / fobs / tags (chips with remove on the Checkpoints page).</summary>
        public Dictionary<int, List<RfidTag>> CheckpointTags { get; set; } = new();
        /// <summary>The company's scan methods (QR / RFID / NFC ticks from Ops Settings).</summary>
        public ScanMethods.Flags ScanMethodFlags { get; set; } = Security_firm_project.Services.ScanMethods.Flags.Default;
        /// <summary>The viewed property's own scan method ("QR", "NFC", "RFID"), or null when it follows the company default.</summary>
        public string? PropertyScanMethod { get; set; }
        /// <summary>The company default scan method.</summary>
        public string CompanyScanMethod { get; set; } = "QR";
        public Dictionary<int, string> GuardNames { get; set; } = new();
        public Dictionary<int, DateTime?> NextRound { get; set; } = new();
        public Dictionary<int, (int Done, int Missed)> RoundsToday { get; set; } = new();
        public List<(PatrolCheckpoint Cp, string Qr)> QrItems { get; set; } = new();
    }

    /// <summary>
    /// Property admin dashboard on the property portal (/nanosec/{company}/{property}/...): Overview, Property info, Property users, Shifts,
    /// Security operations and Security management. Only a signed-in admin of THIS property gets in; the owner
    /// (Client) keeps the read-only client dashboard. Every property, guard, route, checkpoint, roster row, shift and
    /// inspection id posted here is checked to belong to this property.
    /// </summary>
    public partial class PropertyPortalController
    {
        public sealed class ChecklistAnswer
        {
            public int? ItemId { get; set; }
            public string Item { get; set; } = "";
            public string Result { get; set; } = "NA";
            public string? Note { get; set; }
        }

        public static List<ChecklistAnswer> ParseChecklist(string? json)
        {
            if (string.IsNullOrWhiteSpace(json)) return new();
            try { return JsonSerializer.Deserialize<List<ChecklistAnswer>>(json) ?? new(); } catch { return new(); }
        }

        public static readonly string[] DefaultInspectionItems = { "Guard in uniform", "ID badge visible", "Post clean", "OB book updated", "Radio working" };

        public static TimeSpan? Worked(Attendance a) =>
            a.CheckOutTimestamp is DateTime o && o > a.Timestamp ? o - a.Timestamp : null;

        private sealed record PaCtx(Property P, User U, List<Property> Properties)
        {
            public List<int> PropertyIds => Properties.Select(s => s.Id).ToList();
            public int OrgId => P.OrganizationId;
            public string Base => PropertyPortal.Url(P);
        }

        private IConfiguration? PaConfig => HttpContext.RequestServices.GetService(typeof(IConfiguration)) as IConfiguration;

        /// <summary>Signed-in admin of this property plus its properties and layout data; otherwise the redirect / 404.</summary>
        private async Task<(PaCtx? C, IActionResult? Fail)> PaAsync(string slug, string nav, string title)
        {
            var (s, fail) = await SessionAsync(slug);
            if (s == null) return (null, fail);
            // The owner (Client) keeps the read-only client dashboard; these sections are for property admins.
            if (s.Role != PropertyPortal.RoleAdmin) return (null, Redirect(PropertyPortal.DashboardUrl(s.Property)));
            var p = s.Property;
            var properties = await _db.Properties.AsNoTracking().Include(x => x.Zone)
                .Where(x => x.Id == p.Id && x.OrganizationId == p.OrganizationId)
                .OrderBy(x => x.Name).ToListAsync();
            Brand(p);
            ViewData["Title"] = title;
            ViewData["PortalNav"] = nav;
            ViewData["PaBellUserId"] = s.User.Id;
            return (new PaCtx(p, s.User, properties), null);
        }

        private PropertyAdminVm Vm(PaCtx c) => new()
        {
            Property = c.P, Properties = c.Properties, Base = c.Base,
            Ok = TempData["PaOk"] as string, Err = TempData["PaErr"] as string
        };

        private IActionResult PaBack(PaCtx c, string path, string? ok = null, string? err = null)
        {
            if (ok != null) TempData["PaOk"] = ok;
            if (err != null) TempData["PaErr"] = err;
            return Redirect(c.Base + path);
        }

        private void PaAudit(PaCtx c, string action, string detail) =>
            AuditTrail.Add(_db, "Property portal", action, DisplayName(c.U), $"{c.P.Name}: {detail}", "Success", c.OrgId, c.P.Id);

        /// <summary>
        /// Guards allocated to this property. Same rule as <see cref="PatrolAllocation.TiedGuardsAsync"/>:
        /// home property (<see cref="User.AssignedPropertyId"/>) or a roster row (<see cref="ShiftAssignment"/>) on it.
        /// A guard with neither is unallocated and is not shown on this portal.
        /// </summary>
        private async Task<List<User>> TiedGuardsAsync(PaCtx c)
        {
            var ids = c.PropertyIds;
            if (ids.Count == 0) return new();
            var rostered = await _db.ShiftAssignments.AsNoTracking().Where(a => ids.Contains(a.PropertyId) && a.OrganizationId == c.OrgId)
                .Select(a => a.GuardUserId).Distinct().ToListAsync();
            return await _db.Users.AsNoTracking()
                .Where(u => u.Role == "Guard" && u.OrganizationId == c.OrgId
                    && ((u.AssignedPropertyId != null && ids.Contains(u.AssignedPropertyId.Value)) || rostered.Contains(u.Id)))
                .OrderBy(u => u.Username).ToListAsync();
        }

        /// <summary>Check-in ids (username, email, canonical id) for guards allocated to this property.</summary>
        private static HashSet<string> AllocatedKeys(IEnumerable<User> guards)
        {
            var keys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var g in guards)
                foreach (var k in EmergencyExitService.GuardKeys(g))
                    if (!string.IsNullOrWhiteSpace(k)) keys.Add(k);
            return keys;
        }

        private static bool IsAllocatedGuard(HashSet<string> keys, string? guardId) =>
            !string.IsNullOrWhiteSpace(guardId) && keys.Contains(guardId.Trim());

        private static (DateTime From, DateTime To) EatRange(string? from, string? to, int defaultDays)
        {
            var today = KenyaTime.Today();
            var f = DateTime.TryParseExact(from, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var fd) ? fd.Date : today.AddDays(-(defaultDays - 1));
            var t = DateTime.TryParseExact(to, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var td) ? td.Date : today;
            if (t < f) (f, t) = (t, f);
            if ((t - f).TotalDays > 92) f = t.AddDays(-92);
            return (f, t);
        }

        /// <summary>Minutes late for a check-in against the property's (or company's) shift of that name; null = on time.</summary>
        private Func<Attendance, Task<int?>> LateChecker(PaCtx c)
        {
            var grace = LateCheckIn.GraceMinutes(PaConfig);
            var cache = new Dictionary<DateTime, List<ShiftRoster.SlotInfo>>();
            return async a =>
            {
                var eat = PatrolService.ToEat(a.Timestamp);
                if (!cache.TryGetValue(eat.Date, out var slots))
                    cache[eat.Date] = slots = await ShiftRoster.SlotsForDateAsync(_db, c.OrgId, eat.Date, c.P.Id);
                var s = ShiftRoster.FindSlot(slots, a.Shift);
                if (s == null) return null;
                return LateCheckIn.MinutesLate(new ShiftResolver.ShiftSlotOption(s.Name, s.Start, s.End), eat, grace);
            };
        }

        private static PaInspectionRow InspectionRow(SupervisorVisit v)
        {
            var answers = ParseChecklist(v.ChecklistJson);
            var chk = answers.Where(a => a.Result is "Pass" or "Fail").ToList();
            return new PaInspectionRow { Visit = v, HasChecklist = answers.Count > 0, Checked = chk.Count, Passed = chk.Count(a => a.Result == "Pass") };
        }

        private async Task<List<Attendance>> OpenAttendanceAsync(List<int> propertyIds)
        {
            if (propertyIds.Count == 0) return new();
            var since = DateTime.UtcNow.AddHours(-18);
            return await _db.Attendance.AsNoTracking().Include(a => a.Property)
                .Where(a => a.PropertyId != null && propertyIds.Contains(a.PropertyId.Value) && a.CheckOutTimestamp == null && a.Timestamp >= OnDuty.HardCutUtc() && (a.ExtendedUntilUtc ?? a.PlannedEndUtc ?? a.Timestamp.AddHours(OnDuty.FallbackShiftHours)) >= OnDuty.GraceCutUtc())
                .ToListAsync();
        }

        private static bool IsNightSlot(string name, TimeSpan start) =>
            name.Contains("night", StringComparison.OrdinalIgnoreCase) || start >= new TimeSpan(17, 0, 0) || start < new TimeSpan(4, 0, 0);

        // ===================================================================================== 1. Overview
        [HttpGet("/nanosec/{company}/{slug}/activity")]
        public async Task<IActionResult> ActivityLog(string slug, DateTime? from, DateTime? to, string? q, int page = 1)
        {
            var (c, fail) = await PaAsync(slug, "activity", "Activity log");
            if (c == null) return fail!;
            var vm = await AuditTrail.LoadAsync(_db, false, c.OrgId, c.PropertyIds, "Activity log", c.Base + "/activity", from, to, q, page);
            return View("~/Views/PropertyPortal/Admin/ActivityLog.cshtml", vm);
        }

        [HttpGet("/nanosec/{company}/{slug}/overview")]
        public async Task<IActionResult> PaOverview(string slug)
        {
            var (c, fail) = await PaAsync(slug, "overview", "Overview");
            if (c == null) return fail!;
            var vm = Vm(c);
            vm.UserName = DisplayName(c.U);
            var ids = c.PropertyIds;
            var today = KenyaTime.Today();
            var fromUtc = OpsSupport.TodayUtcStartEat();
            var toUtc = OpsSupport.TodayUtcEndEat();
            var weekFromUtc = PatrolService.FromEat(today.AddDays(-6));

            var tied = await TiedGuardsAsync(c);
            var allocated = AllocatedKeys(tied);
            var open = (await OpenAttendanceAsync(ids)).Where(a => IsAllocatedGuard(allocated, a.GuardId)).ToList();
            vm.OnDutyNow = open.Count;
            vm.GuardsTied = tied.Count;
            if (ids.Count == 0) return View("Admin/Overview", vm);

            var att7 = await _db.Attendance.AsNoTracking().Where(a => a.PropertyId != null && ids.Contains(a.PropertyId.Value) && a.Timestamp >= weekFromUtc && a.Timestamp < toUtc).ToListAsync();
            var late = LateChecker(c);
            var lateIds = new HashSet<int>();
            foreach (var a in att7) if (await late(a) is int) lateIds.Add(a.Id);
            vm.CheckInsToday = att7.Count(a => a.Timestamp >= fromUtc);
            vm.Late7 = lateIds.Count;

            var rounds7 = await _db.PatrolRounds.AsNoTracking().Include(r => r.Property)
                .Where(r => ids.Contains(r.PropertyId) && (r.StartedAt >= weekFromUtc || r.ScheduledFor >= weekFromUtc)).ToListAsync();
            bool IsToday(PatrolRound r) => (r.StartedAt ?? r.ScheduledFor) >= fromUtc;
            bool Done(PatrolRound r) => r.Status is PatrolService.Completed or PatrolService.Late;
            vm.RoundsDoneToday = rounds7.Count(r => IsToday(r) && Done(r));
            vm.RoundsMissedToday = rounds7.Count(r => IsToday(r) && r.Status == PatrolService.Missed);

            var incidents = await _db.DigitalOB.AsNoTracking().Include(d => d.Property)
                .Where(d => ids.Contains(d.PropertyId) && (d.Status != "Resolved" || d.Timestamp >= weekFromUtc)).ToListAsync();
            vm.OpenIncidents = incidents.Count(d => d.Status != "Resolved");

            var weekAgo = today.AddDays(-6);
            var handovers = await _db.ShiftHandovers.AsNoTracking().Where(h => ids.Contains(h.PropertyId) && h.ShiftDate >= weekAgo).ToListAsync();
            vm.HandoversToday = handovers.Count(h => h.ShiftDate == today);
            vm.HandoverIssuesToday = handovers.Count(h => h.ShiftDate == today && ShiftHandoverService.HasIssues(h));

            var lastVisit = await _db.Supervisorvisits.AsNoTracking().Include(v => v.Property).Where(v => v.PropertyId != null && ids.Contains(v.PropertyId.Value))
                .OrderByDescending(v => v.VisitTime).FirstOrDefaultAsync();
            if (lastVisit != null) vm.LastInspection = InspectionRow(lastVisit);

            // NAN-47: every supervisor on each property, all equal.
            var supsByProp = await ZoneCoverage.SupervisorsByPropertyAsync(_db, c.Properties.Select(s => s.Id).ToList());
            foreach (var s in c.Properties)
            {
                var cur = await ShiftResolver.ResolveForOrgAsync(_db, c.OrgId, null, s.Id);
                vm.PropertiesNow.Add(new PaPropertyNow
                {
                    Property = s, Shift = cur.Display,
                    OnDuty = open.Where(a => a.PropertyId == s.Id).Select(a => a.GuardId).Distinct(StringComparer.OrdinalIgnoreCase).ToList(),
                    Required = IsNightSlot(cur.Name, cur.Start) ? s.NightGuardsRequired : s.DayGuardsRequired,
                    Supervisor = supsByProp.TryGetValue(s.Id, out var e) && e.Count > 0 ? string.Join(", ", e.Select(x => ZoneCoverage.Display(x.User))) : null
                });
            }

            if (vm.LastInspection is { HasChecklist: true } li && li.Passed < li.Checked && Security_firm_project.Pages.Supervisor.BulkInspectionModel.BatchOf(li.Visit.Remarks) == null)
            {
                var fails = ParseChecklist(li.Visit.ChecklistJson).Where(a => a.Result == "Fail").Select(a => a.Item);
                vm.Attention.Add(new PaAttention { Kind = "Inspection", Badge = "short", Text = $"{li.Visit.Property?.Name} {PatrolService.Eat(li.Visit.VisitTime)}: failed {string.Join(", ", fails)}" });
            }
            else if (vm.LastInspection != null && Security_firm_project.Pages.Supervisor.BulkInspectionModel.BatchOf(vm.LastInspection.Visit.Remarks) is string batchId)
            {
                // Bulk inspection: one visit per guard shares the batch marker. Report every guard with a failed item, not just the last row saved.
                var marker = Security_firm_project.Pages.Supervisor.BulkInspectionModel.BatchPrefix + batchId + "]";
                var rows = await _db.Supervisorvisits.AsNoTracking().Where(v => v.PropertyId == vm.LastInspection.Visit.PropertyId && v.Remarks.Contains(marker) && !v.IsPropertySatisfactory).ToListAsync();
                if (rows.Count > 0)
                    vm.Attention.Add(new PaAttention { Kind = "Inspection", Badge = "short", Text = $"{vm.LastInspection.Visit.Property?.Name} {PatrolService.Eat(vm.LastInspection.Visit.VisitTime)}: " + string.Join("; ", rows.Select(r => $"{r.GuardOnPost} failed {string.Join(", ", ParseChecklist(r.ChecklistJson).Where(a => a.Result == "Fail").Select(a => a.Item))}")) });
            }
            foreach (var r in rounds7.Where(r => IsToday(r) && r.Status == PatrolService.Missed).Take(3))
                vm.Attention.Add(new PaAttention { Kind = "Patrol", Badge = "missed", Text = $"{r.Property?.Name}: {r.RouteName} {PatrolService.Eat(r.ScheduledFor, "HH:mm")} round missed" });
            foreach (var d in incidents.Where(d => d.Status != "Resolved").OrderByDescending(d => d.Timestamp).Take(3))
                vm.Attention.Add(new PaAttention { Kind = "Incident", Badge = "open", Text = $"{d.Property?.Name}: {d.IncidentType} · {EmergencyExitService.Trunc(d.Description, 80)}" });
            foreach (var a in att7.Where(a => lateIds.Contains(a.Id) && a.Timestamp >= DateTime.UtcNow.AddHours(-24) && IsAllocatedGuard(allocated, a.GuardId)).Take(3))
                vm.Attention.Add(new PaAttention { Kind = "Late", Badge = "late", Text = $"{a.GuardId} checked in late ({PatrolService.Eat(a.Timestamp)})" });
            if (vm.HandoverIssuesToday > 0)
                vm.Attention.Add(new PaAttention { Kind = "Handover", Badge = "short", Text = $"{vm.HandoverIssuesToday} handover(s) with issues today" });
            foreach (var s in vm.PropertiesNow.Where(s => s.OnDuty.Count < s.Required))
                vm.Attention.Add(new PaAttention { Kind = "Cover", Badge = "uncovered", Text = $"{s.Property.Name}: {s.OnDuty.Count} of {s.Required} guard(s) on duty" });

            for (var i = 0; i < 7; i++)
            {
                var d = today.AddDays(-i);
                var f = PatrolService.FromEat(d); var t = f.AddDays(1);
                bool In(DateTime? x) => x >= f && x < t;
                vm.Last7.Add(new PaDayRow
                {
                    Day = d,
                    CheckIns = att7.Count(a => In(a.Timestamp)),
                    Late = att7.Count(a => lateIds.Contains(a.Id) && In(a.Timestamp)),
                    RoundsDone = rounds7.Count(r => Done(r) && In(r.StartedAt ?? r.ScheduledFor)),
                    RoundsMissed = rounds7.Count(r => r.Status == PatrolService.Missed && In(r.ScheduledFor)),
                    Handovers = handovers.Count(h => h.ShiftDate == d),
                    Incidents = incidents.Count(x => In(x.Timestamp))
                });
            }

            bool OnEatToday(PatrolRound r)
            {
                var t = r.StartedAt ?? r.ScheduledFor;
                return t >= fromUtc && t < toUtc;
            }
            vm.OpenIncidentEntries = incidents.Count(d => d.EntryType == "Incident" && d.Status != "Resolved");
            vm.OnDutyGuards = open.Select(a => a.GuardId).Where(id => !string.IsNullOrWhiteSpace(id)).Distinct(StringComparer.OrdinalIgnoreCase).Count();
            vm.ScheduledToday = await _db.ShiftAssignments.AsNoTracking()
                .Where(a => ids.Contains(a.PropertyId) && a.Date == today)
                .Select(a => a.GuardUserId).Distinct().CountAsync();
            vm.Posts = await _db.SecurityPosts.AsNoTracking()
                .Where(p => p.IsActive && ids.Contains(p.PropertyId))
                .OrderBy(p => p.SortOrder).ThenBy(p => p.Name).ToListAsync();
            vm.PostCount = vm.Posts.Count;
            vm.RoundsTodayList = rounds7.Where(OnEatToday).OrderBy(r => r.ScheduledFor ?? r.StartedAt).ToList();
            vm.RoundsTotalToday = vm.RoundsTodayList.Count;
            vm.RoundsDoneShown = vm.RoundsTodayList.Count(r => r.Status is PatrolService.Completed or PatrolService.Late);
            vm.LatestIncident = await _db.DigitalOB.AsNoTracking().Where(d => ids.Contains(d.PropertyId) && d.EntryType == "Incident").OrderByDescending(d => d.Timestamp).FirstOrDefaultAsync();
            vm.LatestComplaint = await _db.DigitalOB.AsNoTracking().Where(d => ids.Contains(d.PropertyId) && d.EntryType == "Complaint").OrderByDescending(d => d.Timestamp).FirstOrDefaultAsync();
            vm.LatestOccurrence = await _db.DigitalOB.AsNoTracking().Where(d => ids.Contains(d.PropertyId) && d.EntryType == "Occurrence").OrderByDescending(d => d.Timestamp).FirstOrDefaultAsync();
            vm.LatestClientComplaint = await _db.ClientComplaints.AsNoTracking()
                .Where(x => x.PropertyId != null && ids.Contains(x.PropertyId.Value))
                .OrderByDescending(x => x.CreatedAt).FirstOrDefaultAsync();

            foreach (var d in incidents.Where(d => d.EntryType == "Incident" && d.Status != "Resolved" && (d.Priority == "High" || d.Priority == "Critical")).OrderByDescending(d => d.Timestamp).Take(5))
                vm.Critical.Add(new PaNotice { Title = d.Priority + " incident", Text = $"{d.IncidentType}: {EmergencyExitService.Trunc(d.Description, 140)}" });
            foreach (var r in vm.RoundsTodayList.Where(r => r.Status == PatrolService.Missed).Take(5))
                vm.Critical.Add(new PaNotice { Title = "Missed patrol", Text = $"{(string.IsNullOrWhiteSpace(r.RouteName) ? "Round" : r.RouteName)} · {PatrolService.Eat(r.ScheduledFor, "HH:mm")}" });
            if (vm.Posts.Count > 0 && vm.OnDutyGuards == 0)
                vm.Critical.Add(new PaNotice { Title = "No guard checked in", Text = "Nobody is checked in, so these posts are unmanned: " + string.Join(", ", vm.Posts.Select(p => p.Name)) });

            return View("Admin/Overview", vm);
        }

        // ===================================================================================== 2. Property info
        [HttpGet("/nanosec/{company}/{slug}/info")]
        public async Task<IActionResult> PaInfo(string slug)
        {
            var (c, fail) = await PaAsync(slug, "info", "Property info");
            if (c == null) return fail!;
            return View("Admin/Info", Vm(c));
        }

        /// <summary>Contact details on the property portal are view-only. A property admin cannot save changes here.</summary>
        [HttpPost("/nanosec/{company}/{slug}/info/contact")]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> PaSaveContact(string slug, string? contactName, string? contactPhone, string? contactEmail)
        {
            var (c, fail) = await PaAsync(slug, "info", "Property info");
            if (c == null) return fail!;
            // Posted name, phone, and email are ignored. PropertyAdmin cannot change contact details on this page.
            _ = (contactName, contactPhone, contactEmail);
            if (User.IsInRole(OpsAccess.PropertyAdmin))
                return PaBack(c, "/info", err: "Contact details can only be changed by the security company.");
            return PaBack(c, "/info", err: "Contact details can only be changed by the security company.");
        }

        /// <summary>Property admins of this property, and an operations admin of its company, set how long photos are kept.</summary>
        [HttpPost("/nanosec/{company}/{slug}/info/photo-days")]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> PaSavePhotoDays(string slug, int photoRetentionDays, string? photoDeletionMode)
        {
            var (c, fail) = await PaAsync(slug, "info", "Property info");
            if (c == null) return fail!;
            var p = await PhotoRetention.AuthorizedPropertyAsync(_db, User, c.P.Id);
            if (p == null || p.OrganizationId != c.OrgId)
                return PaBack(c, "/info", err: "You cannot change how long photos are kept.");
            if (photoRetentionDays < PhotoRetention.MinDays || photoRetentionDays > PhotoRetention.MaxDays)
                return PaBack(c, "/info", err: "Keep photos for between 1 and 90 days.");
            var actor = PhotoLibrary.ActorOf(User);
            var keepWas = p.PhotoRetentionDays;
            p.PhotoRetentionDays = photoRetentionDays;
            if (keepWas != photoRetentionDays)
                PhotoLibrary.LogSetting(_db, p, actor, $"Keep photos for {photoRetentionDays} days \u00B7 Was {keepWas} days");
            if (photoDeletionMode != null) await PhotoLibrary.SetModeAsync(_db, p, photoDeletionMode, actor);
            var mode = PhotoLibrary.NormalizeMode(p.PhotoDeletionMode);
            PaAudit(c, "Photo retention updated", $"Keep photos for {photoRetentionDays} days; photo deletion {mode}.");
            await _db.SaveChangesAsync();
            return PaBack(c, "/info", ok: $"Photos are kept for {photoRetentionDays} days. Photo deletion: {mode}.");
        }

        /// <summary>Zip of the property's photos still on disk (all types on Settings → Photos), logged as a download. The zip is not stored.</summary>
        [HttpPost("/nanosec/{company}/{slug}/info/photos")]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> PaDownloadPhotos(string slug, string? from, string? to)
        {
            var (c, fail) = await PaAsync(slug, "info", "Property info");
            if (c == null) return fail!;
            var p = await PhotoRetention.AuthorizedPropertyAsync(_db, User, c.P.Id);
            if (p == null || p.OrganizationId != c.OrgId) return Forbid();
            if (!PhotoRetention.TryRange(from, to, out var fromUtc, out var toUtc, out var error))
                return PaBack(c, "/info", err: error);
            var uploads = HttpContext.RequestServices.GetRequiredService<IUploadStorage>();
            var zip = await PhotoRetention.BuildZipAsync(_db, uploads, p, fromUtc, toUtc);
            if (zip.Count == 0)
                return PaBack(c, "/info", err: "No photos are still on file for that date range.");
            PhotoLibrary.LogDownload(_db, p.OrganizationId, p.Id, PhotoLibrary.ActorOf(User), "DateRangeZip", PhotoRetention.RangeLabel(fromUtc, toUtc), zip.Count, zip.ByteCount);
            await _db.SaveChangesAsync();
            Response.Headers.CacheControl = "no-store";
            return File(zip.Bytes, "application/zip", zip.FileName);
        }

        // ===================================================================================== 3. Property users
        [HttpGet("/nanosec/{company}/{slug}/users/guards")]
        public async Task<IActionResult> PaGuards(string slug)
        {
            var (c, fail) = await PaAsync(slug, "users-guards", "Guards");
            if (c == null) return fail!;
            var vm = Vm(c);
            vm.Guards = await GuardRowsAsync(c, await TiedGuardsAsync(c));
            return View("Admin/Guards", vm);
        }

        /// <summary>Unallocated guards are allocated by the operations admin, not from this portal.</summary>
        [HttpPost("/nanosec/{company}/{slug}/users/guards/allocate")]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> PaAllocateGuards(string slug, int[]? guardUserIds)
        {
            var (c, fail) = await PaAsync(slug, "users-guards", "Guards");
            if (c == null) return fail!;
            _ = guardUserIds;
            return PaBack(c, "/users/guards", err: "Guards with no property are allocated by the security company.");
        }

        /// <summary>Remove a guard from this property (only a guard allocated to this property).</summary>
        [HttpPost("/nanosec/{company}/{slug}/users/guards/{id:int}/deallocate")]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> PaDeallocateGuard(string slug, int id)
        {
            var (c, fail) = await PaAsync(slug, "users-guards", "Guards");
            if (c == null) return fail!;
            const string back = "/users/guards";
            var g = await _db.Users.FirstOrDefaultAsync(u => u.Id == id && u.Role == "Guard" && u.OrganizationId == c.OrgId);
            if (g == null || g.AssignedPropertyId != c.P.Id) return PaBack(c, back, err: "That guard is not allocated to this property.");
            PropertyAllocation.Apply(_db, g, null, DisplayName(c.U));
            await _db.SaveChangesAsync();
            return PaBack(c, back, ok: $"{GuardIdentity.CanonicalId(g)} removed from {c.P.Name}. Future roster entries are not changed.");
        }

        private async Task<List<PaGuardRow>> GuardRowsAsync(PaCtx c, List<User> guards)
        {
            var ids = c.PropertyIds;
            var open = await OpenAttendanceAsync(ids);
            var today = KenyaTime.Today();
            var monday = today.AddDays(-(((int)today.DayOfWeek + 6) % 7));
            var sunday = monday.AddDays(7);
            var week = ids.Count == 0 ? new List<ShiftAssignment>() : await _db.ShiftAssignments.AsNoTracking()
                .Where(a => ids.Contains(a.PropertyId) && a.Date >= monday && a.Date < sunday).ToListAsync();
            var keys = guards.Select(GuardIdentity.CanonicalId).ToList();
            var since = DateTime.UtcNow.AddDays(-60);
            var last = ids.Count == 0 ? new List<Attendance>() : await _db.Attendance.AsNoTracking()
                .Where(a => a.PropertyId != null && ids.Contains(a.PropertyId.Value) && keys.Contains(a.GuardId) && a.Timestamp >= since).ToListAsync();
            return guards.Select(g =>
            {
                var id = GuardIdentity.CanonicalId(g);
                var on = open.FirstOrDefault(a => string.Equals(a.GuardId, id, StringComparison.OrdinalIgnoreCase));
                return new PaGuardRow
                {
                    User = g, Id = id, HomeProperty = PropertyAllocation.HomeName(g), OnDuty = on != null, OnDutyProperty = on?.Property?.Name,
                    LastCheckIn = last.Where(a => string.Equals(a.GuardId, id, StringComparison.OrdinalIgnoreCase)).Select(a => (DateTime?)a.Timestamp).Max(),
                    RosteredThisWeek = week.Count(a => a.GuardUserId == g.Id)
                };
            }).OrderByDescending(r => r.OnDuty).ThenBy(r => r.HomeProperty).ThenBy(r => r.Id).ToList();
        }

        [HttpGet("/nanosec/{company}/{slug}/users/guards/{id:int}")]
        public async Task<IActionResult> PaGuardDetail(string slug, int id)
        {
            var (c, fail) = await PaAsync(slug, "users-guards", "Guard");
            if (c == null) return fail!;
            var guard = (await TiedGuardsAsync(c)).FirstOrDefault(g => g.Id == id);
            if (guard == null) return PaBack(c, "/users/guards", err: "That guard does not work at this property.");
            var vm = Vm(c);
            vm.Guard = (await GuardRowsAsync(c, new List<User> { guard })).First();
            var ids = c.PropertyIds;
            var key = vm.Guard.Id;
            var since = DateTime.UtcNow.AddDays(-30);
            vm.GuardAttendance = await _db.Attendance.AsNoTracking().Include(a => a.Property)
                .Where(a => a.PropertyId != null && ids.Contains(a.PropertyId.Value) && a.GuardId == key && a.Timestamp >= since)
                .OrderByDescending(a => a.Timestamp).Take(40).ToListAsync();
            var weekAgo = KenyaTime.Today().AddDays(-7);
            vm.GuardRoster = await _db.ShiftAssignments.AsNoTracking().Include(a => a.Property)
                .Where(a => ids.Contains(a.PropertyId) && a.GuardUserId == guard.Id && a.Date >= weekAgo)
                .OrderBy(a => a.Date).Take(40).ToListAsync();
            vm.GuardRounds = await _db.PatrolRounds.AsNoTracking().Include(r => r.Property)
                .Where(r => ids.Contains(r.PropertyId) && r.GuardUserId == guard.Id && (r.StartedAt >= since || r.ScheduledFor >= since))
                .OrderByDescending(r => r.StartedAt ?? r.ScheduledFor).Take(20).ToListAsync();
            vm.GuardIncidents = await ObPropertyLocation.WithPlace(_db.DigitalOB.AsNoTracking())
                .Where(d => ids.Contains(d.PropertyId) && d.GuardId == key && d.Timestamp >= since)
                .OrderByDescending(d => d.Timestamp).Take(20).ToListAsync();
            var gb = $"{c.Base}/users/guards/{guard.Id}";
            vm.OffDays = await GuardTimeOffService.LoadAsync(_db, guard, gb + "/offdays", gb + "/leave", gb + "/leave/cancel", gb, "ops");
            vm.OffDays.CanEdit = guard.AssignedPropertyId is int ap && c.PropertyIds.Contains(ap);
            return View("Admin/GuardDetail", vm);
        }

        // NAN-43: off days & leave, for a guard whose home property is this property.
        [HttpPost("/nanosec/{company}/{slug}/users/guards/{id:int}/offdays")]
        [ValidateAntiForgeryToken]
        public Task<IActionResult> PaGuardOffDays(string slug, int id, string[]? days) =>
            PaOffDaysActionAsync(slug, id, (g, actor) => GuardTimeOffService.SaveOffDaysAsync(_db, g, days, actor));

        [HttpPost("/nanosec/{company}/{slug}/users/guards/{id:int}/leave")]
        [ValidateAntiForgeryToken]
        public Task<IActionResult> PaGuardLeaveAdd(string slug, int id, string? type, string? start, string? end, string? note) =>
            PaOffDaysActionAsync(slug, id, (g, actor) => GuardTimeOffService.AddLeaveAsync(_db, g, type, start, end, note, actor));

        [HttpPost("/nanosec/{company}/{slug}/users/guards/{id:int}/leave/cancel")]
        [ValidateAntiForgeryToken]
        public Task<IActionResult> PaGuardLeaveCancel(string slug, int id, int timeOffId) =>
            PaOffDaysActionAsync(slug, id, (g, actor) => GuardTimeOffService.CancelLeaveAsync(_db, g, timeOffId, actor));

        private async Task<IActionResult> PaOffDaysActionAsync(string slug, int id, Func<User, string, Task<(bool Ok, string Message)>> act)
        {
            var (c, fail) = await PaAsync(slug, "users-guards", "Guard");
            if (c == null) return fail!;
            var guard = await _db.Users.FirstOrDefaultAsync(u => u.Id == id && u.Role == "Guard" && u.OrganizationId == c.P.OrganizationId
                && u.AssignedPropertyId != null && c.PropertyIds.Contains(u.AssignedPropertyId.Value));
            if (guard == null) return PaBack(c, $"/users/guards/{id}", err: "Only guards whose home property is this property can be changed here.");
            var (ok, msg) = await act(guard, c.U.Email ?? c.U.Username ?? "property admin");
            return ok ? PaBack(c, $"/users/guards/{id}", ok: msg) : PaBack(c, $"/users/guards/{id}", err: msg);
        }

        [HttpGet("/nanosec/{company}/{slug}/users/supervisors")]
        public async Task<IActionResult> PaSupervisors(string slug)
        {
            var (c, fail) = await PaAsync(slug, "users-supervisors", "Supervisors");
            if (c == null) return fail!;
            var vm = Vm(c);
            var rows = new Dictionary<int, PaSupervisorRow>();
            foreach (var s in c.Properties)
                foreach (var u in await PatrolService.SupervisorsForPropertyAsync(_db, s, c.OrgId))
                {
                    if (!rows.TryGetValue(u.Id, out var r)) rows[u.Id] = r = new PaSupervisorRow { User = u };
                    if (!r.Properties.Contains(s.Name)) r.Properties.Add(s.Name);
                }
            var ids = c.PropertyIds;
            var visits = ids.Count == 0 ? new List<SupervisorVisit>() : await _db.Supervisorvisits.AsNoTracking().Include(v => v.Property)
                .Where(v => v.PropertyId != null && ids.Contains(v.PropertyId.Value)).OrderByDescending(v => v.VisitTime).Take(300).ToListAsync();
            foreach (var r in rows.Values)
            {
                var keys = new[] { r.User.Username, r.User.Email }.Where(k => !string.IsNullOrEmpty(k)).Select(k => k!.ToLowerInvariant()).ToList();
                r.LastVisit = visits.FirstOrDefault(v => keys.Contains((v.SupervisorId ?? "").Trim().ToLowerInvariant()));
            }
            vm.Supervisors = rows.Values.OrderBy(r => r.User.Username ?? r.User.Email).ToList();
            vm.Inspections = visits.Take(10).Select(InspectionRow).ToList();
            return View("Admin/Supervisors", vm);
        }

        // ===================================================================================== 4. Shifts
        [HttpGet("/nanosec/{company}/{slug}/shifts/customize")]
        public async Task<IActionResult> PaShifts(string slug)
        {
            var (c, fail) = await PaAsync(slug, "shifts-customize", "Shifts");
            if (c == null) return fail!;
            var vm = Vm(c);
            vm.PropertyShifts = await ShiftResolver.PropertyShiftsAsync(_db, c.OrgId, c.P.Id);
            vm.CompanyShifts = (await ShiftRoster.SlotsForDateAsync(_db, c.OrgId, KenyaTime.Today()))
                .Select(s => new ShiftResolver.ShiftSlotOption(s.Name, s.Start, s.End)).ToList();
            var shiftIds = vm.PropertyShifts.Select(s => s.Id).ToList();
            var ids = c.PropertyIds;
            vm.RoutesUsingShift = (await _db.PatrolRoutes.AsNoTracking()
                    .Where(r => ids.Contains(r.PropertyId) && r.ShiftDefinitionId != null && shiftIds.Contains(r.ShiftDefinitionId.Value))
                    .Select(r => r.ShiftDefinitionId!.Value).ToListAsync())
                .GroupBy(x => x).ToDictionary(g => g.Key, g => g.Count());
            return View("Admin/ShiftsCustomize", vm);
        }

        private static bool TryTime(string? raw, out TimeSpan t)
        {
            t = default;
            if (!TimeSpan.TryParseExact((raw ?? "").Trim(), new[] { @"hh\:mm", @"h\:mm", @"hh\:mm\:ss" }, CultureInfo.InvariantCulture, out var v)) return false;
            if (v < TimeSpan.Zero || v >= TimeSpan.FromDays(1)) return false;
            t = new TimeSpan(v.Hours, v.Minutes, 0);
            return true;
        }

        [HttpPost("/nanosec/{company}/{slug}/shifts/customize")]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> PaSaveShift(string slug, int? id, string? shiftName, string? startTime, string? endTime, int displayOrder = 0)
        {
            var (c, fail) = await PaAsync(slug, "shifts-customize", "Shifts");
            if (c == null) return fail!;
            const string back = "/shifts/customize";
            var name = (shiftName ?? "").Trim();
            if (name.Length == 0 || name.Length > 60) return PaBack(c, back, err: "Shift name is required (up to 60 characters).");
            if (!TryTime(startTime, out var start) || !TryTime(endTime, out var end)) return PaBack(c, back, err: "Enter start and end times as HH:mm, e.g. 07:00.");
            if (start == end) return PaBack(c, back, err: "Start and end time cannot be the same.");
            var mine = await _db.ShiftDefinitions.Where(s => s.OrganizationId == c.OrgId && s.PropertyId == c.P.Id && s.HolidayId == null && s.DayOfWeek == null).ToListAsync();
            if (mine.Any(s => s.Id != id && string.Equals(s.ShiftName, name, StringComparison.OrdinalIgnoreCase)))
                return PaBack(c, back, err: $"This property already has a shift named '{name}'.");
            ShiftDefinition? shift;
            string? oldName = null;
            if (id.HasValue)
            {
                shift = mine.FirstOrDefault(s => s.Id == id);
                if (shift == null) return PaBack(c, back, err: "Shift not found for this property.");
                oldName = shift.ShiftName;
            }
            else
            {
                if (mine.Count >= 6) return PaBack(c, back, err: "A property can have up to 6 shifts.");
                shift = new ShiftDefinition { OrganizationId = c.OrgId, PropertyId = c.P.Id, DayOfWeek = null, HolidayId = null, CreatedAt = DateTime.UtcNow };
                _db.ShiftDefinitions.Add(shift);
            }
            shift.ShiftName = name; shift.StartTime = start; shift.EndTime = end; shift.DisplayOrder = Math.Clamp(displayOrder, 0, 99);
            var renamed = oldName != null && !string.Equals(oldName, name, StringComparison.OrdinalIgnoreCase);
            PaAudit(c, id.HasValue ? "Property Shift Updated" : "Property Shift Added",
                $"{name} {start:hh\\:mm}-{end:hh\\:mm}" + (renamed ? $" (was {oldName})" : ""));
            await _db.SaveChangesAsync();
            return PaBack(c, back, ok: $"Shift '{name}' saved. It applies to this property from the next check-in."
                + (renamed ? $" Roster entries already made for '{oldName}' keep that name; re-allocate them if needed." : ""));
        }

        [HttpPost("/nanosec/{company}/{slug}/shifts/customize/{id:int}/delete")]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> PaDeleteShift(string slug, int id)
        {
            var (c, fail) = await PaAsync(slug, "shifts-customize", "Shifts");
            if (c == null) return fail!;
            const string back = "/shifts/customize";
            var shift = await _db.ShiftDefinitions.FirstOrDefaultAsync(s => s.Id == id && s.OrganizationId == c.OrgId && s.PropertyId == c.P.Id);
            if (shift == null) return PaBack(c, back, err: "Shift not found for this property.");
            var ids = c.PropertyIds;
            var used = await _db.PatrolRoutes.Where(r => ids.Contains(r.PropertyId) && r.ShiftDefinitionId == id).Select(r => r.Name).ToListAsync();
            if (used.Count > 0) return PaBack(c, back, err: $"'{shift.ShiftName}' is used by patrol route(s) {string.Join(", ", used)}. Change their schedule first.");
            _db.ShiftDefinitions.Remove(shift);
            PaAudit(c, "Property Shift Deleted", shift.ShiftName);
            await _db.SaveChangesAsync();
            var left = await _db.ShiftDefinitions.CountAsync(s => s.OrganizationId == c.OrgId && s.PropertyId == c.P.Id);
            return PaBack(c, back, ok: $"Shift '{shift.ShiftName}' removed." + (left == 0 ? " This property now uses the company's shift times." : ""));
        }

        [HttpGet("/nanosec/{company}/{slug}/shifts/allocation")]
        public async Task<IActionResult> PaAllocation(string slug, string? week)
        {
            var (c, fail) = await PaAsync(slug, "shifts-allocation", "Shift allocation");
            if (c == null) return fail!;
            var vm = Vm(c);
            var anchor = DateTime.TryParseExact(week, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var w) ? w.Date : KenyaTime.Today();
            vm.WeekStart = anchor.AddDays(-(((int)anchor.DayOfWeek + 6) % 7));
            vm.Days = Enumerable.Range(0, 7).Select(i => vm.WeekStart.AddDays(i)).ToList();
            foreach (var d in vm.Days) vm.SlotsByDay[d] = await ShiftRoster.SlotsForDateAsync(_db, c.OrgId, d, c.P.Id);
            var ids = c.PropertyIds;
            var end = vm.WeekStart.AddDays(7);
            vm.Assignments = ids.Count == 0 ? new() : await _db.ShiftAssignments.AsNoTracking().Include(a => a.GuardUser)
                .Where(a => ids.Contains(a.PropertyId) && a.Date >= vm.WeekStart && a.Date < end).OrderBy(a => a.StartTime).ToListAsync();
            vm.TiedGuards = await TiedGuardsAsync(c);
            return View("Admin/ShiftsAllocation", vm);
        }

        private static string WeekQuery(string? date) =>
            DateTime.TryParseExact(date, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d) ? "?week=" + d.ToString("yyyy-MM-dd") : "";

        [HttpPost("/nanosec/{company}/{slug}/shifts/allocation/assign")]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> PaAssign(string slug, int propertyId, string? date, string? shiftName, int guardUserId, bool asCover = false, string? notes = null)
        {
            var (c, fail) = await PaAsync(slug, "shifts-allocation", "Shift allocation");
            if (c == null) return fail!;
            var back = "/shifts/allocation" + WeekQuery(date);
            if (!c.PropertyIds.Contains(propertyId)) return PaBack(c, back, err: "Choose this property.");
            if (!DateTime.TryParseExact(date, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var day))
                return PaBack(c, back, err: "Choose a date.");
            if (!ShiftRoster.InWindow(day)) return PaBack(c, back, err: ShiftRoster.WindowMessage);
            if (!(await TiedGuardsAsync(c)).Any(g => g.Id == guardUserId))
                return PaBack(c, back, err: "Only guards already working at this property can be allocated here. Ask the security company for other guards.");
            var (ok, msg, _) = await ShiftRoster.AssignAsync(_db, User, PaConfig, propertyId, day, shiftName ?? "", new[] { guardUserId }, asCover, notes);
            return ok ? PaBack(c, back, ok: msg) : PaBack(c, back, err: msg);
        }

        [HttpPost("/nanosec/{company}/{slug}/shifts/allocation/{id:int}/remove")]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> PaUnassign(string slug, int id, string? week)
        {
            var (c, fail) = await PaAsync(slug, "shifts-allocation", "Shift allocation");
            if (c == null) return fail!;
            var back = "/shifts/allocation" + WeekQuery(week);
            var ids = c.PropertyIds;
            if (!await _db.ShiftAssignments.AnyAsync(a => a.Id == id && ids.Contains(a.PropertyId)))
                return PaBack(c, back, err: "That roster entry is not at this property.");
            var (ok, msg) = await ShiftRoster.RemoveAsync(_db, User, id);
            return ok ? PaBack(c, back, ok: msg) : PaBack(c, back, err: msg);
        }

        /// <summary>Read only: the handover module (ShiftHandovers) is owned and written by the handover feature.</summary>
        [HttpGet("/nanosec/{company}/{slug}/shifts/handover")]
        public async Task<IActionResult> PaHandover(string slug)
        {
            var (c, fail) = await PaAsync(slug, "shifts-handover", "Shift handover");
            if (c == null) return fail!;
            var vm = Vm(c);
            var ids = c.PropertyIds;
            var since = DateTime.UtcNow.AddDays(-14);
            vm.Handovers = ids.Count == 0 ? new() : await _db.ShiftHandovers.AsNoTracking().Include(h => h.Property)
                .Where(h => ids.Contains(h.PropertyId) && h.ShiftEndUtc >= since).OrderByDescending(h => h.ShiftEndUtc).Take(100).ToListAsync();
            var allocated = AllocatedKeys(await TiedGuardsAsync(c));
            foreach (var h in vm.Handovers)
            {
                if (!IsAllocatedGuard(allocated, h.OutgoingGuardId)) h.OutgoingGuardId = "—";
                if (!string.IsNullOrWhiteSpace(h.IncomingGuardId) && !IsAllocatedGuard(allocated, h.IncomingGuardId)) h.IncomingGuardId = null;
            }
            return View("Admin/ShiftsHandover", vm);
        }

        // ===================================================================================== 5. Security operations
        private async Task<List<PaLogRow>> LogRowsAsync(PaCtx c, DateTime from, DateTime to, int? propertyId)
        {
            var ids = c.PropertyIds;
            if (propertyId is int sid) ids = ids.Where(x => x == sid).ToList();
            if (ids.Count == 0) return new();
            var f = PatrolService.FromEat(from); var t = PatrolService.FromEat(to.AddDays(1));
            var allocated = AllocatedKeys(await TiedGuardsAsync(c));
            var rows = (await _db.Attendance.AsNoTracking().Include(a => a.Property)
                .Where(a => a.PropertyId != null && ids.Contains(a.PropertyId.Value) && a.Timestamp >= f && a.Timestamp < t)
                .OrderByDescending(a => a.Timestamp).Take(2000).ToListAsync())
                .Where(a => IsAllocatedGuard(allocated, a.GuardId)).ToList();
            var late = LateChecker(c);
            var list = new List<PaLogRow>();
            foreach (var a in rows) list.Add(new PaLogRow { A = a, LateMinutes = await late(a) });
            var submitted = await AttendanceSignOut.SubmittedOutgoingIdsAsync(_db, list.Where(r => r.A.CheckOutTimestamp == null).Select(r => r.A.Id));
            foreach (var r in list) r.HandoverSubmitted = submitted.Contains(r.A.Id);
            var unaccepted = await AttendanceSignOut.UnacceptedIncomingIdsAsync(_db, list.Where(r => r.A.CheckOutTimestamp == null).Select(r => r.A.Id));
            foreach (var r in list) r.IncomingUnaccepted = unaccepted.Contains(r.A.Id);
            return list;
        }

        [HttpGet("/nanosec/{company}/{slug}/operations/attendance")]
        public async Task<IActionResult> PaAttendance(string slug, string? from, string? to, int? propertyId)
        {
            var (c, fail) = await PaAsync(slug, "operations-attendance", "Attendance");
            if (c == null) return fail!;
            var vm = Vm(c);
            (vm.From, vm.To) = EatRange(from, to, 7);
            vm.PropertyId = propertyId is int s && c.PropertyIds.Contains(s) ? s : null;
            var log = await LogRowsAsync(c, vm.From, vm.To, vm.PropertyId);
            vm.AttendanceRows = log.GroupBy(r => r.A.GuardId, StringComparer.OrdinalIgnoreCase).Select(g => new PaAttendanceRow
            {
                Guard = g.First().A.GuardId,
                Properties = string.Join(", ", g.Select(r => r.A.Property?.Name).Where(n => n != null).Distinct()),
                Shifts = g.Count(), Late = g.Count(r => r.LateMinutes != null), OnTime = g.Count(r => r.LateMinutes == null),
                OutsideGeofence = g.Count(r => !r.A.IsWithinGeofence), ClosedByAdmin = g.Count(r => r.A.CheckOutByAdmin),
                Worked = TimeSpan.FromTicks(g.Sum(r => Worked(r.A)?.Ticks ?? 0))
            }).OrderBy(r => r.Guard).ToList();
            vm.ShiftsWorked = log.Count; vm.LateCount = log.Count(r => r.LateMinutes != null);
            vm.OutsideCount = log.Count(r => !r.A.IsWithinGeofence); vm.AdminClosedCount = log.Count(r => r.A.CheckOutByAdmin);
            return View("Admin/Attendance", vm);
        }

        [HttpGet("/nanosec/{company}/{slug}/operations/checklog")]
        public async Task<IActionResult> PaCheckLog(string slug, string? from, string? to, int? propertyId)
        {
            var (c, fail) = await PaAsync(slug, "operations-checklog", "Check in/out log");
            if (c == null) return fail!;
            var vm = Vm(c);
            (vm.From, vm.To) = EatRange(from, to, 1);
            vm.PropertyId = propertyId is int s && c.PropertyIds.Contains(s) ? s : null;
            vm.Log = await LogRowsAsync(c, vm.From, vm.To, vm.PropertyId);
            ViewBag.ExtOrg = await ShiftExtension.OrgAsync(_db, c.P.OrganizationId);
            return View("Admin/CheckLog", vm);
        }

        /// <summary>NAN-43: property admin extends the shift of a guard on duty at this property (same rules as supervisors / Ops Admin).</summary>
        [HttpPost("/nanosec/{company}/{slug}/operations/checklog/extend")]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> PaExtendShift(string slug, int attendanceId, int? addHours, string? until, string? reason, string? note, string? returnUrl)
        {
            var (c, fail) = await PaAsync(slug, "operations-checklog", "Check in/out log");
            if (c == null) return fail!;
            var att = await _db.Attendance.Include(a => a.Property)
                .FirstOrDefaultAsync(a => a.Id == attendanceId && a.PropertyId != null && c.PropertyIds.Contains(a.PropertyId.Value));
            bool ok; string msg;
            if (att == null) { ok = false; msg = "That check-in is not at a property you cover."; }
            else
            {
                var actor = c.U.Email ?? c.U.Username ?? "property admin";
                (ok, msg) = await ShiftExtension.ExtendAsync(_db, att, ShiftExtension.RequestedEndUtc(att, addHours, until), reason, note, actor, "Property admin");
            }
            TempData["ExtendFor"] = attendanceId; TempData["ExtendOk"] = ok; TempData["ExtendMsg"] = msg;
            TempData[ok ? "PaOk" : "PaErr"] = msg;
            var back = !string.IsNullOrWhiteSpace(returnUrl) && Url.IsLocalUrl(returnUrl) ? returnUrl : c.Base + "/operations/checklog";
            return LocalRedirect(back);
        }

        /// <summary>Property admin signs out a guard on this property who forgot to sign out.</summary>
        [HttpPost("/nanosec/{company}/{slug}/operations/checklog/signout")]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> PaSignOutGuard(string slug, int id, string? reason)
        {
            var (c, fail) = await PaAsync(slug, "operations-checklog", "Check in/out log");
            if (c == null) return fail!;
            var att = await _db.Attendance.Include(a => a.Property)
                .FirstOrDefaultAsync(a => a.Id == id && a.PropertyId != null && c.PropertyIds.Contains(a.PropertyId.Value));
            if (att == null)
            {
                TempData["PaErr"] = "That check-in is not at a property you cover.";
                return Redirect(c.Base + "/operations/checklog");
            }
            var actor = c.U.Email ?? c.U.Username ?? "property admin";
            var (ok, msg) = await AttendanceSignOut.CloseForgottenAsync(_db, Microsoft.Extensions.Logging.Abstractions.NullLogger.Instance, att, actor, reason);
            TempData[ok ? "PaOk" : "PaErr"] = msg;
            return Redirect(c.Base + "/operations/checklog");
        }

        private static string Csv(string? v)
        {
            v ??= "";
            if (v.Length > 0 && "=+-@\t\r".IndexOf(v[0]) >= 0) v = "'" + v;   // spreadsheet formula injection
            return v.IndexOfAny(new[] { ',', '"', '\n', '\r' }) >= 0 ? "\"" + v.Replace("\"", "\"\"") + "\"" : v;
        }

        [HttpGet("/nanosec/{company}/{slug}/operations/checklog.csv")]
        public async Task<IActionResult> PaCheckLogCsv(string slug, string? from, string? to, int? propertyId)
        {
            var (c, fail) = await PaAsync(slug, "operations-checklog", "Check in/out log");
            if (c == null) return fail!;
            var (f, t) = EatRange(from, to, 1);
            int? sid = propertyId is int s && c.PropertyIds.Contains(s) ? s : null;
            var log = await LogRowsAsync(c, f, t, sid);
            var sb = new StringBuilder("Guard,Property,Shift,Check in (EAT),In geofence,Late (min),Check out (EAT),Out in geofence,Closed by admin,Worked (h)\r\n");
            foreach (var r in log)
                sb.Append(string.Join(",",
                    Csv(r.A.GuardId), Csv(r.A.Property?.Name), Csv(r.A.Shift), PatrolService.Eat(r.A.Timestamp, "yyyy-MM-dd HH:mm"),
                    r.A.IsWithinGeofence ? "Yes" : "No", r.LateMinutes?.ToString() ?? "",
                    r.A.CheckOutTimestamp.HasValue ? PatrolService.Eat(r.A.CheckOutTimestamp, "yyyy-MM-dd HH:mm") : "",
                    r.A.CheckOutWithinGeofence == null ? "" : r.A.CheckOutWithinGeofence.Value ? "Yes" : "No",
                    r.A.CheckOutByAdmin ? "Yes" : "No",
                    Worked(r.A)?.TotalHours.ToString("0.00", CultureInfo.InvariantCulture) ?? "")).Append("\r\n");
            PaAudit(c, "Check-in Log Exported", $"{f:yyyy-MM-dd} to {t:yyyy-MM-dd}, {log.Count} row(s).");
            await _db.SaveChangesAsync();
            return File(new UTF8Encoding(true).GetBytes(sb.ToString()), "text/csv", $"{c.P.Slug}-checkins-{f:yyyyMMdd}-{t:yyyyMMdd}.csv");
        }

        /// <summary>NAN7: same rows and filters as checklog.csv, as a PDF.</summary>
        [HttpGet("/nanosec/{company}/{slug}/operations/checklog.pdf")]
        public async Task<IActionResult> PaCheckLogPdf(string slug, string? from, string? to, int? propertyId) =>
            ReportPdf.FromCsvResult(await PaCheckLogCsv(slug, from, to, propertyId), await ReportPdf.OrgNameAsync(_db, User), "Check in/out log");

        [HttpGet("/nanosec/{company}/{slug}/operations/inspections")]
        public async Task<IActionResult> PaInspections(string slug, int? propertyId)
        {
            var (c, fail) = await PaAsync(slug, "operations-inspections", "Property inspection");
            if (c == null) return fail!;
            var vm = Vm(c);
            vm.Items = await _db.PropertyInspectionItems.AsNoTracking().Where(i => i.OrganizationId == c.OrgId && i.PropertyId == c.P.Id)
                .OrderBy(i => i.PropertyId).ThenBy(i => i.SortOrder).ThenBy(i => i.Name).ToListAsync();
            var ids = c.PropertyIds;
            vm.PropertyId = propertyId is int s && ids.Contains(s) ? s : null;
            if (ids.Count > 0)
            {
                var q = _db.Supervisorvisits.AsNoTracking().Include(v => v.Property).Where(v => v.PropertyId != null && ids.Contains(v.PropertyId.Value));
                if (vm.PropertyId is int fs) q = q.Where(v => v.PropertyId == fs);
                vm.Inspections = (await q.OrderByDescending(v => v.VisitTime).Take(50).ToListAsync()).Select(InspectionRow).ToList();
            }
            return View("Admin/Inspections", vm);
        }

        [HttpPost("/nanosec/{company}/{slug}/operations/inspections/items")]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> PaSaveItem(string slug, int? id, string? name, int? propertyId, int sortOrder = 0, bool isActive = false)
        {
            var (c, fail) = await PaAsync(slug, "operations-inspections", "Property inspection");
            if (c == null) return fail!;
            const string back = "/operations/inspections";
            name = (name ?? "").Trim();
            if (name.Length == 0 || name.Length > 150) return PaBack(c, back, err: "Checklist item text is required (up to 150 characters).");
            PropertyInspectionItem? item;
            if (id.HasValue)
            {
                item = await _db.PropertyInspectionItems.FirstOrDefaultAsync(i => i.Id == id && i.OrganizationId == c.OrgId && i.PropertyId == c.P.Id);
                if (item == null) return PaBack(c, back, err: "Checklist item not found.");
                item.IsActive = isActive;
            }
            else
            {
                if (await _db.PropertyInspectionItems.CountAsync(i => i.PropertyId == c.P.Id && i.OrganizationId == c.OrgId) >= 40)
                    return PaBack(c, back, err: "A property can have up to 40 checklist items.");
                item = new PropertyInspectionItem { OrganizationId = c.OrgId, PropertyId = c.P.Id, IsActive = true, CreatedAt = DateTime.UtcNow };
                _db.PropertyInspectionItems.Add(item);
            }
            item.Name = name; item.SortOrder = Math.Clamp(sortOrder, 0, 999);
            PaAudit(c, id.HasValue ? "Inspection Item Updated" : "Inspection Item Added", name);
            await _db.SaveChangesAsync();
            return PaBack(c, back, ok: $"Checklist item '{name}' saved.");
        }

        [HttpPost("/nanosec/{company}/{slug}/operations/inspections/items/defaults")]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> PaDefaultItems(string slug)
        {
            var (c, fail) = await PaAsync(slug, "operations-inspections", "Property inspection");
            if (c == null) return fail!;
            var existing = await _db.PropertyInspectionItems.Where(i => i.PropertyId == c.P.Id && i.OrganizationId == c.OrgId).Select(i => i.Name).ToListAsync();
            var order = existing.Count;
            foreach (var n in DefaultInspectionItems.Where(n => !existing.Contains(n, StringComparer.OrdinalIgnoreCase)))
                _db.PropertyInspectionItems.Add(new PropertyInspectionItem { OrganizationId = c.OrgId, PropertyId = c.P.Id, Name = n, SortOrder = ++order, IsActive = true, CreatedAt = DateTime.UtcNow });
            PaAudit(c, "Inspection Items Added", "Standard checklist added.");
            await _db.SaveChangesAsync();
            return PaBack(c, "/operations/inspections", ok: "Standard checklist added. Edit or add items as needed.");
        }

        [HttpPost("/nanosec/{company}/{slug}/operations/inspections/items/{id:int}/delete")]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> PaDeleteItem(string slug, int id)
        {
            var (c, fail) = await PaAsync(slug, "operations-inspections", "Property inspection");
            if (c == null) return fail!;
            var item = await _db.PropertyInspectionItems.FirstOrDefaultAsync(i => i.Id == id && i.OrganizationId == c.OrgId && i.PropertyId == c.P.Id);
            if (item == null) return PaBack(c, "/operations/inspections", err: "Checklist item not found.");
            _db.PropertyInspectionItems.Remove(item);   // past inspections keep their own copy of the item text
            PaAudit(c, "Inspection Item Deleted", item.Name);
            await _db.SaveChangesAsync();
            return PaBack(c, "/operations/inspections", ok: $"Checklist item '{item.Name}' removed. Past inspections are unchanged.");
        }

        /// <summary>Old "new inspection" address. Property admins do not start an inspection; supervisors record it.</summary>
        [HttpGet("/nanosec/{company}/{slug}/operations/inspections/new")]
        public async Task<IActionResult> PaNewInspection(string slug, int? propertyId)
        {
            var (c, fail) = await PaAsync(slug, "operations-inspections", "Inspection status");
            if (c == null) return fail!;
            return PaBack(c, "/operations/inspections", err: "A supervisor records the inspection. You can see the status here.");
        }

        /// <summary>
        /// Rejects a property-admin create or update. The form fields are ignored and nothing is written,
        /// including when an old page still posts here.
        /// </summary>
        [HttpPost("/nanosec/{company}/{slug}/operations/inspections")]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> PaSaveInspection(string slug, int propertyId, string? guardOnPost, string? remarks)
        {
            var (c, fail) = await PaAsync(slug, "operations-inspections", "Inspection status");
            if (c == null) return fail!;
            return PaBack(c, "/operations/inspections", err: "A property admin cannot record or change an inspection. The supervisor records it.");
        }

        [HttpGet("/nanosec/{company}/{slug}/operations/inspections/{id:int}")]
        public async Task<IActionResult> PaInspection(string slug, int id)
        {
            var (c, fail) = await PaAsync(slug, "operations-inspections", "Inspection");
            if (c == null) return fail!;
            var ids = c.PropertyIds;
            var v = await _db.Supervisorvisits.AsNoTracking().Include(x => x.Property)
                .FirstOrDefaultAsync(x => x.Id == id && x.PropertyId != null && ids.Contains(x.PropertyId.Value));
            if (v == null) return PaBack(c, "/operations/inspections", err: "Inspection not found at this property.");
            var vm = Vm(c);
            vm.Visit = v;
            vm.Answers = ParseChecklist(v.ChecklistJson);
            return View("Admin/InspectionDetail", vm);
        }

        // ===================================================================================== 6. Security management
        private Property? PickProperty(PaCtx c, int? propertyId) => propertyId is int s ? c.Properties.FirstOrDefault(x => x.Id == s) : c.Properties.FirstOrDefault();

        [HttpGet("/nanosec/{company}/{slug}/security/checkpoints")]
        public async Task<IActionResult> PaCheckpoints(string slug, int? propertyId)
        {
            var (c, fail) = await PaAsync(slug, "security-checkpoints", "Checkpoints");
            if (c == null) return fail!;
            var vm = Vm(c);
            vm.Property = PickProperty(c, propertyId);
            if (vm.Property != null)
            {
                vm.Checkpoints = await _db.PatrolCheckpoints.AsNoTracking().Where(x => x.PropertyId == vm.Property.Id).OrderBy(x => x.SortOrder).ThenBy(x => x.Name).ToListAsync();
                vm.CheckpointPosts = await PatrolPostLinks.PostsByCheckpointAsync(_db, vm.Checkpoints.Select(x => x.Id));
                // legacy "Located at checkpoint" posts, the routes each checkpoint is on (chips) and the routes for the add form
                vm.CheckpointRoutes = await PatrolPostLinks.RouteChipsAsync(_db, vm.Checkpoints.Select(x => x.Id));
                vm.Routes = await _db.PatrolRoutes.AsNoTracking().Where(r => r.PropertyId == vm.Property.Id).OrderBy(r => r.Name).ToListAsync();
                foreach (var cpx in vm.Checkpoints) vm.CheckpointQr[cpx.Id] = PatrolService.QrDataUri(PatrolService.ScanUrl(Request, cpx.Token), 4);
                vm.CheckpointTags = await ScanMethods.TagsByCheckpointAsync(_db, c.OrgId, vm.Checkpoints.Select(x => x.Id));
            }
            vm.CompanyScanMethod = await ScanMethods.CompanyDefaultAsync(_db, c.OrgId);
            vm.PropertyScanMethod = vm.Property == null ? null : await ScanMethods.PropertyChoiceAsync(_db, c.OrgId, vm.Property.Id);
            vm.ScanMethodFlags = ScanMethods.Flags.For(vm.PropertyScanMethod ?? vm.CompanyScanMethod);
            return View("Admin/Checkpoints", vm);
        }

        /// <summary>
        /// Set this property's scan method: "QR", "NFC", "RFID", or empty to follow the company default. The property admin can change
        /// their own property only; the company's Ops admin (who opens any property's admin area with their own login) can change any.
        /// </summary>
        [HttpPost("/nanosec/{company}/{slug}/security/checkpoints/scan-method")]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> PaSetScanMethod(string slug, int propertyId, string? scanMethod)
        {
            var (c, fail) = await PaAsync(slug, "security-checkpoints", "Checkpoints");
            if (c == null) return fail!;
            var back = $"/security/checkpoints?propertyId={propertyId}#scan-method";
            var ids = c.PropertyIds;
            var property = ids.Contains(propertyId) ? await _db.Properties.FirstOrDefaultAsync(x => x.Id == propertyId && x.OrganizationId == c.OrgId) : null;
            if (property == null)
            {
                PaAudit(c, "Scan Method Change Refused", $"Tried to change the scan method of property {propertyId}, which is not theirs.");
                await _db.SaveChangesAsync();
                return PaBack(c, "/security/checkpoints", err: "You can only change the scan method of your own property.");
            }
            var choice = string.IsNullOrWhiteSpace(scanMethod) ? null : ScanMethods.CleanChoice(scanMethod);
            if (!string.IsNullOrWhiteSpace(scanMethod) && choice == null)
                return PaBack(c, back, err: "Choose QR code, NFC tap, Handheld scanner (RFID), or the company default.");
            var company = await ScanMethods.CompanyDefaultAsync(_db, c.OrgId);
            var before = ScanMethods.CleanChoice(property.ScanMethod);
            if (before == choice) return PaBack(c, back, ok: "No change.");
            property.ScanMethod = choice;
            string Name(string? m) => m == null ? $"company default ({ScanMethods.ChoiceLabel(company)})" : ScanMethods.ChoiceLabel(m);
            AuditTrail.Add(_db, "Property portal", "Property Scan Method Changed", DisplayName(c.U), $"{property.Name}: scan method changed from {Name(before)} to {Name(choice)}.", "Success", c.OrgId, property.Id);
            await _db.SaveChangesAsync();
            return PaBack(c, back, ok: $"Guards at {property.Name} now check checkpoints by {ScanMethods.ChoiceLabel(choice ?? company)}.");
        }

        /// <summary>
        /// Link a card, fob or tag to a checkpoint of this property (or replace one with replaceTagId). Open to the property admin of
        /// this property and to the company's Ops admin (who opens any property's admin area with their own login). The UID comes from
        /// Web NFC on the phone or from a USB reader typing into the box; it must not be active anywhere else in the company.
        /// </summary>
        [HttpPost("/nanosec/{company}/{slug}/security/checkpoints/{id:int}/tags")]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> PaLinkCheckpointTag(string slug, int id, string? uid, string? technology, string? form, string? label, int? replaceTagId = null)
        {
            var (c, fail) = await PaAsync(slug, "security-checkpoints", "Checkpoints");
            if (c == null) return fail!;
            var ids = c.PropertyIds;
            var cp = await _db.PatrolCheckpoints.IgnoreQueryFilters().FirstOrDefaultAsync(x => x.Id == id && x.OrganizationId == c.OrgId && ids.Contains(x.PropertyId));
            if (cp == null)
            {
                PaAudit(c, "Card Or Fob Link Refused", $"Checkpoint {id} is not on this property.");
                await _db.SaveChangesAsync();
                return PaBack(c, "/security/checkpoints", err: "Checkpoint not found at this property.");
            }
            var back = $"/security/checkpoints?propertyId={cp.PropertyId}#cp-card-{cp.Id}";
            var r = await ScanMethods.LinkAsync(_db, cp, uid, technology, form, label, DisplayName(c.U), replaceTagId);
            if (!r.Ok) return PaBack(c, back, err: r.Message);
            if (r.Replaced != null)
                PaAudit(c, "Card Or Fob Replaced", $"{ScanMethods.Describe(r.Replaced)} replaced by {ScanMethods.Describe(r.Tag!)} on checkpoint '{cp.Name}'.");
            else
                PaAudit(c, "Card Or Fob Linked", $"{ScanMethods.Describe(r.Tag!)} linked to checkpoint '{cp.Name}'.");
            try { await _db.SaveChangesAsync(); }
            catch (DbUpdateException)
            {
                // Two people linking the same card at the same moment: the unique index keeps only one.
                return PaBack(c, back, err: "This card or fob was just linked somewhere else. Reload and check.");
            }
            var flags = await ScanMethods.FlagsAsync(_db, c.OrgId, cp.PropertyId);
            var note = flags.Allows(r.Tag!.Technology) ? "" : $" Note: this property's scan method is {flags.Label}, so guards cannot use this {r.Tag.Technology} {r.Tag.Form.ToLowerInvariant()} until the property's scan method is changed to match.";
            return PaBack(c, back, ok: r.Message + note);
        }

        /// <summary>Remove a card / fob / tag from a checkpoint of this property. The row is kept switched off for history.</summary>
        [HttpPost("/nanosec/{company}/{slug}/security/checkpoints/{id:int}/tags/{tagId:int}/remove")]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> PaUnlinkCheckpointTag(string slug, int id, int tagId, string? reason)
        {
            var (c, fail) = await PaAsync(slug, "security-checkpoints", "Checkpoints");
            if (c == null) return fail!;
            var ids = c.PropertyIds;
            var cp = await _db.PatrolCheckpoints.IgnoreQueryFilters().AsNoTracking().FirstOrDefaultAsync(x => x.Id == id && x.OrganizationId == c.OrgId && ids.Contains(x.PropertyId));
            var tag = cp == null ? null : await _db.RfidTags.IgnoreQueryFilters()
                .FirstOrDefaultAsync(t => t.Id == tagId && t.OrganizationId == c.OrgId && t.PatrolCheckpointId == cp.Id && t.IsActive);
            if (cp == null || tag == null) return PaBack(c, "/security/checkpoints", err: "That card or fob is not linked to a checkpoint here.");
            var why = string.Equals(reason, "lost", StringComparison.OrdinalIgnoreCase) ? "Lost" : "Removed from checkpoint";
            ScanMethods.Deactivate(tag, DisplayName(c.U), why);
            PaAudit(c, "Card Or Fob Unlinked", $"{ScanMethods.Describe(tag)} removed from checkpoint '{cp.Name}' ({why.ToLowerInvariant()}).");
            await _db.SaveChangesAsync();
            return PaBack(c, $"/security/checkpoints?propertyId={cp.PropertyId}#cp-card-{cp.Id}", ok: $"{ScanMethods.Describe(tag)} removed from {cp.Name}.");
        }

        [HttpPost("/nanosec/{company}/{slug}/security/checkpoints")]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> PaSaveCheckpoint(string slug, int? id, int propertyId, string? name, string? description, int sortOrder,
            string? latitude, string? longitude, int radiusMeters = 30, bool isActive = false,
            int[]? routeIds = null)
        {
            var (c, fail) = await PaAsync(slug, "security-checkpoints", "Checkpoints");
            if (c == null) return fail!;
            var property = c.Properties.FirstOrDefault(s => s.Id == propertyId);
            if (property == null) return PaBack(c, "/security/checkpoints", err: "Choose this property.");
            var back = $"/security/checkpoints?propertyId={propertyId}";
            name = (name ?? "").Trim();
            if (name.Length == 0) return PaBack(c, back, err: "Checkpoint name is required.");
            // Map fields are posted only by the company-admin form. A name/QR save from a form that does not include them must leave the position alone.
            var canMap = User.IsInRole("Admin") && Request.HasFormContentType && Request.Form.ContainsKey("latitude");
            double? lat = double.TryParse(latitude, NumberStyles.Float, CultureInfo.InvariantCulture, out var la) ? la : null;
            double? lng = double.TryParse(longitude, NumberStyles.Float, CultureInfo.InvariantCulture, out var lo) ? lo : null;
            if (canMap && (lat.HasValue != lng.HasValue || lat is < -90 or > 90 || lng is < -180 or > 180))
                return PaBack(c, back, err: "Enter both latitude and longitude (or leave both empty).");
            PatrolCheckpoint? cp;
            if (id.HasValue)
            {
                cp = await _db.PatrolCheckpoints.FirstOrDefaultAsync(x => x.Id == id && x.PropertyId == propertyId);
                if (cp == null) return PaBack(c, back, err: "Checkpoint not found on this property.");
                cp.IsActive = isActive;
            }
            else
            {
                cp = new PatrolCheckpoint { PropertyId = property.Id, OrganizationId = property.OrganizationId, Token = await PatrolService.UniqueTokenAsync(_db), IsActive = true, CreatedAt = DateTime.UtcNow };
                _db.PatrolCheckpoints.Add(cp);
            }
            cp.Name = EmergencyExitService.Trunc(name, 150);
            cp.Description = string.IsNullOrWhiteSpace(description) ? null : EmergencyExitService.Trunc(description.Trim(), 500);
            cp.SortOrder = sortOrder;
            if (canMap)
            {
                cp.Latitude = lat; cp.Longitude = lng;
                cp.RadiusMeters = Math.Clamp(radiusMeters, 5, 1000);
            }
            await _db.SaveChangesAsync();
            var routeNote = "";
            var addedTo = await PatrolPostLinks.AddToRoutesAsync(_db, cp, routeIds);
            if (addedTo > 0) routeNote = $" Added to {addedTo} route(s)."; else if (!id.HasValue) routeNote = " It is not on any route yet: add it to a route so it gets scanned.";
            PaAudit(c, id.HasValue ? "Patrol Checkpoint Updated" : "Patrol Checkpoint Added", $"{cp.Name} at {property.Name}{(addedTo > 0 ? $"; added to {addedTo} route(s)" : "")}.");
            await _db.SaveChangesAsync();
            return PaBack(c, back, ok: (id.HasValue ? $"Checkpoint '{cp.Name}' saved." : $"Checkpoint '{cp.Name}' added. Print its QR code from the QR sheet.") + routeNote);
        }

        [HttpPost("/nanosec/{company}/{slug}/security/checkpoints/{id:int}/delete")]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> PaDeleteCheckpoint(string slug, int id)
        {
            var (c, fail) = await PaAsync(slug, "security-checkpoints", "Checkpoints");
            if (c == null) return fail!;
            var ids = c.PropertyIds;
            var cp = await _db.PatrolCheckpoints.FirstOrDefaultAsync(x => x.Id == id && ids.Contains(x.PropertyId));
            if (cp == null) return PaBack(c, "/security/checkpoints", err: "Checkpoint not found at this property.");
            var back = $"/security/checkpoints?propertyId={cp.PropertyId}";
            if (cp.HasGps && !User.IsInRole("Admin"))
                return PaBack(c, back, err: "Only a company admin can remove a mapped checkpoint.");
            if (await _db.PatrolScans.AnyAsync(s => s.PatrolCheckpointId == id))
            {
                cp.IsActive = false;
                PaAudit(c, "Patrol Checkpoint Switched Off", $"{cp.Name}.");
                await _db.SaveChangesAsync();
                return PaBack(c, back, ok: $"'{cp.Name}' has patrol history, so it was switched off instead of deleted.");
            }
            await PatrolPostLinks.DeletedAsync(_db, cp); // clears the legacy "located at" link (the post itself is left alone)
            _db.PatrolRouteCheckpoints.RemoveRange(_db.PatrolRouteCheckpoints.Where(l => l.PatrolCheckpointId == id));
            _db.PatrolCheckpoints.Remove(cp);
            PaAudit(c, "Patrol Checkpoint Deleted", $"{cp.Name}.");
            await _db.SaveChangesAsync();
            return PaBack(c, back, ok: $"Checkpoint '{cp.Name}' deleted.");
        }

        [HttpGet("/nanosec/{company}/{slug}/security/qr")]
        public async Task<IActionResult> PaQrSheet(string slug, int propertyId)
        {
            var (c, fail) = await PaAsync(slug, "security-checkpoints", "QR sheet");
            if (c == null) return fail!;
            var property = c.Properties.FirstOrDefault(s => s.Id == propertyId);
            if (property == null) return PaBack(c, "/security/checkpoints", err: "Choose this property.");
            var vm = Vm(c);
            vm.Property = property;
            var cps = await _db.PatrolCheckpoints.AsNoTracking().Where(x => x.PropertyId == propertyId && x.IsActive).OrderBy(x => x.SortOrder).ThenBy(x => x.Name).ToListAsync();
            foreach (var cp in cps) vm.QrItems.Add((cp, PatrolService.QrDataUri(PatrolService.ScanUrl(Request, cp.Token), 8)));
            vm.CheckpointPosts = await PatrolPostLinks.PostsByCheckpointAsync(_db, cps.Select(x => x.Id));
            return View("Admin/QrSheet", vm);
        }

        [HttpGet("/nanosec/{company}/{slug}/security/routes")]
        public async Task<IActionResult> PaRoutes(string slug, int? propertyId)
        {
            var (c, fail) = await PaAsync(slug, "security-routes", "Patrol routes");
            if (c == null) return fail!;
            var vm = Vm(c);
            vm.Property = PickProperty(c, propertyId);
            if (vm.Property != null)
            {
                vm.Checkpoints = await _db.PatrolCheckpoints.AsNoTracking().Where(x => x.PropertyId == vm.Property.Id).OrderBy(x => x.SortOrder).ThenBy(x => x.Name).ToListAsync();
                vm.Routes = await _db.PatrolRoutes.AsNoTracking().Include(r => r.Checkpoints).Where(r => r.PropertyId == vm.Property.Id).OrderBy(r => r.Name).ToListAsync();
                // Details panel + status card: allocated guards and recent rounds (read-only).
                vm.RouteGuardIds = await PatrolAllocation.RouteGuardMapAsync(_db, vm.Routes);
                var tiedForNames = await PatrolAllocation.TiedGuardsAsync(_db, vm.Property.OrganizationId, vm.Property.Id);
                vm.GuardNames = tiedForNames.ToDictionary(g => g.Id, GuardIdentity.CanonicalId);
                var extraGuardIds = vm.RouteGuardIds.Values.SelectMany(v => v).Where(i => !vm.GuardNames.ContainsKey(i)).Distinct().ToList();
                if (extraGuardIds.Count > 0)
                    foreach (var u in await _db.Users.IgnoreQueryFilters().AsNoTracking().Where(u => extraGuardIds.Contains(u.Id)).ToListAsync()) vm.GuardNames[u.Id] = GuardIdentity.CanonicalId(u);
                vm.RecentRounds = await _db.PatrolRounds.AsNoTracking().Where(r => r.PropertyId == vm.Property.Id)
                    .OrderByDescending(r => r.ScheduledFor ?? r.StartedAt).Take(60).ToListAsync();
            }
            return View("Admin/Routes", vm);
        }

        [HttpPost("/nanosec/{company}/{slug}/security/routes")]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> PaSaveRoute(string slug, int? id, int propertyId, string? name, int allowedMinutes = 30, bool isActive = false, int[]? cpIds = null)
        {
            var (c, fail) = await PaAsync(slug, "security-routes", "Patrol routes");
            if (c == null) return fail!;
            var property = c.Properties.FirstOrDefault(s => s.Id == propertyId);
            if (property == null) return PaBack(c, "/security/routes", err: "Choose this property.");
            var back = $"/security/routes?propertyId={propertyId}";
            name = (name ?? "").Trim();
            if (name.Length == 0) return PaBack(c, back, err: "Route name is required.");
            var propertyCps = await _db.PatrolCheckpoints.Where(x => x.PropertyId == propertyId).ToDictionaryAsync(x => x.Id, x => x.SortOrder);
            var chosen = (cpIds ?? Array.Empty<int>()).Where(propertyCps.ContainsKey).Distinct().ToList();
            if (chosen.Count == 0) return PaBack(c, back, err: "Tick at least one checkpoint for the route.");
            PatrolRoute? route;
            if (id.HasValue)
            {
                route = await _db.PatrolRoutes.Include(r => r.Checkpoints).FirstOrDefaultAsync(r => r.Id == id && r.PropertyId == propertyId);
                if (route == null) return PaBack(c, back, err: "Route not found on this property.");
                route.IsActive = isActive;
            }
            else
            {
                // New routes start on the existing default schedule (every 2 h, any shift); change it on Patrol schedule.
                route = new PatrolRoute
                {
                    PropertyId = property.Id, OrganizationId = property.OrganizationId, IsActive = true, Shift = "Any",
                    FrequencyMode = "Interval", IntervalHours = 2, AnchorTime = TimeSpan.Zero, CreatedAt = DateTime.UtcNow
                };
                _db.PatrolRoutes.Add(route);
            }
            route.Name = EmergencyExitService.Trunc(name, 150);
            route.AllowedMinutes = Math.Clamp(allowedMinutes, 5, 600);
            var ordered = chosen
                .Select(cid => (Id: cid, Ord: int.TryParse(Request.Form[$"order_{cid}"], out var o) ? o : propertyCps[cid]))
                .OrderBy(x => x.Ord).ThenBy(x => x.Id).ToList();
            var oldLinks = route.Checkpoints.ToList();
            _db.PatrolRouteCheckpoints.RemoveRange(oldLinks);
            route.Checkpoints.Clear();
            // Delete the old links before inserting the same checkpoint again (unique index on route + checkpoint).
            if (oldLinks.Count > 0) await _db.SaveChangesAsync();
            var n = 1;
            foreach (var x in ordered) route.Checkpoints.Add(new PatrolRouteCheckpoint { PatrolCheckpointId = x.Id, Order = n++ });
            await _db.SaveChangesAsync();
            PaAudit(c, id.HasValue ? "Patrol Route Updated" : "Patrol Route Added", $"{route.Name} at {property.Name}; {ordered.Count} checkpoint(s).");
            await _db.SaveChangesAsync();
            return PaBack(c, back, ok: $"Route '{route.Name}' saved." + (id.HasValue ? "" : " Set when it is patrolled on Patrol schedule."));
        }

        [HttpPost("/nanosec/{company}/{slug}/security/routes/{id:int}/delete")]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> PaDeleteRoute(string slug, int id)
        {
            var (c, fail) = await PaAsync(slug, "security-routes", "Patrol routes");
            if (c == null) return fail!;
            var ids = c.PropertyIds;
            var route = await _db.PatrolRoutes.FirstOrDefaultAsync(r => r.Id == id && ids.Contains(r.PropertyId));
            if (route == null) return PaBack(c, "/security/routes", err: "Route not found at this property.");
            var back = $"/security/routes?propertyId={route.PropertyId}";
            if (await _db.PatrolRounds.AnyAsync(r => r.PatrolRouteId == id && r.Status == PatrolService.InProgress))
                return PaBack(c, back, err: "A patrol on this route is in progress. Wait for it to finish, or switch the route off.");
            await _db.PatrolRounds.Where(r => r.PatrolRouteId == id).ExecuteUpdateAsync(u => u.SetProperty(r => r.PatrolRouteId, (int?)null));
            _db.PatrolRouteCheckpoints.RemoveRange(_db.PatrolRouteCheckpoints.Where(l => l.PatrolRouteId == id));
            _db.PatrolRoutes.Remove(route);
            PaAudit(c, "Patrol Route Deleted", $"{route.Name}.");
            await _db.SaveChangesAsync();
            return PaBack(c, back, ok: $"Route '{route.Name}' deleted. Its patrol history is kept.");
        }

        [HttpGet("/nanosec/{company}/{slug}/security/schedule")]
        public async Task<IActionResult> PaSchedule(string slug)
        {
            var (c, fail) = await PaAsync(slug, "security-schedule", "Patrol schedule");
            if (c == null) return fail!;
            var vm = Vm(c);
            var ids = c.PropertyIds;
            vm.Routes = ids.Count == 0 ? new() : await _db.PatrolRoutes.AsNoTracking().Include(r => r.Property).Include(r => r.Checkpoints)
                .Where(r => ids.Contains(r.PropertyId)).OrderBy(r => r.Property!.Name).ThenBy(r => r.Name).ToListAsync();
            vm.PropertyShifts = await ShiftResolver.PropertyShiftsAsync(_db, c.OrgId, c.P.Id);
            vm.TiedGuards = await TiedGuardsAsync(c);
            vm.GuardNames = vm.TiedGuards.ToDictionary(g => g.Id, GuardIdentity.CanonicalId);
            vm.RouteGuardIds = await PatrolAllocation.RouteGuardMapAsync(_db, vm.Routes);
            var clock = await PatrolService.ClockAsync(_db, c.OrgId);
            var now = DateTime.UtcNow;
            var fromUtc = OpsSupport.TodayUtcStartEat();
            var routeIds = vm.Routes.Select(r => r.Id).ToList();
            var today = await _db.PatrolRounds.AsNoTracking()
                .Where(r => r.PatrolRouteId != null && routeIds.Contains(r.PatrolRouteId.Value) && (r.StartedAt >= fromUtc || r.ScheduledFor >= fromUtc))
                .Select(r => new { r.PatrolRouteId, r.Status }).ToListAsync();
            foreach (var r in vm.Routes)
            {
                vm.NextRound[r.Id] = r.IsActive ? PatrolService.NextSlot(r, clock, now) : null;
                var mine = today.Where(x => x.PatrolRouteId == r.Id).ToList();
                vm.RoundsToday[r.Id] = (mine.Count(x => x.Status is PatrolService.Completed or PatrolService.Late), mine.Count(x => x.Status == PatrolService.Missed));
            }
            return View("Admin/Schedule", vm);
        }

        [HttpPost("/nanosec/{company}/{slug}/security/schedule/{id:int}")]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> PaSaveSchedule(string slug, int id, string? shift, int[]? days, string? frequencyMode, int? intervalHours,
            string? anchorTime, string? fixedTimes, int[]? guardIds, string? startDate, string? endDate)
        {
            var (c, fail) = await PaAsync(slug, "security-schedule", "Patrol schedule");
            if (c == null) return fail!;
            var ids = c.PropertyIds;
            var route = await _db.PatrolRoutes.FirstOrDefaultAsync(r => r.Id == id && ids.Contains(r.PropertyId));
            if (route == null) return PaBack(c, "/security/schedule", err: "Route not found at this property.");
            var back = $"/security/schedule#route-{id}";

            int? shiftDefId = null;
            var shiftName = "Any";
            if (shift is "Day" or "Night") shiftName = shift;
            else if (shift != null && shift.StartsWith("ps:") && int.TryParse(shift[3..], out var psId))
            {
                if (!await _db.ShiftDefinitions.AnyAsync(s => s.Id == psId && s.OrganizationId == c.OrgId && s.PropertyId == c.P.Id))
                    return PaBack(c, back, err: "Choose one of this property's shifts.");
                shiftDefId = psId;
            }
            if ((days?.Length ?? 0) == 0) return PaBack(c, back, err: "Tick at least one day.");
            var mask = 0;
            foreach (var d in days!) if (d is >= 0 and <= 6) mask |= 1 << d;
            if (mask == PatrolService.AllDaysMask) mask = 0;
            var mode = frequencyMode == "Fixed" ? "Fixed" : "Interval";
            var times = PatrolService.ParseTimes(fixedTimes);
            if (mode == "Fixed" && times.Count == 0) return PaBack(c, back, err: "Add at least one fixed time, e.g. 08:00, 12:00, 22:00.");
            var routeProperty = c.Properties.FirstOrDefault(p => p.Id == route.PropertyId);
            if (routeProperty == null) return PaBack(c, back, err: "Route not found at this property.");
            DateTime? sd = DateTime.TryParseExact(startDate, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var s1) ? s1.Date : null;
            DateTime? ed = DateTime.TryParseExact(endDate, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var e1) ? e1.Date : null;
            if (sd.HasValue && ed.HasValue && ed < sd) return PaBack(c, back, err: "The end date is before the start date.");

            route.Shift = shiftName;
            route.ShiftDefinitionId = shiftDefId;
            route.DaysOfWeek = mask;
            route.FrequencyMode = mode;
            route.IntervalHours = Math.Clamp(intervalHours ?? 2, 1, 24);
            route.AnchorTime = TryTime(anchorTime, out var at) ? at : TimeSpan.Zero;
            if (mode == "Fixed" || times.Count > 0) route.FixedTimes = times.Count == 0 ? null : string.Join(",", times.Select(t => t.ToString(@"hh\:mm")));
            route.StartDate = sd;
            route.EndDate = ed;
            // Guards on the route: none ticked = any guard on duty at the property may run it; the first guard is mirrored on AssignedGuardUserId.
            var alloc = await PatrolAllocation.SetRouteGuardsAsync(_db, route, routeProperty, guardIds, DisplayName(c.U));
            PaAudit(c, "Patrol Schedule Updated", $"{route.Name}: {PatrolService.ScheduleLabel(route)}; guards: {alloc.Added} added, {alloc.Removed} removed");
            await _db.SaveChangesAsync();
            return PaBack(c, back, ok: $"Schedule for '{route.Name}' saved: {PatrolService.ScheduleLabel(route)}." + (alloc.Rejected > 0 ? $" {alloc.Rejected} guard(s) skipped: only guards working at this property can be allocated." : ""));
        }

        // ===================================================================================== 6b. Security posts + guards stationed at them
        [HttpGet("/nanosec/{company}/{slug}/security/posts")]
        public async Task<IActionResult> PaPosts(string slug, int? propertyId)
        {
            var (c, fail) = await PaAsync(slug, "security-posts", "Security posts");
            if (c == null) return fail!;
            var vm = Vm(c);
            vm.Property = PickProperty(c, propertyId);
            if (vm.Property != null)
            {
                vm.Posts = await _db.SecurityPosts.AsNoTracking().Where(p => p.PropertyId == vm.Property.Id).OrderByDescending(p => p.IsActive).ThenBy(p => p.SortOrder).ThenBy(p => p.Name).ToListAsync();
                vm.PostGuardIds = await PatrolAllocation.PostGuardMapAsync(_db, vm.Posts);
                vm.PostGuardShifts = await PatrolAllocation.PostGuardShiftMapAsync(_db, vm.Posts);
                vm.Checkpoints = await _db.PatrolCheckpoints.AsNoTracking().Where(x => x.PropertyId == vm.Property.Id).ToListAsync();
                var tied = await PatrolAllocation.TiedGuardsAsync(_db, vm.Property.OrganizationId, vm.Property.Id);
                vm.TiedGuards = tied;
                vm.GuardNames = tied.ToDictionary(g => g.Id, GuardIdentity.CanonicalId);
                // guards already on a post but no longer tied still need a name so they can be removed
                var extra = vm.PostGuardIds.Values.SelectMany(v => v).Where(i => !vm.GuardNames.ContainsKey(i)).Distinct().ToList();
                if (extra.Count > 0)
                    foreach (var u in await _db.Users.IgnoreQueryFilters().AsNoTracking().Where(u => extra.Contains(u.Id)).ToListAsync()) vm.GuardNames[u.Id] = GuardIdentity.CanonicalId(u);
            }
            return View("Admin/Posts", vm);
        }

        /// <summary>Clears a post's legacy read-only "Located at checkpoint" reference. The post and the checkpoint are both kept.</summary>
        [HttpPost("/nanosec/{company}/{slug}/security/posts/{id:int}/unlink")]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> PaUnlinkPost(string slug, int id)
        {
            var (c, fail) = await PaAsync(slug, "security-posts", "Security posts");
            if (c == null) return fail!;
            var ids = c.PropertyIds;
            var post = await _db.SecurityPosts.FirstOrDefaultAsync(p => p.Id == id && ids.Contains(p.PropertyId));
            if (post == null) return PaBack(c, "/security/posts", err: "Post not found at this property.");
            var back = $"/security/posts?propertyId={post.PropertyId}";
            var cpName = post.PatrolCheckpointId is int lc ? await _db.PatrolCheckpoints.Where(x => x.Id == lc).Select(x => x.Name).FirstOrDefaultAsync() : null;
            if (!PatrolPostLinks.Unlink(post)) return PaBack(c, back, err: $"'{post.Name}' is not linked to a checkpoint.");
            PaAudit(c, "Security Post Unlinked", $"{post.Name} is no longer located at checkpoint '{cpName}'.");
            await _db.SaveChangesAsync();
            return PaBack(c, back, ok: $"'{post.Name}' unlinked from checkpoint '{cpName}'.");
        }

        /// <summary>Add a post (posts and checkpoints are separate) or save an existing one: instructions, shift, on/off and the guards stationed there.</summary>
        [HttpPost("/nanosec/{company}/{slug}/security/posts")]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> PaSavePost(string slug, int? id, int propertyId, string? name, string? instructions, string? shift, bool isActive = false, int[]? guardIds = null, int[]? dayGuardIds = null, int[]? nightGuardIds = null)
        {
            var (c, fail) = await PaAsync(slug, "security-posts", "Security posts");
            if (c == null) return fail!;
            var property = c.Properties.FirstOrDefault(s => s.Id == propertyId);
            if (property == null) return PaBack(c, "/security/posts", err: "Choose this property.");
            var back = $"/security/posts?propertyId={propertyId}";
            var instr = string.IsNullOrWhiteSpace(instructions) ? null : EmergencyExitService.Trunc(instructions.Trim(), 1000);
            SecurityPost? post;
            if (id.HasValue)
            {
                post = await _db.SecurityPosts.FirstOrDefaultAsync(p => p.Id == id && p.PropertyId == propertyId);
                if (post == null) return PaBack(c, back, err: "Post not found on this property.");
                name = (name ?? "").Trim();
                if (name.Length == 0) return PaBack(c, back, err: "Post name is required.");
                post.Name = EmergencyExitService.Trunc(name, 120);
                post.Instructions = instr;
                post.Shift = PatrolPostLinks.NormalizeShift(shift);
                post.IsActive = isActive;
            }
            else
            {
                name = (name ?? "").Trim();
                if (name.Length == 0) return PaBack(c, back, err: "Post name is required.");
                post = new SecurityPost { OrganizationId = property.OrganizationId, PropertyId = property.Id, Name = EmergencyExitService.Trunc(name, 120), Instructions = instr, Shift = PatrolPostLinks.NormalizeShift(shift), IsActive = true };
                _db.SecurityPosts.Add(post);
                await _db.SaveChangesAsync();
            }
            var r = Request.Form.ContainsKey("shiftGuards")
                ? await PatrolAllocation.SetPostGuardsAsync(_db, post, property, dayGuardIds, nightGuardIds, DisplayName(c.U))
                : await PatrolAllocation.SetPostGuardsAsync(_db, post, property, guardIds, DisplayName(c.U));
            PaAudit(c, id.HasValue ? "Security Post Updated" : "Security Post Added", $"{post.Name}; guards: {r.Added} added, {r.Removed} removed.");
            await _db.SaveChangesAsync();
            return PaBack(c, back, ok: $"Post '{post.Name}' saved." + (r.Rejected > 0 ? $" {r.Rejected} guard(s) skipped: only guards working at this property can be stationed here." : ""));
        }    }
}
