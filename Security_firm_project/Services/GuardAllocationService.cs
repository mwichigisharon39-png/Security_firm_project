using System.Security.Claims;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using Security_firm_project.Data;
using Security_firm_project.Models;

namespace Security_firm_project.Services
{
    /// <summary>
    /// Guard allocation for one property: required vs allocated vs checked-in per shift, allocation board (via <see cref="ShiftRoster"/>),
    /// "request more guards" workflow (<see cref="GuardShiftRequest"/>), requirement editing (<see cref="PropertyShiftRequirement"/>) and a
    /// missing &amp; cover summary derived only from existing data (ShiftAssignment vs Attendance, late grace, Guard Cover OB entries, handover Covered).
    /// Used by the property portal, supervisor and ops pages (one shared partial renders all of them).
    /// </summary>
    public static class GuardAllocationService
    {
        public const string Requested = "Requested", Approved = "Approved", Fulfilled = "Fulfilled", Declined = "Declined", Cancelled = "Cancelled";
        /// <summary>NAN-11: fewer guards sent than requested (stays open); Closed = every temporary guard returned or kept.</summary>
        public const string PartiallyFulfilled = "Partially fulfilled", Closed = "Closed";
        /// <summary>NAN-11 requests carry no shift: the supervisor assigns shifts and posts after the guards arrive.</summary>
        public const string AnyShift = "Any";
        public const string Returned = "Returned", Kept = "Kept";
        public static readonly string[] OpenStatuses = { Requested, Approved, PartiallyFulfilled };
        public static bool IsOpen(string s) => s == Requested || s == Approved || s == PartiallyFulfilled;
        public static bool IsNewStyle(GuardShiftRequest r) => string.Equals(r.ShiftName, AnyShift, StringComparison.OrdinalIgnoreCase);
        /// <summary>"Permanent", "Temporary until 15 Dec 2026", or for older requests "Day · 24–30 Nov".</summary>
        public static string PeriodText(GuardShiftRequest r) => IsNewStyle(r)
            ? (r.IsPermanent ? "Permanent" : r.EndDate is DateTime e ? $"Temporary until {e:dd MMM yyyy}" : "Temporary")
            : $"{r.ShiftName} · {Range(r)}" + (r.IsPermanent ? " · permanent" : "");
        /// <summary>Human description used in notifications / audit text instead of the request number.</summary>
        public static string Describe(GuardShiftRequest r, string propertyName) => $"{propertyName}: {r.ExtraGuards} guard(s), {PeriodText(r)}";
        public const string NotifType = "GuardShiftRequest";
        public const string BellType = "GuardShiftRequested";
        public static readonly string[] DayTypes = { "Weekday", "Weekend", "Holiday" };
        public static readonly string[] Sources = { "Supervisor", "PropertyAdmin", "Client" };

        // ------------------------------------------------------------------ view model
        public sealed class Cell
        {
            public DateTime Date { get; set; }
            public string Shift { get; set; } = "";
            public TimeSpan Start { get; set; }
            public TimeSpan End { get; set; }
            public int Base { get; set; }
            public int Extra { get; set; }
            public int Required => Base + Extra;
            public int Allocated { get; set; }
            public int CheckedIn { get; set; }
            public int Short => Math.Max(0, Required - Allocated);
            public bool HasSlot { get; set; }
        }

        public sealed class RosterRow
        {
            public ShiftAssignment A { get; set; } = null!;
            public string Name { get; set; } = "";
            /// <summary>Upcoming | CheckedIn | Late | Missing</summary>
            public string State { get; set; } = "Upcoming";
            public DateTime? CheckInEat { get; set; }
            public int? LateMinutes { get; set; }
        }

        public sealed class SlotBoard
        {
            public ShiftRoster.SlotInfo Slot { get; set; } = null!;
            public Cell Cell { get; set; } = null!;
            public List<RosterRow> Rows { get; set; } = new();
            public List<ShiftRoster.GuardStatus> Selectable { get; set; } = new();
            public List<ShiftRoster.GuardStatus> Blocked { get; set; } = new();
        }

        public sealed class MissingRow
        {
            public string PropertyName { get; set; } = "";
            public DateTime Date { get; set; }
            public string Shift { get; set; } = "";
            public string GuardName { get; set; } = "";
            /// <summary>Missing | Late</summary>
            public string Result { get; set; } = "Missing";
            public int? LateMinutes { get; set; }
            public string? CoverGuard { get; set; }
            public string? CoveredBy { get; set; }
            public DateTime? CoveredAtEat { get; set; }
            public DateTime? CoverCheckInEat { get; set; }
            public int? GapMinutes { get; set; }
            public bool Covered => CoverGuard != null;
        }

        public sealed class HandoverGap
        {
            public string PropertyName { get; set; } = "";
            public DateTime Date { get; set; }
            public string Shift { get; set; } = "";
            public string Outgoing { get; set; } = "";
            public DateTime? CoveredAtEat { get; set; }
            public int? TimeToCoverMinutes { get; set; }
        }

        public sealed class MissingKpi { public int Slots, Attended, Late, Missing, Covered, Uncovered; }

        public sealed class ReqRow { public GuardShiftRequest R { get; set; } = null!; public string PropertyName { get; set; } = ""; public int Allocated, Required, Sent; public bool NewStyle => IsNewStyle(R); public int Remaining => Math.Max(0, R.ExtraGuards - Sent); }

        /// <summary>A guard Ops can send: unassigned (AssignedPropertyId null), or in the fallback a free guard not on shift (moves from CurrentProperty).</summary>
        public sealed class PoolGuard { public int UserId { get; set; } public string Name { get; set; } = ""; public string? CurrentProperty { get; set; } public bool WillMove { get; set; } }
        public sealed class Pool { public bool Fallback { get; set; } public List<PoolGuard> Guards { get; set; } = new(); public int HiddenBusy { get; set; } }

        /// <summary>Temporary request whose end date is tomorrow or earlier with guards still on loan (Ops "Temporary guards due back").</summary>
        public sealed class DueGuard { public GuardShiftRequestGuard L { get; set; } = null!; public string Name { get; set; } = ""; public string? CameFrom { get; set; } public bool StillHere { get; set; } }
        public sealed class DueRow { public GuardShiftRequest R { get; set; } = null!; public string PropertyName { get; set; } = ""; public List<DueGuard> Guards { get; set; } = new(); }

        /// <summary>Guard received from a request who has no post at the property yet (supervisor "Assign shift &amp; post").</summary>
        public sealed class ReceivedGuard { public int UserId { get; set; } public string Name { get; set; } = ""; public string Period { get; set; } = ""; public DateTime AssignedAt { get; set; } }

        public sealed class OverviewRow
        {
            public Property Property { get; set; } = null!; public List<Cell> Cells { get; set; } = new(); public int OpenRequests { get; set; }
            public int Required => Cells.Sum(c => c.Required); public int Allocated => Cells.Sum(c => c.Allocated); public int Short => Cells.Sum(c => c.Short); public int CheckedIn => Cells.Sum(c => c.CheckedIn);
            /// <summary>ok = fully allocated, warn = partly, bad = nobody allocated.</summary>
            public string Status => Short == 0 ? "ok" : (Allocated > 0 ? "warn" : "bad");
        }

        public sealed class Vm
        {
            // inputs set by the host page
            public string Host { get; set; } = "portal";           // portal | supervisor | ops
            public Property Property { get; set; } = null!;
            public List<Property> Properties { get; set; } = new();  // selector (supervisor / ops)
            public DateTime Date { get; set; }
            public string Tab { get; set; } = "summary";           // summary | allocate | requests | missing
            public bool Cross { get; set; }
            public bool AllowCross { get; set; }
            public bool CanRequest { get; set; }
            public bool CanManageRequests { get; set; }
            public bool CanEditRequirements { get; set; }
            public bool OrgWideRequests { get; set; }
            /// <summary>Supervisor / Ops with no property chosen: Summary, Requests and Missing &amp; cover cover all (in-scope) properties.</summary>
            public bool AllMode { get; set; }
            /// <summary>Property list on the left (supervisor / ops with more than one property).</summary>
            public bool ShowSidebar => Host != "portal" && Properties.Count > 1;
            public IReadOnlyCollection<int>? ScopePropertyIds { get; set; }
            public bool HasPropertyShifts { get; set; }
            public string? ClientName { get; set; }
            public string? StatusFilter { get; set; }
            public DateTime? MissFrom { get; set; }
            public DateTime? MissTo { get; set; }
            public string PageUrl { get; set; } = "";
            public string PostUrlFormat { get; set; } = "";
            public string? Ok { get; set; }
            public string? Err { get; set; }
            public string Actor { get; set; } = "";
            // outputs
            public DateTime WeekStart { get; set; }
            public List<DateTime> Days { get; set; } = new();
            public List<string> ShiftNames { get; set; } = new();
            public Dictionary<(DateTime, string), Cell> Grid { get; set; } = new();
            public List<SlotBoard> Board { get; set; } = new();
            public List<PropertyShiftRequirement> RequirementRows { get; set; } = new();
            public Dictionary<(string, string), int> RequirementNow { get; set; } = new();
            public List<ReqRow> Requests { get; set; } = new();
            public int OpenRequests { get; set; }
            public List<MissingRow> Missing { get; set; } = new();
            public List<HandoverGap> HandoverGaps { get; set; } = new();
            public MissingKpi Kpi { get; set; } = new();
            public List<OverviewRow> Overview { get; set; } = new();
            public List<SecurityPost> Posts { get; set; } = new();
            public List<string> SlotNames { get; set; } = new();
            public List<(string Name, int Count)> MostMissed { get; set; } = new();
            public List<(string Name, int Count)> MostCovers { get; set; } = new();
            public Dictionary<int, List<ShiftRoster.GuardStatus>> FulfilPools { get; set; } = new();
            /// <summary>NAN-11 fulfil pop-up pool per (new-style) request id.</summary>
            public Dictionary<int, Pool> NewPools { get; set; } = new();
            public List<DueRow> DueBack { get; set; } = new();
            public List<ReceivedGuard> Received { get; set; } = new();
            /// <summary>Request whose fulfil pop-up opens on load (right after Approve). Hidden; never shown.</summary>
            public int? OpenFulfilId { get; set; }
            public DateTime Now { get; set; }

