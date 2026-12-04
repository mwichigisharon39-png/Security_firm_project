using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Security_firm_project.Data;
using Security_firm_project.Models;
using Security_firm_project.Services;
using System.Security.Claims;

namespace Security_firm_project.Pages.Guard
{
    /// <summary>
    /// Guard overview only — credentials, assigned property, attendance totals, activity summary.
    /// Check-in capture lives at /AttendancePages/CheckIn; OB create at /DigitalOBPages.
    /// </summary>
    [Authorize(Roles = "Guard,Admin")]
    public class DashboardModel : PageModel
    {
        private readonly Security_firm_projectContext _context;
        private readonly IConfiguration _config;

        public DashboardModel(Security_firm_projectContext context, IConfiguration config)
        {
            _context = context;
            _config = config;
        }

        public string GuardId => User.FindFirstValue(ClaimTypes.Name) ?? "Unknown";
        public string? CanonicalGuardId { get; set; }
        public string? GuardEmail { get; set; }
        public string? GuardPhone { get; set; }
        public string? GuardWorkId { get; set; }
        public string? AssignedPropertyName { get; set; }
        public Property? AssignedProperty { get; set; }

        public int TotalAttendanceCount { get; set; }
        public int TodayAttendanceCount { get; set; }
        public int WithinGeofenceCount { get; set; }
        public int OutsideGeofenceCount { get; set; }
        public int TotalIncidentCount { get; set; }
        public int TodayIncidentCount { get; set; }

        public List<Attendance> RecentAttendance { get; set; } = new();
        /// <summary>Most recent check-in from the last 24 h that has not been checked out yet.</summary>
        public Attendance? OpenCheckIn { get; set; }
        public List<DigitalOB> RecentIncidents { get; set; } = new();

        /// <summary>The guard's own next of kin (rendered masked; full contact details via OnPostRevealNokAsync).</summary>
        public GuardNextOfKin? NextOfKin { get; set; }
        public int UnreadNotifications { get; set; }
        /// <summary>Open patrol round for the Start/Continue patrol button.</summary>
        public bool PatrolInProgress { get; set; }
        public int PatrolDone { get; set; }
        public int PatrolTotal { get; set; }
        /// <summary>My incidents not yet resolved (for the home tile badge).</summary>
        public int OpenIncidentCount { get; set; }
        /// <summary>Incidents I reported that are not resolved yet.</summary>
        public int MyOpenReportedCount { get; set; }
        /// <summary>Incidents assigned to me (by a supervisor/admin) that are not resolved yet.</summary>
        public int AssignedToMeUnresolvedCount { get; set; }
        /// <summary>Incidents/OB entries I reported this calendar month (local time).</summary>
        public int ReportedThisMonthCount { get; set; }
        /// <summary>Check-ins since Monday (local time).</summary>
        public int CheckInsThisWeek { get; set; }
        /// <summary>Hours worked on closed shifts since Monday.</summary>
        public double HoursThisWeek { get; set; }
        /// <summary>Late check-ins this month (from the "Late Check-In" audit entries written by LateCheckIn.NotifyAsync).</summary>
        public int LateCheckInsThisMonth { get; set; }
        /// <summary>Attendance ids (recent + this month) flagged late.</summary>
        public HashSet<int> LateAttendanceIds { get; } = new();

        /// <summary>Day/Night the org's shift clock puts the guard on right now (EAT).</summary>
        public ShiftResolver.CurrentShift? CurrentShift { get; set; }

        /// <summary>Upcoming roster rows for this guard (EAT dates from today).</summary>
        public List<ShiftAssignment> UpcomingShifts { get; set; } = new();