            public string Url(string? tab = null, DateTime? date = null, bool? cross = null)
            {
                var sep = PageUrl.Contains('?') ? "&" : "?";
                var q = $"tab={tab ?? Tab}&date={(date ?? Date):yyyy-MM-dd}";
                q += PropQuery;
                if (cross ?? Cross) q += "&cross=true";
                if (StatusFilter != null && (tab ?? Tab) == "requests") q += $"&status={StatusFilter}";
                return PageUrl + sep + q;
            }
            /// <summary>"&propertyId=N" for the property being viewed; empty on the portal (slug in the path) and in All-properties mode.</summary>
            public string PropQuery => (Host != "portal" && !AllMode && Property != null) ? $"&propertyId={Property.Id}" : "";
            /// <summary>Link to the same tab/date for another property (null = All properties).</summary>
            public string UrlFor(int? propertyId, string? tab = null)
            {
                var sep = PageUrl.Contains('?') ? "&" : "?";
                var tb = tab ?? Tab;
                var q = $"tab={tb}&date={Date:yyyy-MM-dd}";
                if (propertyId is int id) q += $"&propertyId={id}";
                if (StatusFilter != null && tb == "requests") q += $"&status={StatusFilter}";
                return PageUrl + sep + q;
            }
            public string Post(string action) => string.Format(PostUrlFormat, action);
        }

        // ------------------------------------------------------------------ helpers
        public static string DayTypeOf(DateTime date, ICollection<DateTime> holidays) =>
            holidays.Contains(date.Date) ? "Holiday" : (date.DayOfWeek is DayOfWeek.Saturday or DayOfWeek.Sunday ? "Weekend" : "Weekday");