        public string DisplayName { get; set; } = "";
        public string? OrgName { get; set; }
        /// <summary>True only when an open check-in exists and the check-out page would accept it.</summary>
        public bool CanCheckOut { get; set; }
        public string? CheckOutBlock { get; set; }
        public TimeSpan? ShiftElapsed { get; set; }
        public string? ShiftName { get; set; }
        public string? ReportingTime { get; set; }
        public string? ExpectedCheckOut { get; set; }
        /// <summary>Set only when this property has exactly one active post for the current shift.</summary>
        public string? SecurityPostName { get; set; }
        public string? SecurityPostInstructions { get; set; }
        public string? SupervisorName { get; set; }
        public string? AssignmentLocation { get; set; }
        public List<PatrolRound> TodayRounds { get; set; } = new();
        public int TodayRoundsDone { get; set; }

        /// <summary>Guard's most recent check-out time (UTC), used by the check-in-first rule.</summary>
        public DateTime? LastCheckOutUtc { get; set; }
        private bool _guardFound;
        private bool _anyProperties;

        /// <summary>How long after a check-out the guard may land on the dashboard without being sent to check-in.</summary>
        public static readonly TimeSpan RecentCheckOutGrace = TimeSpan.FromHours(12);

        /// <summary>
        /// Guards always land on this summary (after login and from the menu); no automatic redirect to Check-in.
        /// Check-in is reached from the nav link or the duty strip. skipCheckIn / fromLogin are accepted but ignored
        /// so older links keep working.
        /// </summary>
        public async Task<IActionResult> OnGetAsync(int? skipCheckIn, int? fromLogin)
        {
            await LoadDataAsync();
            return Page();
        }

        /// <summary>
        /// POST ?handler=RevealNok: the signed-in guard's own next-of-kin contact details (phone, email, address).
        /// Guards only, own record only; the ID number is never returned here.
        /// </summary>
        public async Task<IActionResult> OnPostRevealNokAsync()
        {
            Response.Headers["Cache-Control"] = "no-store";
            if (!User.IsInRole("Guard")) return NotFound(new { ok = false });
            var me = await GuardIdentity.FindGuardAsync(_context, GuardId);
            if (me == null) return NotFound(new { ok = false });
            var k = await _context.GuardNextOfKin.AsNoTracking().FirstOrDefaultAsync(x => x.UserId == me.Id);
            if (k == null) return NotFound(new { ok = false });
            return new JsonResult(NextOfKinMasking.RevealPayload(k));
        }