        public static DateTime? ParseDate(string? s) =>
            DateTime.TryParseExact(s, "yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out var d) ? d.Date : null;

        public static string NormTab(string? t) => (t ?? "").ToLowerInvariant() switch { "allocate" => "allocate", "requests" => "requests", "missing" => "missing", _ => "summary" };

        /// <summary>Only local, same-site return addresses are followed after a post.</summary>
        public static string SafeReturn(string? url, string fallback) =>
            !string.IsNullOrWhiteSpace(url) && url.StartsWith("/") && !url.StartsWith("//") && !url.Contains('\\') ? url : fallback;

        public static DateTime MondayOf(DateTime d) => d.Date.AddDays(-(((int)d.DayOfWeek + 6) % 7));

        private static string Actor(ClaimsPrincipal u) => u.FindFirstValue(ClaimTypes.Name) ?? u.Identity?.Name ?? "Unknown";

        public static int BaseRequired(Property p, string shift, DateTime date, string dayType, IEnumerable<PropertyShiftRequirement> reqs)
        {
            var rows = reqs.Where(r => r.ShiftName.Equals(shift, StringComparison.OrdinalIgnoreCase) && r.DayType == dayType
                && r.EffectiveFrom.Date <= date.Date && (r.EffectiveTo == null || r.EffectiveTo.Value.Date >= date.Date)).ToList();
            if (rows.Count == 0)
                return ShiftKind.FromName(shift) == ShiftKind.Night ? p.NightGuardsRequired : p.DayGuardsRequired;
            var prop = rows.Where(r => r.PostId == null).OrderByDescending(r => r.EffectiveFrom).FirstOrDefault();
            if (prop != null) return prop.RequiredGuards;
            return rows.GroupBy(r => r.PostId).Sum(g => g.OrderByDescending(r => r.EffectiveFrom).First().RequiredGuards);
        }

        private static int ExtraFor(IEnumerable<GuardShiftRequest> reqs, string shift, DateTime date) =>
            reqs.Where(r => !r.IsPermanent && (r.Status == Approved || r.Status == Fulfilled)
                && r.ShiftName.Equals(shift, StringComparison.OrdinalIgnoreCase) && r.DateFrom.Date <= date.Date && r.DateTo.Date >= date.Date)
                .Sum(r => r.ExtraGuards);

        private static List<string> KeysOf(User u) => EmergencyExitService.GuardKeys(u);

        private static Attendance? FindAttendance(IEnumerable<Attendance> atts, int propertyId, List<string> keys, DateTime start, DateTime end)
        {
            var from = start.AddMinutes(-90);
            return atts.Where(a => a.PropertyId == propertyId && keys.Contains((a.GuardId ?? "").ToLower())
                    && a.CheckOutTimestamp == null)
                .Select(a => (a, eat: PatrolService.ToEat(a.Timestamp)))
                .Where(x => x.eat >= from && x.eat < end).OrderBy(x => x.eat).Select(x => x.a).FirstOrDefault();
        }

        private static RosterRow Evaluate(ShiftAssignment row, List<Attendance> atts, DateTime now, int grace)
        {
            var (start, end) = ShiftRoster.Interval(row.Date, row.StartTime, row.EndTime);
            var user = row.GuardUser;
            var rr = new RosterRow { A = row, Name = user == null ? "Unknown guard" : (user.Username ?? user.Email ?? RefLabels.NoName) };
            var att = user == null ? null : FindAttendance(atts, row.PropertyId, KeysOf(user), start, end);
            if (att != null)
            {
                rr.CheckInEat = PatrolService.ToEat(att.Timestamp);
                var mins = (int)Math.Round((rr.CheckInEat.Value - start).TotalMinutes);
                if (mins > grace) { rr.State = "Late"; rr.LateMinutes = mins; } else rr.State = "CheckedIn";
            }
            else rr.State = now >= start.AddMinutes(grace) ? "Missing" : "Upcoming";
            return rr;
        }

        // ------------------------------------------------------------------ grid
        private sealed class GridData
        {
            public List<string> Names = new();
            public Dictionary<(DateTime, string), Cell> Cells = new();
            public List<RosterRow> Rows = new();
        }

        private static async Task<GridData> LoadGridAsync(Security_firm_projectContext db, IConfiguration? config, Property p, DateTime from, int days)
        {
            var g = new GridData();
            var to = from.Date.AddDays(days);
            var reqs = await db.PropertyShiftRequirements.AsNoTracking().Where(r => r.PropertyId == p.Id).ToListAsync();
            var reqRows = await db.GuardShiftRequests.AsNoTracking().Where(r => r.PropertyId == p.Id && r.DateTo >= from && r.DateFrom < to).ToListAsync();
            var hol = (await db.Holidays.AsNoTracking().Where(h => h.OrganizationId == p.OrganizationId && h.Date >= from && h.Date < to).Select(h => h.Date).ToListAsync())
                .Select(d => d.Date).ToHashSet();
            var roster = await db.ShiftAssignments.AsNoTracking().Include(a => a.GuardUser)
                .Where(a => a.PropertyId == p.Id && a.Date >= from && a.Date < to).ToListAsync();
            var atts = await db.Attendance.AsNoTracking().Where(a => a.PropertyId == p.Id
                && a.Timestamp >= PatrolService.FromEat(from.AddDays(-1)) && a.Timestamp < PatrolService.FromEat(to.AddDays(1))).ToListAsync();
            var grace = LateCheckIn.GraceMinutes(config);
            var now = KenyaTime.Now();
            foreach (var r in roster) g.Rows.Add(Evaluate(r, atts, now, grace));

            for (var i = 0; i < days; i++)
            {
                var d = from.Date.AddDays(i);
                var dt = DayTypeOf(d, hol);
                var slots = await ShiftRoster.SlotsForDateAsync(db, p.OrganizationId, d, p.Id);
                foreach (var s in slots)
                {
                    if (!g.Names.Any(n => n.Equals(s.Name, StringComparison.OrdinalIgnoreCase))) g.Names.Add(s.Name);
                    var rows = g.Rows.Where(x => x.A.Date.Date == d && x.A.ShiftName.Equals(s.Name, StringComparison.OrdinalIgnoreCase)).ToList();
                    g.Cells[(d, s.Name)] = new Cell
                    {
                        Date = d, Shift = s.Name, Start = s.Start, End = s.End, HasSlot = true,
                        Base = BaseRequired(p, s.Name, d, dt, reqs), Extra = ExtraFor(reqRows, s.Name, d),
                        Allocated = rows.Count, CheckedIn = rows.Count(x => x.State is "CheckedIn" or "Late")
                    };
                }
            }
            return g;
        }

        // ------------------------------------------------------------------ build
        public static async Task FillAsync(Security_firm_projectContext db, IConfiguration? config, Vm vm)
        {
            var p = vm.Property;
            vm.Now = KenyaTime.Now();
            vm.Date = vm.Date.Date;
            vm.WeekStart = MondayOf(vm.Date);
            vm.Days = Enumerable.Range(0, 7).Select(i => vm.WeekStart.AddDays(i)).ToList();

            // Property list (supervisor / ops): one-day allocation per property drives the sidebar status and the All-properties overview.
            if (vm.ShowSidebar)
            {
                var openByProp = await db.GuardShiftRequests.AsNoTracking()
                    .Where(r => r.OrganizationId == p.OrganizationId && (r.Status == Requested || r.Status == Approved || r.Status == PartiallyFulfilled))
                    .GroupBy(r => r.PropertyId).Select(g => new { g.Key, N = g.Count() }).ToListAsync();
                foreach (var op in vm.Properties.Take(40))
                {
                    var g2 = await LoadGridAsync(db, config, op, vm.Date, 1);
                    vm.Overview.Add(new OverviewRow
                    {
                        Property = op, OpenRequests = openByProp.FirstOrDefault(x => x.Key == op.Id)?.N ?? 0,
                        Cells = g2.Names.Select(n => g2.Cells.TryGetValue((vm.Date, n), out var c) ? c : null).Where(c => c != null).Select(c => c!).ToList()
                    });
                }
            }

            if (!vm.AllMode)
            {
                var grid = await LoadGridAsync(db, config, p, vm.WeekStart, 7);
                vm.ShiftNames = grid.Names; vm.Grid = grid.Cells;
                vm.Posts = await db.SecurityPosts.AsNoTracking().Where(x => x.PropertyId == p.Id && x.IsActive).OrderBy(x => x.SortOrder).ThenBy(x => x.Name).ToListAsync();
                vm.SlotNames = (await ShiftRoster.SlotsForDateAsync(db, p.OrganizationId, vm.Date.Date < KenyaTime.Today() ? KenyaTime.Today() : vm.Date, p.Id)).Select(s => s.Name).ToList();
                vm.OpenRequests = await db.GuardShiftRequests.CountAsync(r => r.PropertyId == p.Id && (r.Status == Requested || r.Status == Approved || r.Status == PartiallyFulfilled));
                vm.RequirementRows = await db.PropertyShiftRequirements.AsNoTracking().Include(r => r.Post)
                    .Where(r => r.PropertyId == p.Id).OrderBy(r => r.ShiftName).ThenBy(r => r.DayType).ThenByDescending(r => r.EffectiveFrom).ToListAsync();
                var today = KenyaTime.Today();
                foreach (var n in vm.ShiftNames)
                    foreach (var dt in DayTypes)
                        vm.RequirementNow[(n, dt)] = BaseRequired(p, n, today, dt, vm.RequirementRows);

                // property header: client, shifts in use (own property shifts override the company default)
                vm.HasPropertyShifts = await db.ShiftDefinitions.AsNoTracking().AnyAsync(s => s.PropertyId == p.Id);
                vm.ClientName = !string.IsNullOrWhiteSpace(p.ContactName) ? p.ContactName
                    : (p.ClientUserId is int cuid ? await db.Users.IgnoreQueryFilters().AsNoTracking().Where(u => u.Id == cuid).Select(u => u.Username ?? u.Email).FirstOrDefaultAsync() : null);

                if (vm.Tab == "allocate")
                {
                    var slots = await ShiftRoster.SlotsForDateAsync(db, p.OrganizationId, vm.Date, p.Id);
                    var minRest = ShiftRoster.MinRestHours(config);
                    HashSet<int>? tied = null;
                    if (!vm.Cross)
                    {
                        var rosterIds = await db.ShiftAssignments.AsNoTracking().Where(a => a.PropertyId == p.Id).Select(a => a.GuardUserId).Distinct().ToListAsync();
                        var homeIds = await db.Users.AsNoTracking().Where(u => u.Role == "Guard" && u.AssignedPropertyId == p.Id).Select(u => u.Id).ToListAsync();
                        tied = rosterIds.Concat(homeIds).ToHashSet();
                    }
                    foreach (var s in slots)
                    {
                        if (!grid.Cells.TryGetValue((vm.Date, s.Name), out var cell)) continue;
                        var sb = new SlotBoard { Slot = s, Cell = cell, Rows = grid.Rows.Where(x => x.A.Date.Date == vm.Date && x.A.ShiftName.Equals(s.Name, StringComparison.OrdinalIgnoreCase)).OrderBy(x => x.Name).ToList() };
                        var cands = await ShiftRoster.CandidatesAsync(db, p.OrganizationId, p, vm.Date, s, minRest);
                        foreach (var c in cands)
                        {
                            if (tied != null && !tied.Contains(c.UserId)) continue;
                            if (c.Status == "AlreadyRostered" && sb.Rows.Any(r => r.A.GuardUserId == c.UserId)) continue; // already shown as allocated
                            (c.Selectable ? sb.Selectable : sb.Blocked).Add(c);
                        }
                        vm.Board.Add(sb);
                    }
                }
            }

            if (vm.Tab == "requests" || vm.Tab == "summary")
                vm.Requests = await RequestsAsync(db, config, p.OrganizationId, vm.AllMode ? null : p.Id, vm.Tab == "requests" ? vm.StatusFilter : null, vm.Tab == "requests" ? 60 : 5, vm.AllMode ? vm.ScopePropertyIds : null);

            if (vm.Tab == "requests" && vm.CanManageRequests)
            {
                var minRest2 = ShiftRoster.MinRestHours(config);
                var poolByProp = new Dictionary<int, Pool>();
                foreach (var rr in vm.Requests.Where(x => x.NewStyle && (x.R.Status == Requested || x.R.Status == Approved || x.R.Status == PartiallyFulfilled)))
                {
                    if (!poolByProp.TryGetValue(rr.R.PropertyId, out var pool)) poolByProp[rr.R.PropertyId] = pool = await PoolAsync(db, rr.R.OrganizationId, rr.R.PropertyId);
                    vm.NewPools[rr.R.Id] = pool;
                }
                foreach (var rr in vm.Requests.Where(x => !x.NewStyle && x.R.Status == Approved && x.R.Property != null))
                {
                    var sl = ShiftRoster.FindSlot(await ShiftRoster.SlotsForDateAsync(db, rr.R.OrganizationId, rr.R.DateFrom, rr.R.PropertyId), rr.R.ShiftName);
                    if (sl == null) continue;
                    var cs = await ShiftRoster.CandidatesAsync(db, rr.R.OrganizationId, rr.R.Property!, rr.R.DateFrom, sl, minRest2);
                    vm.FulfilPools[rr.R.Id] = cs.Where(c => c.Selectable).ToList();
                }
            }

            if ((vm.Tab == "requests" || vm.Tab == "summary") && vm.CanManageRequests)
                vm.DueBack = await DueBackAsync(db, p.OrganizationId, vm.AllMode ? vm.ScopePropertyIds : new[] { p.Id });

            if ((vm.Tab == "requests" || vm.Tab == "summary") && vm.Host == "supervisor" && !vm.AllMode)
                vm.Received = await ReceivedAsync(db, p);

            if (vm.Tab == "missing")
            {
                if (vm.AllMode) await FillMissingAllAsync(db, config, vm);
                else await FillMissingAsync(db, config, vm);
            }
        }

        /// <summary>Missing &amp; cover across every in-scope property: runs the single-property builder per property and merges the rows.</summary>
        private static async Task FillMissingAllAsync(Security_firm_projectContext db, IConfiguration? config, Vm vm)
        {
            var to = (vm.MissTo ?? KenyaTime.Today()).Date;
            var from = (vm.MissFrom ?? to.AddDays(-6)).Date;
            if (from > to) from = to;
            if ((to - from).TotalDays > 45) from = to.AddDays(-45);
            vm.MissFrom = from; vm.MissTo = to;
            var kpi = new MissingKpi();
            var rows = new List<MissingRow>();
            var gaps = new List<HandoverGap>();
            foreach (var pr in vm.Properties.Take(40))
            {
                var sub = new Vm { Property = pr, Now = vm.Now, Date = vm.Date, MissFrom = from, MissTo = to };
                await FillMissingAsync(db, config, sub);
                foreach (var r in sub.Missing) { r.PropertyName = pr.Name; rows.Add(r); }
                foreach (var g in sub.HandoverGaps) { g.PropertyName = pr.Name; gaps.Add(g); }
                kpi.Slots += sub.Kpi.Slots; kpi.Attended += sub.Kpi.Attended; kpi.Late += sub.Kpi.Late; kpi.Missing += sub.Kpi.Missing; kpi.Covered += sub.Kpi.Covered; kpi.Uncovered += sub.Kpi.Uncovered;
            }
            vm.Missing = rows.OrderByDescending(x => x.Date).ThenBy(x => x.PropertyName).ThenBy(x => x.Shift).ToList();
            vm.HandoverGaps = gaps.OrderByDescending(x => x.Date).ThenBy(x => x.PropertyName).ToList();
            vm.Kpi = kpi;
            vm.MostMissed = vm.Missing.GroupBy(x => x.GuardName).Select(g => (g.Key, g.Count())).OrderByDescending(x => x.Item2).Take(5).ToList();
            vm.MostCovers = vm.Missing.Where(x => x.Covered).GroupBy(x => x.CoverGuard!).Select(g => (g.Key, g.Count())).OrderByDescending(x => x.Item2).Take(5).ToList();
        }

        // ------------------------------------------------------------------ requests list
        public static async Task<List<ReqRow>> RequestsAsync(Security_firm_projectContext db, IConfiguration? config, int orgId, int? propertyId, string? status, int take, IReadOnlyCollection<int>? onlyProps = null)
        {
            var q = db.GuardShiftRequests.AsNoTracking().Include(r => r.Property).Where(r => r.OrganizationId == orgId);
            if (propertyId is int pid) q = q.Where(r => r.PropertyId == pid);
            else if (onlyProps != null) q = q.Where(r => onlyProps.Contains(r.PropertyId));
            if (status == "Open") q = q.Where(r => r.Status == Requested || r.Status == Approved || r.Status == PartiallyFulfilled);
            else if (!string.IsNullOrWhiteSpace(status)) q = q.Where(r => r.Status == status);
            var list = await q.OrderBy(r => r.Status == Requested ? 0 : r.Status == Approved ? 1 : r.Status == PartiallyFulfilled ? 2 : 3).ThenByDescending(r => r.RequestedAt).Take(take).ToListAsync();
            var ids = list.Select(r => r.Id).ToList();
            var sent = (await db.GuardShiftRequestGuards.AsNoTracking().Where(l => ids.Contains(l.RequestId)).GroupBy(l => l.RequestId).Select(g => new { g.Key, N = g.Count() }).ToListAsync())
                .ToDictionary(x => x.Key, x => x.N);
            var rows = new List<ReqRow>();
            foreach (var r in list)
            {
                var rr = new ReqRow { R = r, PropertyName = r.Property?.Name ?? "(property removed)", Sent = sent.GetValueOrDefault(r.Id) };
                if (!IsNewStyle(r) && r.Property != null && (r.Status == Requested || r.Status == Approved))
                {
                    var g = await LoadGridAsync(db, config, r.Property, r.DateFrom, 1);
                    if (g.Cells.TryGetValue((r.DateFrom.Date, r.ShiftName), out var c)) { rr.Allocated = c.Allocated; rr.Required = c.Required; }
                    else { var any = g.Cells.Values.FirstOrDefault(x => x.Shift.Equals(r.ShiftName, StringComparison.OrdinalIgnoreCase)); if (any != null) { rr.Allocated = any.Allocated; rr.Required = any.Required; } }
                }
                rows.Add(rr);
            }
            return rows;
        }

        // ------------------------------------------------------------------ missing & cover
        private static readonly Regex ForRx = new(@"For:([^|]+)", RegexOptions.Compiled);

        private sealed class CoverCand { public string GuardKey = ""; public string? For; public DateTime AtEat; public string? By; public string Shift = ""; public bool Used; public User? User; }

        private static async Task FillMissingAsync(Security_firm_projectContext db, IConfiguration? config, Vm vm)
        {
            var p = vm.Property;
            var to = (vm.MissTo ?? KenyaTime.Today()).Date;
            var from = (vm.MissFrom ?? to.AddDays(-6)).Date;
            if (from > to) from = to;
            if ((to - from).TotalDays > 45) from = to.AddDays(-45);
            vm.MissFrom = from; vm.MissTo = to;
            var days = (int)(to - from).TotalDays + 1;
            var grid = await LoadGridAsync(db, config, p, from, days);
            var now = vm.Now;
            var guards = await db.Users.AsNoTracking().Where(u => u.Role == "Guard" && u.OrganizationId == p.OrganizationId).ToListAsync();
            var byKey = new Dictionary<string, User>();
            foreach (var u in guards) foreach (var k in KeysOf(u)) byKey.TryAdd(k, u);
            var atts = await db.Attendance.AsNoTracking().Where(a => a.PropertyId == p.Id
                && a.Timestamp >= PatrolService.FromEat(from.AddDays(-1)) && a.Timestamp < PatrolService.FromEat(to.AddDays(2))).ToListAsync();
            var obs = await db.DigitalOB.AsNoTracking().Where(o => o.IncidentType == GuardCoverAssignment.Category && o.PropertyId == p.Id
                && o.Timestamp >= PatrolService.FromEat(from.AddHours(-12)) && o.Timestamp < PatrolService.FromEat(to.AddDays(2))).ToListAsync();
            var cands = new List<CoverCand>();
            foreach (var o in obs)
            {
                var m = ForRx.Match(o.ResolutionNotes ?? "");
                byKey.TryGetValue((o.GuardId ?? "").ToLower(), out var cu);
                cands.Add(new CoverCand { GuardKey = (o.GuardId ?? "").ToLower(), For = m.Success ? m.Groups[1].Value.Trim().ToLower() : null, AtEat = PatrolService.ToEat(o.Timestamp), By = o.ResolvedBy, Shift = o.Shift ?? "", User = cu });
            }
            foreach (var r in grid.Rows.Where(x => x.A.IsCover && x.A.GuardUser != null))
            {
                var keys = KeysOf(r.A.GuardUser!);
                if (cands.Any(c => keys.Contains(c.GuardKey) && (c.Shift.Equals(r.A.ShiftName, StringComparison.OrdinalIgnoreCase) || (ShiftKind.FromName(r.A.ShiftName) != null && ShiftKind.FromName(c.Shift) == ShiftKind.FromName(r.A.ShiftName))) && Math.Abs((c.AtEat.Date - r.A.Date.Date).TotalDays) <= 1)) continue;
                cands.Add(new CoverCand { GuardKey = keys[0], AtEat = PatrolService.ToEat(r.A.CreatedAt), By = r.A.CreatedBy, Shift = r.A.ShiftName, User = r.A.GuardUser });
            }

            var kpi = new MissingKpi();
            var rowsOut = new List<MissingRow>();
            foreach (var rr in grid.Rows.OrderBy(x => x.A.Date).ThenBy(x => x.A.StartTime))
            {
                var (start, end) = ShiftRoster.Interval(rr.A.Date, rr.A.StartTime, rr.A.EndTime);
                if (start > now) continue;
                kpi.Slots++;
                if (rr.State == "CheckedIn") { kpi.Attended++; continue; }
                if (rr.State == "Upcoming") continue;
                if (rr.State == "Late" && rr.A.IsCover) { kpi.Attended++; continue; } // a cover guard arrives after the shift start by definition
                if (rr.State == "Late") { kpi.Attended++; kpi.Late++; rowsOut.Add(new MissingRow { Date = rr.A.Date, Shift = rr.A.ShiftName, GuardName = rr.Name, Result = "Late", LateMinutes = rr.LateMinutes }); continue; }
                kpi.Missing++;
                var row = new MissingRow { Date = rr.A.Date, Shift = rr.A.ShiftName, GuardName = rr.Name, Result = "Missing" };
                var keys = rr.A.GuardUser == null ? new List<string>() : KeysOf(rr.A.GuardUser);
                var win = (from: start.AddHours(-12), to: end.AddHours(2));
                // Guard Cover entries store the org-level shift name (Day/Night); a property's own shifts (Morning/Noon/...) map to Day/Night, so exact names win and Day/Night kinds match too.
                var kind = ShiftKind.FromName(rr.A.ShiftName);
                var inShift = cands.Where(c => !c.Used && c.AtEat >= win.from && c.AtEat <= win.to
                        && (c.Shift.Equals(rr.A.ShiftName, StringComparison.OrdinalIgnoreCase) || (kind != null && ShiftKind.FromName(c.Shift) == kind)))
                    .OrderByDescending(c => c.Shift.Equals(rr.A.ShiftName, StringComparison.OrdinalIgnoreCase)).ToList();
                var pick = inShift.FirstOrDefault(c => c.For != null && keys.Contains(c.For)) ?? inShift.FirstOrDefault(c => c.For == null);
                if (pick != null)
                {
                    pick.Used = true; kpi.Covered++;
                    row.CoverGuard = pick.User?.Username ?? pick.User?.Email ?? pick.GuardKey;
                    row.CoveredBy = pick.By; row.CoveredAtEat = pick.AtEat;
                    if (pick.User != null)
                    {
                        var ca = FindAttendance(atts, p.Id, KeysOf(pick.User), start, end);
                        if (ca != null) { row.CoverCheckInEat = PatrolService.ToEat(ca.Timestamp); row.GapMinutes = Math.Max(0, (int)Math.Round((row.CoverCheckInEat.Value - start).TotalMinutes)); }
                    }
                }
                else kpi.Uncovered++;
                rowsOut.Add(row);
            }
            vm.Missing = rowsOut.OrderByDescending(x => x.Date).ThenBy(x => x.Shift).ToList();
            vm.Kpi = kpi;
            vm.MostMissed = vm.Missing.GroupBy(x => x.GuardName).Select(g => (g.Key, g.Count())).OrderByDescending(x => x.Item2).Take(5).ToList();
            vm.MostCovers = vm.Missing.Where(x => x.Covered).GroupBy(x => x.CoverGuard!).Select(g => (g.Key, g.Count())).OrderByDescending(x => x.Item2).Take(5).ToList();

            vm.HandoverGaps = (await db.ShiftHandovers.AsNoTracking().Where(h => h.PropertyId == p.Id && h.ShiftDate >= from && h.ShiftDate <= to && h.Status == "Covered")
                .OrderByDescending(h => h.ShiftDate).ToListAsync())
                .Select(h => new HandoverGap
                {
                    Date = h.ShiftDate.Date, Shift = h.ShiftName, Outgoing = byKey.TryGetValue((h.OutgoingGuardId ?? "").ToLower(), out var u) ? (u.Username ?? u.Email ?? h.OutgoingGuardId!) : h.OutgoingGuardId,
                    CoveredAtEat = h.CoveredAt.HasValue ? PatrolService.ToEat(h.CoveredAt.Value) : null, TimeToCoverMinutes = h.TimeToCoverMinutes
                }).ToList();
        }

        // ------------------------------------------------------------------ people to notify
        private static async Task<List<User>> PropertyPeopleAsync(Security_firm_projectContext db, int propertyId, bool admins, bool supervisors)
        {
            var ids = new HashSet<int>();
            if (admins) foreach (var i in await db.PropertyAdmins.AsNoTracking().Where(a => a.PropertyId == propertyId).Select(a => a.UserId).ToListAsync()) ids.Add(i);
            // NAN-37: company without property admins: what went to the property admin goes to the operations admins.
            if (admins)
            {
                var orgId = await db.Properties.IgnoreQueryFilters().AsNoTracking().Where(p => p.Id == propertyId).Select(p => p.OrganizationId).FirstOrDefaultAsync();
                if (orgId > 0 && !await PropertyAdminSetting.EnabledAsync(db, orgId))
                    foreach (var u in await OpsAdminsAsync(db, orgId)) ids.Add(u.Id);
            }
            if (supervisors) foreach (var i in await db.PropertySupervisors.AsNoTracking().Where(a => a.PropertyId == propertyId).Select(a => a.SupervisorUserId).ToListAsync()) ids.Add(i);
            return ids.Count == 0 ? new() : await db.Users.IgnoreQueryFilters().Where(u => ids.Contains(u.Id)).ToListAsync();
        }

        private static async Task<List<User>> OpsAdminsAsync(Security_firm_projectContext db, int orgId) =>
            await db.Users.IgnoreQueryFilters().Where(u => u.Role == "OpsAdmin" && u.OrganizationId == orgId).ToListAsync();

        private static void Notify(Security_firm_projectContext db, IEnumerable<User> users, int orgId, string message, string link, bool urgent, int? exceptId = null)
        {
            foreach (var u in users.Where(u => u.Id != exceptId).GroupBy(u => u.Id).Select(g => g.First()))
                db.UserNotifications.Add(new UserNotification { OrganizationId = orgId, UserId = u.Id, Type = NotifType, Message = EmergencyExitService.Trunc(message, 300), Link = link, IsUrgent = urgent });
        }

        private static string Range(GuardShiftRequest r) =>
            r.DateFrom.Date == r.DateTo.Date ? $"{r.DateFrom:ddd dd MMM}" : $"{r.DateFrom:dd MMM}–{r.DateTo:dd MMM}";

        private static async Task<User?> RequesterAsync(Security_firm_projectContext db, GuardShiftRequest r) =>
            string.IsNullOrWhiteSpace(r.RequestedBy) ? null : await db.Users.IgnoreQueryFilters().FirstOrDefaultAsync(u => u.OrganizationId == r.OrganizationId && u.Username == r.RequestedBy);

        // ------------------------------------------------------------------ request workflow
        /// <summary>
        /// NAN-11 request: number of guards + Permanent / Temporary (until <paramref name="endDate"/>, required and in the future) + reason.
        /// No shift, start date or post: the supervisor assigns shifts and posts after the guards arrive. Stored with ShiftName "Any".
        /// </summary>
        public static async Task<(bool Ok, string Message, int Id)> CreateRequestAsync(Security_firm_projectContext db, string actor, Property property, string source,
            int extra, bool permanent, DateTime? endDate, string? reason)
        {
            reason = (reason ?? "").Trim();
            if (reason.Length < 3) return (false, "Give a short reason (at least 3 characters).", 0);
            if (reason.Length > 500) return (false, "Reason must be at most 500 characters.", 0);
            if (extra < 1 || extra > 20) return (false, "Number of guards must be between 1 and 20.", 0);
            if (!Sources.Contains(source)) return (false, "Unknown request source.", 0);
            var today = KenyaTime.Today();
            DateTime? end = null;
            if (!permanent)
            {
                if (endDate is not DateTime e) return (false, "Temporary: choose the date to keep the guards until.", 0);
                end = e.Date;
                if (end <= today) return (false, "\"Keep guards until\" must be a future date.", 0);
                if (end > today.AddDays(366)) return (false, "\"Keep guards until\" can be at most a year ahead.", 0);
            }
            var dup = await db.GuardShiftRequests.AnyAsync(x => x.PropertyId == property.Id && x.ShiftName == AnyShift && x.Status == Requested
                && x.IsPermanent == permanent && x.EndDate == end && x.ExtraGuards == extra);
            if (dup) return (false, "The same request is already waiting for operations.", 0);
            var r = new GuardShiftRequest
            {
                OrganizationId = property.OrganizationId, PropertyId = property.Id, ShiftName = AnyShift, DateFrom = today, DateTo = end ?? today, EndDate = end,
                ExtraGuards = extra, PostId = null, Priority = "Normal", Reason = reason, Status = Requested, Source = source,
                RequestedBy = EmergencyExitService.Trunc(actor, 256), RequestedAt = DateTime.UtcNow, IsPermanent = permanent
            };
            db.GuardShiftRequests.Add(r);
            await db.SaveChangesAsync();
            var msg = $"{property.Name}: {actor} requested {extra} guard(s), {PeriodText(r)}. Reason: {reason}";
            db.AdminNotifications.Add(new AdminNotification { OrganizationId = r.OrganizationId, Type = BellType, Message = EmergencyExitService.Trunc(msg, 300), Link = "/Ops/GuardRequests?tab=requests&status=Open", CreatedBy = EmergencyExitService.Trunc(actor, 120) });
            var recipients = await OpsAdminsAsync(db, r.OrganizationId);
            // Client requests go to ops only; supervisor / property-admin requests also reach the property's supervisors.
            if (source != "Client") recipients.AddRange(await PropertyPeopleAsync(db, property.Id, false, true));
            recipients = recipients.Where(u => !string.Equals(u.Username, actor, StringComparison.OrdinalIgnoreCase)).ToList();
            Notify(db, recipients, r.OrganizationId, msg, "/Ops/GuardRequests?tab=requests&status=Open", false);
            AuditTrail.Add(db, "Supervision", "Guard request created", actor, $"{Describe(r, property.Name)} ({source})", "Success", r.OrganizationId, property.Id);
            await db.SaveChangesAsync();
            return (true, "Request sent to operations. You'll assign shifts and posts after the guards arrive.", r.Id);
        }

        public static async Task<(bool Ok, string Message)> CancelAsync(Security_firm_projectContext db, string actor, GuardShiftRequest r)
        {
            if (r.Status != Requested) return (false, "Only a request that is still waiting for ops can be cancelled.");
            r.Status = Cancelled; r.ReviewedBy = actor; r.ReviewedAt = DateTime.UtcNow;
            AuditTrail.Add(db, "Supervision", "Guard request cancelled", actor, $"{r.ExtraGuards} guard(s), {PeriodText(r)}", "Warning", r.OrganizationId, r.PropertyId);
            await db.SaveChangesAsync();
            return (true, "Request cancelled.");
        }

        private static async Task NotifyOutcomeAsync(Security_firm_projectContext db, GuardShiftRequest r, Property p, string verb, string actor, bool alsoPropertyPeople, string? note)
        {
            var msg = $"Guard request for {Describe(r, p.Name)} was {verb} by {actor}." + (string.IsNullOrWhiteSpace(note) ? "" : $" Note: {note}");
            var to = new List<User>();
            var req = await RequesterAsync(db, r);
            if (req != null) to.Add(req);
            if (alsoPropertyPeople) to.AddRange(await PropertyPeopleAsync(db, p.Id, true, true));
            Notify(db, to, r.OrganizationId, msg, "/Supervisor/Allocation?tab=requests&propertyId=" + p.Id, false);
        }

        private static async Task ApplyPermanentAsync(Security_firm_projectContext db, GuardShiftRequest r, Property p, string actor, string shift, DateTime from)
        {
            var existing = await db.PropertyShiftRequirements.Where(x => x.PropertyId == p.Id).ToListAsync();
            foreach (var dt in DayTypes)
            {
                var cur = BaseRequired(p, shift, from, dt, existing.Where(x => x.PostId == null));
                await SetRequirementAsync(db, actor, p, shift, dt, Math.Min(50, cur + r.ExtraGuards), null, from, existing);
            }
        }

        /// <summary>
        /// Approve. Older shift/date requests marked permanent still raise their shift's required headcount here. NAN-11 requests never
        /// change the headcount at approval: it is raised later, per guard, when the supervisor allocates a received permanent guard to a
        /// shift (<see cref="CountStationedAsync"/>).
        /// </summary>
        public static async Task<(bool Ok, string Message)> ApproveAsync(Security_firm_projectContext db, string actor, GuardShiftRequest r, string? note, bool notifyPropertyPeople)
        {
            if (r.Status != Requested) return (false, "Request not found or already reviewed.");
            var p = await db.Properties.FirstOrDefaultAsync(x => x.Id == r.PropertyId);
            if (p == null) return (false, "Property not found.");
            note = (note ?? "").Trim(); if (note.Length > 1000) return (false, "Note must be at most 1000 characters.");
            var raised = "";
            if (r.IsPermanent && !IsNewStyle(r)) { await ApplyPermanentAsync(db, r, p, actor, r.ShiftName, r.DateFrom); raised = " The required headcount was raised."; }
            r.Status = Approved; r.ReviewedBy = actor; r.ReviewedAt = DateTime.UtcNow; r.ReviewNote = note.Length == 0 ? null : note;
            AuditTrail.Add(db, "Supervision", "Guard request approved", actor, Describe(r, p.Name) + raised, "Success", r.OrganizationId, p.Id);
            await NotifyOutcomeAsync(db, r, p, "approved", actor, notifyPropertyPeople, note);
            await db.SaveChangesAsync();
            return (true, "Request approved." + raised + (IsNewStyle(r) ? " Pick the guards to send." : " Now allocate guards to fulfil it."));
        }

        public static async Task<(bool Ok, string Message)> DeclineAsync(Security_firm_projectContext db, string actor, GuardShiftRequest r, string? note, bool notifyPropertyPeople)
        {
            if (r.Status != Requested && r.Status != Approved && r.Status != PartiallyFulfilled) return (false, "Request not found or already closed.");
            var p = await db.Properties.FirstOrDefaultAsync(x => x.Id == r.PropertyId);
            if (p == null) return (false, "Property not found.");
            note = (note ?? "").Trim(); if (note.Length > 1000) return (false, "Note must be at most 1000 characters.");
            r.Status = Declined; r.ReviewedBy = actor; r.ReviewedAt = DateTime.UtcNow; r.ReviewNote = note.Length == 0 ? null : note;
            AuditTrail.Add(db, "Supervision", "Guard request declined", actor, Describe(r, p.Name) + (note.Length > 0 ? $": {note}" : ""), "Warning", r.OrganizationId, p.Id);
            await NotifyOutcomeAsync(db, r, p, "declined", actor, notifyPropertyPeople, note);
            await db.SaveChangesAsync();
            return (true, "Request declined.");
        }

        public static async Task<(bool Ok, string Message)> NotifyPropertyAsync(Security_firm_projectContext db, string actor, GuardShiftRequest r, string? message)
        {
            var p = await db.Properties.FirstOrDefaultAsync(x => x.Id == r.PropertyId);
            if (p == null) return (false, "Property not found.");
            var people = await PropertyPeopleAsync(db, p.Id, true, true);
            if (people.Count == 0) return (false, "This property has no property admin or supervisor to notify.");
            var text = (message ?? "").Trim();
            Notify(db, people, r.OrganizationId, $"Ops update on the guard request for {Describe(r, p.Name)}: {r.Status}." + (text.Length > 0 ? " " + text : ""), "/Supervisor/Allocation?tab=requests&propertyId=" + p.Id, false);
            AuditTrail.Add(db, "Supervision", "Guard request: property notified", actor, $"{Describe(r, p.Name)} -> {people.Count} person(s)", "Success", r.OrganizationId, p.Id);
            await db.SaveChangesAsync();
            return (true, $"Property admin / supervisors notified ({people.Count}).");
        }

        public static async Task<(bool Ok, string Message)> FulfilAsync(Security_firm_projectContext db, ClaimsPrincipal principal, IConfiguration? config, GuardShiftRequest r,
            IReadOnlyList<int> guardIds, string? note, bool notifyPropertyPeople)
        {
            if (IsNewStyle(r)) return await SendGuardsAsync(db, Actor(principal), r, guardIds, note, notifyPropertyPeople);
            if (r.Status != Approved) return (false, "Only an approved request can be fulfilled.");
            if (guardIds == null || guardIds.Count == 0) return (false, "Pick at least one guard.");
            var p = await db.Properties.FirstOrDefaultAsync(x => x.Id == r.PropertyId);
            if (p == null) return (false, "Property not found.");
            var actor = Actor(principal);
            var added = 0; var problems = new List<string>();
            for (var d = r.DateFrom.Date; d <= r.DateTo.Date; d = d.AddDays(1))
            {
                var (ok, msg, n) = await ShiftRoster.AssignAsync(db, principal, config, p.Id, d, r.ShiftName, guardIds, true, "Guard request");
                added += n;
                if (!ok || n < guardIds.Count) problems.Add($"{d:dd MMM}: {msg}");
            }
            var grid = await LoadGridAsync(db, config, p, r.DateFrom, (int)(r.DateTo - r.DateFrom).TotalDays + 1);
            var stillShort = grid.Cells.Values.Where(c => c.Shift.Equals(r.ShiftName, StringComparison.OrdinalIgnoreCase) && c.Short > 0).Select(c => c.Date).OrderBy(x => x).ToList();
            await db.Entry(r).ReloadAsync();
            if (stillShort.Count == 0)
            {
                r.Status = Fulfilled; r.FulfilledAt = DateTime.UtcNow; r.ReviewedBy ??= actor;
                if (!string.IsNullOrWhiteSpace(note)) r.ReviewNote = EmergencyExitService.Trunc(((r.ReviewNote ?? "") + " | Fulfil: " + note.Trim()).Trim(' ', '|'), 1000);
                AuditTrail.Add(db, "Supervision", "Guard request fulfilled", actor, $"{Describe(r, p.Name)}: {added} roster row(s)", "Success", r.OrganizationId, p.Id);
                await NotifyOutcomeAsync(db, r, p, "fulfilled", actor, notifyPropertyPeople, note);
                await db.SaveChangesAsync();
                return (true, $"Request fulfilled: {added} roster row(s) added.");
            }
            await db.SaveChangesAsync();
            return (false, $"Allocated {added} roster row(s), but {stillShort.Count} date(s) are still short ({string.Join(", ", stillShort.Take(4).Select(x => x.ToString("dd MMM")))}). " +
                (problems.Count > 0 ? "Issues: " + string.Join(" ", problems.Take(2)) : "Pick more guards.") + " The request stays Approved.");
        }

        // ------------------------------------------------------------------ NAN-11: send guards, due back, received guards
        private static string GuardName(User u) => u.Username ?? u.Email ?? "Guard";

        /// <summary>
        /// Guards Ops can send to <paramref name="propertyId"/>: every guard with no property (AssignedPropertyId null). When there are none,
        /// the fallback: guards at another property who are free right now (no open check-in, not on today's roster, not on loan from
        /// another temporary request); they move from their current property.
        /// </summary>
        public static async Task<Pool> PoolAsync(Security_firm_projectContext db, int orgId, int propertyId)
        {
            var guards = await db.Users.AsNoTracking().Where(u => u.Role == "Guard" && u.OrganizationId == orgId).OrderBy(u => u.Username).ToListAsync();
            var pool = new Pool();
            var unassigned = guards.Where(u => u.AssignedPropertyId == null).ToList();
            if (unassigned.Count > 0)
            {
                pool.Guards = unassigned.Select(u => new PoolGuard { UserId = u.Id, Name = GuardName(u) }).ToList();
                return pool;
            }
            pool.Fallback = true;
            var today = KenyaTime.Today();
            var open = (await db.Attendance.AsNoTracking().Where(a => a.CheckOutTimestamp == null && a.Timestamp >= OnDuty.HardCutUtc() && (a.ExtendedUntilUtc ?? a.PlannedEndUtc ?? a.Timestamp.AddHours(OnDuty.FallbackShiftHours)) >= OnDuty.GraceCutUtc()).Select(a => a.GuardId).ToListAsync())
                .Where(x => !string.IsNullOrWhiteSpace(x)).Select(x => x!.ToLower()).ToHashSet();
            var rostered = (await db.ShiftAssignments.AsNoTracking().Where(a => a.OrganizationId == orgId && a.Date == today).Select(a => a.GuardUserId).ToListAsync()).ToHashSet();
            var onLoan = (await db.GuardShiftRequestGuards.AsNoTracking()
                .Where(l => l.Decision == null && l.Request != null && !l.Request.IsPermanent && l.Request.OrganizationId == orgId)
                .Select(l => l.GuardUserId).ToListAsync()).ToHashSet();
            foreach (var u in guards.Where(u => u.AssignedPropertyId != propertyId))
            {
                var busy = rostered.Contains(u.Id) || onLoan.Contains(u.Id) || EmergencyExitService.GuardKeys(u).Any(k => open.Contains(k));
                if (busy) { pool.HiddenBusy++; continue; }
                pool.Guards.Add(new PoolGuard { UserId = u.Id, Name = GuardName(u), CurrentProperty = PropertyAllocation.HomeName(u), WillMove = u.AssignedPropertyId != null });
            }
            return pool;
        }

        /// <summary>Removes a guard's post stationing (SecurityPostGuards) at every property except <paramref name="keepPropertyId"/>, and their
        /// roster rows from tomorrow on at <paramref name="leavingPropertyId"/>. Does not save.</summary>
        private static async Task<int> ClearStationingAsync(Security_firm_projectContext db, int guardId, int? keepPropertyId, int? leavingPropertyId)
        {
            var postIds = await db.SecurityPosts.IgnoreQueryFilters().Where(sp => keepPropertyId == null || sp.PropertyId != keepPropertyId).Select(sp => sp.Id).ToListAsync();
            var rows = await db.SecurityPostGuards.IgnoreQueryFilters().Where(g => g.GuardUserId == guardId && postIds.Contains(g.SecurityPostId)).ToListAsync();
            db.SecurityPostGuards.RemoveRange(rows);
            if (leavingPropertyId is int lp)
            {
                var tomorrow = KenyaTime.Today().AddDays(1);
                db.ShiftAssignments.RemoveRange(await db.ShiftAssignments.Where(a => a.GuardUserId == guardId && a.PropertyId == lp && a.Date >= tomorrow).ToListAsync());
            }
            return rows.Count;
        }

        /// <summary>
        /// NAN-11 fulfil: moves the ticked guards to the property (PropertyAllocation.Apply: notify + audit), clears their old post stationing,
        /// records who was sent (GuardShiftRequestGuards, previous property for history) and sets Fulfilled / Partially fulfilled.
        /// </summary>
        public static async Task<(bool Ok, string Message)> SendGuardsAsync(Security_firm_projectContext db, string actor, GuardShiftRequest r, IReadOnlyList<int> guardIds, string? note, bool notifyPropertyPeople)
        {
            if (r.Status != Approved && r.Status != PartiallyFulfilled) return (false, "Only an approved request can be fulfilled.");
            var ids = (guardIds ?? Array.Empty<int>()).Distinct().ToList();
            if (ids.Count == 0) return (false, "Tick at least one guard.");
            var p = await db.Properties.FirstOrDefaultAsync(x => x.Id == r.PropertyId);
            if (p == null) return (false, "Property not found.");
            note = (note ?? "").Trim(); if (note.Length > 500) return (false, "Note must be at most 500 characters.");
            var sentBefore = await db.GuardShiftRequestGuards.CountAsync(l => l.RequestId == r.Id);
            var remaining = Math.Max(0, r.ExtraGuards - sentBefore);
            if (remaining == 0) return (false, "All requested guards have already been sent.");
            if (ids.Count > remaining) return (false, $"Only {remaining} more guard(s) are needed. Untick {ids.Count - remaining}.");
            var pool = await PoolAsync(db, r.OrganizationId, p.Id);
            var allowed = pool.Guards.Select(g => g.UserId).ToHashSet();
            if (ids.Any(i => !allowed.Contains(i))) return (false, "One or more ticked guards are no longer available. Reload the page and pick again.");
            var users = await db.Users.Where(u => ids.Contains(u.Id) && u.Role == "Guard" && u.OrganizationId == r.OrganizationId).ToListAsync();
            var names = new List<string>();
            foreach (var u in users)
            {
                var prev = u.AssignedPropertyId;
                await ClearStationingAsync(db, u.Id, p.Id, prev);
                PropertyAllocation.Apply(db, u, p, actor);
                db.GuardShiftRequestGuards.Add(new GuardShiftRequestGuard { RequestId = r.Id, GuardUserId = u.Id, PreviousPropertyId = prev, AssignedAt = DateTime.UtcNow });
                names.Add(GuardName(u));
            }
            var total = sentBefore + users.Count;
            var full = total >= r.ExtraGuards;
            r.Status = full ? Fulfilled : PartiallyFulfilled;
            if (full) r.FulfilledAt = DateTime.UtcNow;
            r.ReviewedBy ??= actor;
            if (note.Length > 0) r.ReviewNote = EmergencyExitService.Trunc(((r.ReviewNote ?? "") + " | Sent: " + note).Trim(' ', '|'), 1000);
            AuditTrail.Add(db, "Supervision", full ? "Guard request fulfilled" : "Guard request partially fulfilled", actor,
                $"{Describe(r, p.Name)}: sent {string.Join(", ", names)} ({total} of {r.ExtraGuards})", "Success", r.OrganizationId, p.Id);
            var to = new List<User>();
            var req = await RequesterAsync(db, r); if (req != null) to.Add(req);
            to.AddRange(await PropertyPeopleAsync(db, p.Id, notifyPropertyPeople, true));
            Notify(db, to, r.OrganizationId,
                $"{users.Count} guard(s) sent to {p.Name} ({PeriodText(r)}): {string.Join(", ", names)}. Assign their shift and post." + (full ? "" : $" {r.ExtraGuards - total} more to come.") + (note.Length > 0 ? $" Note: {note}" : ""),
                "/Supervisor/Allocation?tab=requests&propertyId=" + p.Id, false);
            await db.SaveChangesAsync();
            return (true, $"{users.Count} guard(s) sent to {p.Name}." + (full ? "" : $" {r.ExtraGuards - total} still to send; the request stays open as Partially fulfilled."));
        }

        /// <summary>Temporary requests ending tomorrow or earlier that still have undecided guards (Ops "Temporary guards due back").</summary>
        public static async Task<List<DueRow>> DueBackAsync(Security_firm_projectContext db, int orgId, IReadOnlyCollection<int>? propertyIds)
        {
            var cut = KenyaTime.Today().AddDays(1);
            var q = db.GuardShiftRequests.AsNoTracking().Include(r => r.Property)
                .Where(r => r.OrganizationId == orgId && !r.IsPermanent && r.EndDate != null && r.EndDate <= cut
                    && db.GuardShiftRequestGuards.Any(l => l.RequestId == r.Id && l.Decision == null));
            if (propertyIds != null) q = q.Where(r => propertyIds.Contains(r.PropertyId));
            var reqs = await q.OrderBy(r => r.EndDate).Take(30).ToListAsync();
            if (reqs.Count == 0) return new();
            var rids = reqs.Select(r => r.Id).ToList();
            var links = await db.GuardShiftRequestGuards.AsNoTracking().Where(l => rids.Contains(l.RequestId) && l.Decision == null).OrderBy(l => l.Id).ToListAsync();
            var uids = links.Select(l => l.GuardUserId).Distinct().ToList();
            var users = await db.Users.AsNoTracking().Where(u => uids.Contains(u.Id)).ToDictionaryAsync(u => u.Id);
            var prevIds = links.Where(l => l.PreviousPropertyId != null).Select(l => l.PreviousPropertyId!.Value).Distinct().ToList();
            var prevNames = await db.Properties.IgnoreQueryFilters().AsNoTracking().Where(x => prevIds.Contains(x.Id)).ToDictionaryAsync(x => x.Id, x => x.Name);
            return reqs.Select(r => new DueRow
            {
                R = r, PropertyName = r.Property?.Name ?? "(property removed)",
                Guards = links.Where(l => l.RequestId == r.Id).Select(l => new DueGuard
                {
                    L = l, Name = users.TryGetValue(l.GuardUserId, out var u) ? GuardName(u) : "(removed guard)",
                    CameFrom = l.PreviousPropertyId is int pp ? prevNames.GetValueOrDefault(pp, "another property") : null,
                    StillHere = users.TryGetValue(l.GuardUserId, out var u2) && u2.AssignedPropertyId == r.PropertyId
                }).ToList()
            }).ToList();
        }

        /// <summary>
        /// Ops decisions for temporary guards (guardUserId -> "Return" | "Keep"). Return: back to the unassigned pool (AssignedPropertyId null,
        /// post stationing and future roster at the property cleared). Keep: stays on the property for good. When every guard is decided the
        /// request becomes Closed.
        /// </summary>
        public static async Task<(bool Ok, string Message)> DecideAsync(Security_firm_projectContext db, string actor, GuardShiftRequest r, IDictionary<int, string> decisions)
        {
            var p = await db.Properties.IgnoreQueryFilters().FirstOrDefaultAsync(x => x.Id == r.PropertyId);
            if (p == null) return (false, "Property not found.");
            var links = await db.GuardShiftRequestGuards.Where(l => l.RequestId == r.Id && l.Decision == null).ToListAsync();
            if (links.Count == 0) return (false, "These guards have already been decided.");
            var users = await db.Users.Where(u => links.Select(l => l.GuardUserId).Contains(u.Id)).ToDictionaryAsync(u => u.Id);
            var returned = new List<string>(); var kept = new List<string>(); var keptLinks = new List<GuardShiftRequestGuard>();
            foreach (var l in links)
            {
                if (!decisions.TryGetValue(l.GuardUserId, out var d)) continue;
                users.TryGetValue(l.GuardUserId, out var u);
                var name = u == null ? "(removed guard)" : GuardName(u);
                if (d == "Return")
                {
                    if (u != null && u.AssignedPropertyId == r.PropertyId)
                    {
                        await ClearStationingAsync(db, u.Id, null, r.PropertyId);
                        PropertyAllocation.Apply(db, u, null, actor);
                    }
                    l.Decision = Returned; returned.Add(name);
                }
                else if (d == "Keep") { l.Decision = Kept; kept.Add(name); keptLinks.Add(l); }
                else continue;
                l.DecidedBy = EmergencyExitService.Trunc(actor, 256); l.DecidedAt = DateTime.UtcNow;
            }
            if (returned.Count + kept.Count == 0) return (false, "Choose Return to pool or Keep on property for at least one guard.");
            var counted = "";
            if (keptLinks.Count > 0)
            {
                // Kept guards become permanent: count them now for the shift(s) they are already allocated to at this property;
                // a kept guard with no post yet is counted when the supervisor allocates their shift.
                var posts = await db.SecurityPosts.AsNoTracking().Where(x => x.PropertyId == p.Id && x.IsActive).ToListAsync();
                var map = await PatrolAllocation.PostGuardShiftMapAsync(db, posts);
                var shifts = new Dictionary<int, HashSet<string>>();
                foreach (var l in keptLinks)
                {
                    var set = new HashSet<string>();
                    foreach (var sg in map.Values) { if (sg.Day.Contains(l.GuardUserId)) set.Add(ShiftKind.Day); if (sg.Night.Contains(l.GuardUserId)) set.Add(ShiftKind.Night); }
                    if (set.Count > 0) shifts[l.GuardUserId] = set;
                }
                counted = await CountLinksAsync(db, p, keptLinks, shifts, actor);
            }
            var left = links.Count(l => l.Decision == null);
            if (left == 0) r.Status = Closed;
            var summary = (returned.Count > 0 ? $"returned to pool: {string.Join(", ", returned)}" : "") + (returned.Count > 0 && kept.Count > 0 ? "; " : "") + (kept.Count > 0 ? $"kept on property: {string.Join(", ", kept)}" : "");
            AuditTrail.Add(db, "Supervision", "Temporary guards decided", actor, $"{Describe(r, p.Name)}: {summary}", "Success", r.OrganizationId, p.Id);
            var to = new List<User>(); var req = await RequesterAsync(db, r); if (req != null) to.Add(req);
            to.AddRange(await PropertyPeopleAsync(db, p.Id, false, true));
            Notify(db, to, r.OrganizationId, $"Temporary guards at {p.Name}: {summary}.", "/Supervisor/Allocation?tab=requests&propertyId=" + p.Id, false);
            await db.SaveChangesAsync();
            return (true, $"{p.Name}: {summary}." + (left > 0 ? $" {left} guard(s) still to decide." : " Request closed.") + counted);
        }

        // ------------------------------------------------------------------ NAN-15: headcount raised by the supervisor's shift allocation
        /// <summary>Marker stored in GuardShiftRequestGuard.Decision once a guard has raised the required headcount ("Counted Day/Night/Both").</summary>
        public const string CountedPrefix = "Counted ";
        public static bool IsCounted(string? decision) => decision != null && decision.StartsWith(CountedPrefix, StringComparison.Ordinal);

        /// <summary>Day/Night of a configured shift slot: its name when it says so, else its start time (04:00-16:00 = Day).</summary>
        private static string KindOfSlot(ShiftRoster.SlotInfo s) =>
            ShiftKind.FromName(s.Name) ?? (s.Start >= TimeSpan.FromHours(4) && s.Start < TimeSpan.FromHours(16) ? ShiftKind.Day : ShiftKind.Night);

        /// <summary>
        /// Raises the property's required headcount (PropertyShiftRequirements, whole property, every day type, effective today - the same
        /// store the old permanent approval used) by <paramref name="by"/> per Day/Night kind, on every configured shift of that kind.
        /// Does not save. Returns e.g. "Morning +1, Night +1".
        /// </summary>
        private static async Task<string> RaiseHeadcountAsync(Security_firm_projectContext db, Property p, IDictionary<string, int> by, string actor)
        {
            var today = KenyaTime.Today();
            var slots = await ShiftRoster.SlotsForDateAsync(db, p.OrganizationId, today, p.Id);
            var existing = await db.PropertyShiftRequirements.Where(x => x.PropertyId == p.Id).ToListAsync();
            foreach (var local in db.PropertyShiftRequirements.Local.Where(x => x.PropertyId == p.Id && !existing.Contains(x))) existing.Add(local);
            var done = new List<string>();
            foreach (var (kind, n) in by.Where(x => x.Value > 0))
            {
                foreach (var slot in slots.Where(sl => KindOfSlot(sl) == kind))
                {
                    foreach (var dt in DayTypes)
                    {
                        var cur = BaseRequired(p, slot.Name, today, dt, existing.Where(x => x.PostId == null));
                        await SetRequirementAsync(db, actor, p, slot.Name, dt, Math.Min(50, cur + n), null, today, existing);
                    }
                    done.Add($"{slot.Name} +{n}");
                }
            }
            return string.Join(", ", done);
        }

        /// <summary>
        /// Counts guards towards the headcount once: for each link (permanent request still uncounted, or temporary guard Kept), the guard's
        /// shifts in <paramref name="shifts"/> raise Day and/or Night by 1 and the link is marked "Counted Day|Night|Both" so a later
        /// re-allocation never raises it again. Links without shifts are left for later. Does not save. Returns a message suffix.
        /// </summary>
        private static async Task<string> CountLinksAsync(Security_firm_projectContext db, Property p, IEnumerable<GuardShiftRequestGuard> links, IDictionary<int, HashSet<string>> shifts, string actor)
        {
            var by = new Dictionary<string, int> { [ShiftKind.Day] = 0, [ShiftKind.Night] = 0 };
            var who = new List<string>();
            foreach (var g in links.GroupBy(l => l.GuardUserId))
            {
                if (!shifts.TryGetValue(g.Key, out var set) || set.Count == 0) continue;
                if (set.Contains(ShiftKind.Day)) by[ShiftKind.Day]++;
                if (set.Contains(ShiftKind.Night)) by[ShiftKind.Night]++;
                var label = set.Count > 1 ? "Both" : set.First();
                foreach (var l in g) { l.Decision = CountedPrefix + label; l.DecidedBy ??= EmergencyExitService.Trunc(actor, 256); l.DecidedAt ??= DateTime.UtcNow; }
                who.Add($"{g.Key}:{label}");
            }
            if (who.Count == 0) return "";
            var raised = await RaiseHeadcountAsync(db, p, by, actor);
            var names = await db.Users.AsNoTracking().Where(u => shifts.Keys.Contains(u.Id)).ToDictionaryAsync(u => u.Id, u => GuardName(u));
            var detail = string.Join(", ", who.Select(w => { var parts = w.Split(':'); return $"{names.GetValueOrDefault(int.Parse(parts[0]), "guard")} ({parts[1]})"; }));
            AuditTrail.Add(db, "Property", "Required headcount raised", actor, $"{p.Name}: {(raised.Length > 0 ? raised : "no matching shift configured")} for permanent guard(s) {detail}", "Success", p.OrganizationId, p.Id);
            return raised.Length > 0 ? $" Required headcount raised: {raised}." : "";
        }

        /// <summary>
        /// Hook for every post-stationing write (PatrolAllocation.SetPostGuardsAsync): guards newly put on Day/Night at a post of
        /// <paramref name="p"/> who arrived through a PERMANENT request (or were Kept after a temporary one) and have not been counted yet
        /// raise the required headcount for those shifts. Temporary guards still on loan never count. Does not save.
        /// </summary>
        public static async Task<string> CountStationedAsync(Security_firm_projectContext db, Property p, IEnumerable<(int Guard, string Shift)> added, string actor)
        {
            var shifts = added.GroupBy(x => x.Guard).ToDictionary(g => g.Key, g => g.Select(x => x.Shift).ToHashSet());
            if (shifts.Count == 0) return "";
            var ids = shifts.Keys.ToList();
            var links = await db.GuardShiftRequestGuards.Include(l => l.Request)
                .Where(l => ids.Contains(l.GuardUserId) && l.Request != null && l.Request.PropertyId == p.Id
                    && ((l.Request.IsPermanent && l.Decision == null) || l.Decision == Kept)).ToListAsync();
            if (links.Count == 0) return "";
            return await CountLinksAsync(db, p, links, shifts, actor);
        }

        /// <summary>Moves a temporary request's end date; undecided guards get a fresh reminder 1 day before the new date.</summary>
        public static async Task<(bool Ok, string Message)> ExtendAsync(Security_firm_projectContext db, string actor, GuardShiftRequest r, DateTime? newEnd)
        {
            if (r.IsPermanent || !IsNewStyle(r)) return (false, "Only temporary requests can be extended.");
            if (newEnd is not DateTime e || e.Date <= KenyaTime.Today()) return (false, "Choose a future date to extend to.");
            if (e.Date > KenyaTime.Today().AddDays(366)) return (false, "Extend at most a year ahead.");
            var p = await db.Properties.IgnoreQueryFilters().FirstOrDefaultAsync(x => x.Id == r.PropertyId);
            if (p == null) return (false, "Property not found.");
            var before = PeriodText(r);
            r.EndDate = e.Date; r.DateTo = e.Date;
            foreach (var l in await db.GuardShiftRequestGuards.Where(l => l.RequestId == r.Id && l.Decision == null).ToListAsync()) l.ReminderSentAt = null;
            AuditTrail.Add(db, "Supervision", "Temporary guards extended", actor, $"{p.Name}: {before} -> {PeriodText(r)}", "Success", r.OrganizationId, p.Id);
            var to = new List<User>(); var req = await RequesterAsync(db, r); if (req != null) to.Add(req);
            to.AddRange(await PropertyPeopleAsync(db, p.Id, false, true));
            Notify(db, to, r.OrganizationId, $"Temporary guards at {p.Name} extended: now {PeriodText(r)}.", "/Supervisor/Allocation?tab=requests&propertyId=" + p.Id, false);
            await db.SaveChangesAsync();
            return (true, $"{p.Name}: guards now stay {PeriodText(r).Replace("Temporary ", "")}.");
        }

        /// <summary>
        /// One Ops alert per temporary request whose end date is tomorrow or earlier and that has guards still on loan with no reminder yet
        /// (admin bell + each ops admin). Marks ReminderSentAt so it fires once. Used by TemporaryGuardMonitor (all orgs) and the Ops dashboard.
        /// </summary>
        public static async Task<int> SendDueRemindersAsync(Security_firm_projectContext db, int? orgId, CancellationToken ct = default)
        {
            var cut = KenyaTime.Today().AddDays(1);
            var reqs = await db.GuardShiftRequests.IgnoreQueryFilters().Include(r => r.Property)
                .Where(r => (orgId == null || r.OrganizationId == orgId) && !r.IsPermanent && r.EndDate != null && r.EndDate <= cut
                    && db.GuardShiftRequestGuards.IgnoreQueryFilters().Any(l => l.RequestId == r.Id && l.Decision == null && l.ReminderSentAt == null))
                .ToListAsync(ct);
            var sent = 0;
            foreach (var r in reqs)
            {
                var links = await db.GuardShiftRequestGuards.IgnoreQueryFilters().Where(l => l.RequestId == r.Id && l.Decision == null && l.ReminderSentAt == null).ToListAsync(ct);
                if (links.Count == 0) continue;
                foreach (var l in links) l.ReminderSentAt = DateTime.UtcNow;
                var name = r.Property?.Name ?? "a property";
                var when = r.EndDate!.Value.Date == KenyaTime.Today().AddDays(1) ? "tomorrow" : r.EndDate.Value.Date == KenyaTime.Today() ? "today" : $"on {r.EndDate:dd MMM}";
                var msg = $"Temporary guards due back: {name} - {links.Count} guard(s) lent until {r.EndDate:dd MMM yyyy} (ends {when}). Return them to the pool or keep them on the property.";
                var link = "/Ops/GuardRequests?tab=requests&propertyId=" + r.PropertyId;
                db.AdminNotifications.Add(new AdminNotification { OrganizationId = r.OrganizationId, Type = BellType, Message = EmergencyExitService.Trunc(msg, 300), Link = link, CreatedBy = "Temporary guard monitor" });
                Notify(db, await OpsAdminsAsync(db, r.OrganizationId), r.OrganizationId, msg, link, false);
                sent++;
            }
            if (sent > 0) await db.SaveChangesAsync(ct);
            return sent;
        }

        /// <summary>Guards sent to <paramref name="p"/> by a request, still allocated there, with no post at the property yet.</summary>
        public static async Task<List<ReceivedGuard>> ReceivedAsync(Security_firm_projectContext db, Property p)
        {
            var links = await db.GuardShiftRequestGuards.AsNoTracking().Include(l => l.Request)
                .Where(l => l.Request != null && l.Request.PropertyId == p.Id && (l.Decision == null || l.Decision == Kept)).OrderByDescending(l => l.AssignedAt).Take(100).ToListAsync();
            if (links.Count == 0) return new();
            var uids = links.Select(l => l.GuardUserId).Distinct().ToList();
            var users = await db.Users.AsNoTracking().Where(u => uids.Contains(u.Id) && u.AssignedPropertyId == p.Id).ToDictionaryAsync(u => u.Id);
            var postIds = await db.SecurityPosts.AsNoTracking().Where(x => x.PropertyId == p.Id).Select(x => x.Id).ToListAsync();
            var stationed = (await db.SecurityPostGuards.IgnoreQueryFilters().AsNoTracking().Where(g => postIds.Contains(g.SecurityPostId) && uids.Contains(g.GuardUserId)).Select(g => g.GuardUserId).ToListAsync()).ToHashSet();
            return links.Where(l => users.ContainsKey(l.GuardUserId) && !stationed.Contains(l.GuardUserId)).GroupBy(l => l.GuardUserId).Select(g => g.First())
                .Select(l => new ReceivedGuard { UserId = l.GuardUserId, Name = GuardName(users[l.GuardUserId]), Period = l.Decision == Kept ? "Permanent (kept)" : PeriodText(l.Request!), AssignedAt = l.AssignedAt }).ToList();
        }

        // ------------------------------------------------------------------ headcount used by the live boards (Ops "Guards on shift")
        /// <summary>
        /// Required guards for each property's CURRENT shift today: the PropertyShiftRequirements row for that shift + day type
        /// (same rules as the Guard allocation grid), plus approved/fulfilled extra-guard requests covering today. Falls back to
        /// Property.DayGuardsRequired / NightGuardsRequired when no row matches. shiftByProperty = each property's current shift name.
        /// </summary>
        public static async Task<Dictionary<int, int>> RequiredNowAsync(Security_firm_projectContext db, IReadOnlyCollection<Property> props, IDictionary<int, string> shiftByProperty, DateTime today)
        {
            var result = new Dictionary<int, int>();
            if (props.Count == 0) return result;
            var ids = props.Select(x => x.Id).ToList();
            var orgIds = props.Select(x => x.OrganizationId).Distinct().ToList();
            var day = today.Date;
            var reqs = await db.PropertyShiftRequirements.AsNoTracking().Where(r => ids.Contains(r.PropertyId)).ToListAsync();
            var extras = await db.GuardShiftRequests.AsNoTracking()
                .Where(r => ids.Contains(r.PropertyId) && (r.Status == Approved || r.Status == Fulfilled) && r.DateFrom <= day && r.DateTo >= day).ToListAsync();
            var holidayOrgs = (await db.Holidays.AsNoTracking().Where(h => orgIds.Contains(h.OrganizationId) && h.Date == day).Select(h => h.OrganizationId).ToListAsync()).ToHashSet();
            foreach (var p in props)
            {
                var shift = shiftByProperty.TryGetValue(p.Id, out var sn) && !string.IsNullOrWhiteSpace(sn) ? sn : "Day";
                var dt = holidayOrgs.Contains(p.OrganizationId) ? "Holiday" : (day.DayOfWeek is DayOfWeek.Saturday or DayOfWeek.Sunday ? "Weekend" : "Weekday");
                var baseN = BaseRequired(p, shift, day, dt, reqs.Where(r => r.PropertyId == p.Id));
                result[p.Id] = Math.Min(50, baseN + ExtraFor(extras.Where(r => r.PropertyId == p.Id), shift, day));
            }
            return result;
        }

        /// <summary>
        /// Keeps the two places a headcount can be edited consistent. Call (before SaveChanges) after Property.DayGuardsRequired /
        /// NightGuardsRequired changed: rows that were only ever seeded (UpdatedBy "migration seed", open-ended, whole property) follow the
        /// property's numbers; rows someone set on the Guard allocation editor are left alone. Does not save.
        /// </summary>
        public static async Task SyncDefaultsAsync(Security_firm_projectContext db, Property p)
        {
            if (p.Id <= 0) return;
            var rows = await db.PropertyShiftRequirements.Where(r => r.PropertyId == p.Id && r.PostId == null && r.EffectiveTo == null && r.UpdatedBy == "migration seed").ToListAsync();
            foreach (var r in rows)
            {
                var want = ShiftKind.FromName(r.ShiftName) == ShiftKind.Night ? p.NightGuardsRequired : p.DayGuardsRequired;
                if (r.RequiredGuards != want) { r.RequiredGuards = want; r.UpdatedAt = DateTime.UtcNow; }
            }
        }

        // ------------------------------------------------------------------ requirements (ops/admin)
        private static async Task SetRequirementAsync(Security_firm_projectContext db, string actor, Property p, string shift, string dayType, int required, int? postId, DateTime from, List<PropertyShiftRequirement> existing)
        {
            from = from.Date;
            var same = existing.FirstOrDefault(x => x.ShiftName.Equals(shift, StringComparison.OrdinalIgnoreCase) && x.DayType == dayType && x.PostId == postId && x.EffectiveFrom.Date == from);
            if (same != null) { same.RequiredGuards = required; same.UpdatedBy = EmergencyExitService.Trunc(actor, 100); same.UpdatedAt = DateTime.UtcNow; return; }
            foreach (var o in existing.Where(x => x.ShiftName.Equals(shift, StringComparison.OrdinalIgnoreCase) && x.DayType == dayType && x.PostId == postId && x.EffectiveFrom.Date < from && (x.EffectiveTo == null || x.EffectiveTo.Value.Date >= from)))
            { o.EffectiveTo = from.AddDays(-1); o.UpdatedBy = EmergencyExitService.Trunc(actor, 100); o.UpdatedAt = DateTime.UtcNow; }
            var row = new PropertyShiftRequirement { OrganizationId = p.OrganizationId, PropertyId = p.Id, ShiftName = shift, DayType = dayType, RequiredGuards = required, PostId = postId, EffectiveFrom = from, UpdatedBy = EmergencyExitService.Trunc(actor, 100), UpdatedAt = DateTime.UtcNow };
            db.PropertyShiftRequirements.Add(row); existing.Add(row);
        }

        public static async Task<(bool Ok, string Message)> SaveRequirementAsync(Security_firm_projectContext db, string actor, Property p, string? shift, string? dayType, int required, int? postId, DateTime? from)
        {
            if (required < 0 || required > 50) return (false, "Required guards must be between 0 and 50.");
            var types = string.Equals(dayType, "All", StringComparison.OrdinalIgnoreCase) ? DayTypes : DayTypes.Where(x => x.Equals(dayType, StringComparison.OrdinalIgnoreCase)).ToArray();
            if (types.Length == 0) return (false, "Choose Weekday, Weekend, Holiday or All.");
            var slots = await ShiftRoster.SlotsForDateAsync(db, p.OrganizationId, KenyaTime.Today(), p.Id);
            var slot = ShiftRoster.FindSlot(slots, shift);
            if (slot == null) return (false, $"Shift \"{shift}\" is not configured for this property.");
            if (postId is int pid && !await db.SecurityPosts.AnyAsync(x => x.Id == pid && x.PropertyId == p.Id)) return (false, "That post is not at this property.");
            var eff = (from ?? KenyaTime.Today()).Date;
            var existing = await db.PropertyShiftRequirements.Where(x => x.PropertyId == p.Id).ToListAsync();
            foreach (var t in types) await SetRequirementAsync(db, actor, p, slot.Name, t, required, postId, eff, existing);
            AuditTrail.Add(db, "Property", "Shift requirement updated", actor, $"{p.Name}: {slot.Name} {string.Join("/", types)} = {required} from {eff:yyyy-MM-dd}", "Success", p.OrganizationId, p.Id);
            await db.SaveChangesAsync();
            return (true, $"{slot.Name}: {required} guard(s) required ({string.Join(", ", types)}) from {eff:dd MMM yyyy}.");
        }
    }
}