        private async Task LoadDataAsync()
        {
            var properties = await _context.Properties.ToListAsync();

            var guardUser = await GuardIdentity.FindGuardAsync(_context, GuardId);
            _anyProperties = properties.Count > 0;
            _guardFound = guardUser != null;
            if (guardUser != null)
            {
                CanonicalGuardId = GuardIdentity.CanonicalId(guardUser);
                GuardEmail = guardUser.Email;
                GuardPhone = guardUser.PhoneNumber; GuardWorkId = guardUser.WorkId;
                NextOfKin = await _context.GuardNextOfKin.AsNoTracking().FirstOrDefaultAsync(k => k.UserId == guardUser.Id);
                UnreadNotifications = await _context.UserNotifications.CountAsync(n => n.UserId == guardUser.Id && n.ReadAt == null);
                var openPatrol = await PatrolScanService.OpenRoundForGuardAsync(_context, guardUser);
                if (openPatrol != null) { PatrolInProgress = true; PatrolTotal = openPatrol.TotalPoints; PatrolDone = await PatrolScanService.DoneCountAsync(_context, openPatrol.Id); }

                if (guardUser.AssignedPropertyId != null)
                {
                    AssignedProperty = await _context.Properties.AsNoTracking()
                        .Include(p => p.Region)
                        .Include(p => p.Zone)!.ThenInclude(z => z!.Region)
                        .FirstOrDefaultAsync(p => p.Id == guardUser.AssignedPropertyId);
                    AssignedPropertyName = AssignedProperty?.Name;
                }
            }
            else
            {
                CanonicalGuardId = GuardId;
            }

            var gIdLower = GuardId.ToLower();
            var gEmailLower = gIdLower.Contains("@") ? gIdLower : gIdLower + "@security.com";
            var canonicalLower = (CanonicalGuardId ?? GuardId).ToLower();


            var allAttendance = await _context.Attendance
                .Include(a => a.Property)
                .Where(a =>
                    a.GuardId.ToLower() == gIdLower ||
                    a.GuardId.ToLower() == gEmailLower ||
                    a.GuardId.ToLower() == canonicalLower)
                .OrderByDescending(a => a.Timestamp)
                .ToListAsync();

            // "Today" is the Kenya (EAT) day; timestamps are UTC, so compare on the EAT day boundaries.
            var todayStartUtc = Security_firm_project.Services.KenyaTime.TodayStartUtc();
            var todayEndUtc = todayStartUtc.AddDays(1);
            TotalAttendanceCount = allAttendance.Count;
            TodayAttendanceCount = allAttendance.Count(a => a.Timestamp >= todayStartUtc && a.Timestamp < todayEndUtc);
            WithinGeofenceCount = allAttendance.Count(a => a.IsWithinGeofence);
            OutsideGeofenceCount = allAttendance.Count(a => !a.IsWithinGeofence);
            RecentAttendance = allAttendance.Take(8).ToList();
            var openCutoff = DateTime.UtcNow - Security_firm_project.Pages.AttendancePages.CheckOutModel.MaxShiftLength;
            OpenCheckIn = allAttendance.FirstOrDefault(a => OnDuty.IsOpen(a));
            LastCheckOutUtc = allAttendance.Where(a => a.CheckOutTimestamp != null).Select(a => a.CheckOutTimestamp).Max();

            var includeAssigned = Security_firm_project.Services.GuardIncidentScope.IsGuardOnly(User);

            var allIncidents = await (await Security_firm_project.Services.GuardIncidentScope.ApplyAsync(_context, User, ObPropertyLocation.WithPlace(_context.DigitalOB)))
                .Where(d =>
                    d.GuardId.ToLower() == gIdLower ||
                    d.GuardId.ToLower() == gEmailLower ||
                    d.GuardId.ToLower() == canonicalLower ||
                    (includeAssigned && d.AssignedGuardId != null && d.AssignedGuardId.ToLower() == canonicalLower))
                .OrderByDescending(d => d.Timestamp)
                .ToListAsync();

            TotalIncidentCount = allIncidents.Count;
            TodayIncidentCount = allIncidents.Count(d => d.Timestamp >= todayStartUtc && d.Timestamp < todayEndUtc);
            RecentIncidents = allIncidents.Take(5).ToList();
            OpenIncidentCount = allIncidents.Count(d => !IncidentSections.IsResolvedForGuard(d));

            // Summary counts (local calendar week starting Monday / month), all within GuardIncidentScope.
            var nowLocal = Security_firm_project.Services.KenyaTime.Now(); // Kenya (EAT) calendar, independent of the server's time zone
            var monthStartUtc = Security_firm_project.Services.KenyaTime.EatDateStartUtc(new DateTime(nowLocal.Year, nowLocal.Month, 1));
            var weekStartUtc = Security_firm_project.Services.KenyaTime.EatDateStartUtc(nowLocal.Date.AddDays(-(((int)nowLocal.DayOfWeek + 6) % 7)));
            bool Mine(DigitalOB d)
            {
                var g = (d.GuardId ?? "").ToLower();
                return g == gIdLower || g == gEmailLower || g == canonicalLower;
            }
            MyOpenReportedCount = allIncidents.Count(d => Mine(d) && !IncidentSections.IsResolvedForGuard(d));
            AssignedToMeUnresolvedCount = allIncidents.Count(d => d.AssignedGuardId != null && d.AssignedGuardId.ToLower() == canonicalLower && !IncidentSections.IsResolvedForGuard(d));
            ReportedThisMonthCount = allIncidents.Count(d => Mine(d) && d.Timestamp >= monthStartUtc && d.IncidentType != "Patrol"); // automatic patrol logs are not reports
            var weekAttendance = allAttendance.Where(a => a.Timestamp >= weekStartUtc).ToList();
            CheckInsThisWeek = weekAttendance.Count;
            HoursThisWeek = Math.Round(weekAttendance.Where(a => a.WorkedDuration.HasValue).Sum(a => a.WorkedDuration!.Value.TotalHours), 1);

            // Late flags come from the "Late Check-In" audit entries LateCheckIn.NotifyAsync writes ("Attendance #<id>;").
            var monthIds = allAttendance.Where(a => a.Timestamp >= monthStartUtc).Select(a => a.Id).ToHashSet();
            var recentIds = RecentAttendance.Select(a => a.Id).ToHashSet();
            if (monthIds.Count > 0 || recentIds.Count > 0)
            {
                var since = RecentAttendance.Count > 0 ? RecentAttendance.Min(a => a.Timestamp) : monthStartUtc;
                if (monthStartUtc < since) since = monthStartUtc;
                var lateDetails = await _context.AuditLogs.AsNoTracking()
                    .Where(l => l.Action == "Late Check-In" && l.Timestamp >= since)
                    .Select(l => l.Detail).ToListAsync();
                foreach (var d in lateDetails)
                {
                    var m = System.Text.RegularExpressions.Regex.Match(d ?? "", @"Attendance #(\d+);");
                    if (m.Success && int.TryParse(m.Groups[1].Value, out var id) && (monthIds.Contains(id) || recentIds.Contains(id)))
                        LateAttendanceIds.Add(id);
                }
                LateCheckInsThisMonth = LateAttendanceIds.Count(id => monthIds.Contains(id));
            }
            CurrentShift = await ShiftResolver.ResolveForOrgAsync(_context, await ShiftResolver.ResolveOrgIdAsync(_context, User), null, guardUser?.AssignedPropertyId);
            if (guardUser != null)
                UpcomingShifts = await ShiftRoster.UpcomingForGuardAsync(_context, guardUser.Id);

            DisplayName = guardUser != null ? GuardIdentity.CanonicalId(guardUser) : GuardId;
            OrgName = User.FindFirst("OrganizationName")?.Value;
            if (OpenCheckIn != null)
            {
                var started = OpenCheckIn.Timestamp.Kind == DateTimeKind.Local
                    ? OpenCheckIn.Timestamp.ToUniversalTime()
                    : DateTime.SpecifyKind(OpenCheckIn.Timestamp, DateTimeKind.Utc);
                var elapsed = DateTime.UtcNow - started;
                ShiftElapsed = elapsed < TimeSpan.Zero ? TimeSpan.Zero : elapsed;
                CheckOutBlock = await ShiftHandoverService.CheckOutBlockAsync(_context, _config, OpenCheckIn);
                CanCheckOut = CheckOutBlock == null;
            }

            if (guardUser != null)
            {
                var today = KenyaTime.Today();
                var rows = await _context.ShiftAssignments.AsNoTracking()
                    .Where(a => a.GuardUserId == guardUser.Id && a.Date == today)
                    .ToListAsync();
                ShiftAssignment? row = rows.Count == 1 ? rows[0]
                    : CurrentShift == null ? null
                    : rows.FirstOrDefault(r => string.Equals(r.ShiftName, CurrentShift.Name, StringComparison.OrdinalIgnoreCase));
                if (row != null)
                {
                    ShiftName = row.ShiftName;
                    ReportingTime = row.StartTime.ToString(@"hh\:mm");
                    ExpectedCheckOut = row.EndTime.ToString(@"hh\:mm") + (row.EndTime <= row.StartTime ? " next day" : "");
                }
            }
            if (ShiftName == null && CurrentShift != null)
            {
                ShiftName = CurrentShift.Name;
                ReportingTime = CurrentShift.Start.ToString(@"hh\:mm");
                ExpectedCheckOut = CurrentShift.End.ToString(@"hh\:mm") + (CurrentShift.End <= CurrentShift.Start ? " next day" : "");
            }
            else if (ShiftName == null && !string.IsNullOrWhiteSpace(OpenCheckIn?.Shift))
                ShiftName = OpenCheckIn!.Shift;
            // NAN-43: while on duty, the expected check-out is this check-in's (extended) end.
            if (OpenCheckIn != null && (OpenCheckIn.ExtendedUntilUtc != null || OpenCheckIn.PlannedEndUtc != null))
            {
                var endEat = PatrolService.ToEat(OnDuty.EndsAt(OpenCheckIn));
                ExpectedCheckOut = endEat.ToString("HH:mm") + (endEat.Date != KenyaTime.Today() ? " " + endEat.ToString("ddd") : "")
                    + (OpenCheckIn.ExtendedUntilUtc != null ? " (extended)" : "");
            }

            if (AssignedProperty != null)
            {
                AssignmentLocation = ObPropertyLocation.Describe(AssignedProperty).Summary;
                // Only the post(s) this guard is stationed at (assigned by the property admin or supervisor), not every post at the property.
                var myPosts = guardUser == null ? new List<SecurityPost>() : await PatrolAllocation.PostsForGuardAsync(_context, guardUser);
                if (myPosts.Count == 0)
                {
                    SecurityPostName = "No post assigned yet";
                }
                else
                {
                    var postShifts = await PatrolAllocation.PostShiftLabelsForGuardAsync(_context, guardUser!);
                    SecurityPostName = string.Join(", ", myPosts.Select(p => postShifts.TryGetValue(p.Id, out var sl) ? $"{p.Name} ({sl})" : p.Name));
                    var withInstr = myPosts.Where(p => !string.IsNullOrWhiteSpace(p.Instructions)).ToList();
                    SecurityPostInstructions = withInstr.Count == 0 ? null
                        : withInstr.Count == 1 && myPosts.Count == 1 ? withInstr[0].Instructions
                        : string.Join(" | ", withInstr.Select(p => p.Name + ": " + p.Instructions));
                }

                var supIds = new List<int>();
                if (AssignedProperty.SupervisorUserId is int direct) supIds.Add(direct);
                supIds.AddRange(await PropertySupervisorLinks.SupervisorIdsAsync(_context, AssignedProperty.Id)); // NAN-47: every linked (ticked) supervisor
                supIds = supIds.Distinct().ToList();
                if (supIds.Count > 0)
                {
                    var names = await _context.Users.AsNoTracking()
                        .Where(u => supIds.Contains(u.Id))
                        .Select(u => u.Username ?? u.Email)
                        .ToListAsync();
                    var shown = names.Where(n => !string.IsNullOrWhiteSpace(n)).Select(n => n!.Trim()).Distinct().ToList();
                    if (shown.Count > 0) SupervisorName = string.Join(", ", shown);
                }
            }

            if (guardUser != null)
            {
                var fromUtc = OpsSupport.TodayUtcStartEat();
                var toUtc = OpsSupport.TodayUtcEndEat();
                var keys = OpsSupport.GuardKeys(guardUser).Select(k => k.ToLower()).Distinct().ToList();
                TodayRounds = await _context.PatrolRounds.AsNoTracking()
                    .Where(r => (r.GuardUserId == guardUser.Id || keys.Contains(r.GuardId.ToLower()))
                        && ((r.ScheduledFor >= fromUtc && r.ScheduledFor < toUtc) || (r.StartedAt >= fromUtc && r.StartedAt < toUtc)))
                    .OrderBy(r => r.ScheduledFor ?? r.StartedAt)
                    .ToListAsync();
                TodayRoundsDone = TodayRounds.Count(r => r.Status == PatrolService.Completed || r.Status == PatrolService.Late);
            }
        }
    }
}
