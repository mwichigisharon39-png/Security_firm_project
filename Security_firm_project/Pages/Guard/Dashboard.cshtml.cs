using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;
using Security_firm_project.Data;
using Security_firm_project.Models;
using Security_firm_project.Services;
using System.Security.Claims;

namespace Security_firm_project.Pages.Guard
{
    /// <summary>
    /// Guard overview only — credentials, assigned site, attendance totals, activity summary.
    /// Check-in capture lives at /AttendancePages/CheckIn; OB create at /DigitalOBPages.
    /// </summary>
    [Authorize(Roles = "Guard,Admin")]
    public class DashboardModel : PageModel
    {
        private readonly Security_firm_projectContext _context;

        public DashboardModel(Security_firm_projectContext context)
        {
            _context = context;
        }

        public string GuardId => User.FindFirstValue(ClaimTypes.Name) ?? "Unknown";
        public string? CanonicalGuardId { get; set; }
        public string? GuardEmail { get; set; }
        public string? GuardPhone { get; set; }
        public string? GuardWorkId { get; set; }
        public string? AssignedSiteName { get; set; }
        public Site? AssignedSite { get; set; }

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

        /// <summary>Guard's most recent check-out time (UTC), used by the check-in-first rule.</summary>
        public DateTime? LastCheckOutUtc { get; set; }
        private bool _guardFound;
        private bool _anySites;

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
            var sites = await _context.Site.ToListAsync();

            var guardUser = await GuardIdentity.FindGuardAsync(_context, GuardId);
            _anySites = sites.Count > 0;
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

                if (!string.IsNullOrWhiteSpace(guardUser.AssignedSite))
                {
                    AssignedSite = sites.FirstOrDefault(s =>
                        string.Equals(s.Name, guardUser.AssignedSite, StringComparison.OrdinalIgnoreCase));
                    AssignedSiteName = AssignedSite?.Name ?? guardUser.AssignedSite;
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
                .Include(a => a.Site)
                .Where(a =>
                    a.GuardId.ToLower() == gIdLower ||
                    a.GuardId.ToLower() == gEmailLower ||
                    a.GuardId.ToLower() == canonicalLower)
                .OrderByDescending(a => a.Timestamp)
                .ToListAsync();

            var todayUtc = DateTime.UtcNow.Date;
            TotalAttendanceCount = allAttendance.Count;
            TodayAttendanceCount = allAttendance.Count(a => a.Timestamp.Date == todayUtc);
            WithinGeofenceCount = allAttendance.Count(a => a.IsWithinGeofence);
            OutsideGeofenceCount = allAttendance.Count(a => !a.IsWithinGeofence);
            RecentAttendance = allAttendance.Take(8).ToList();
            var openCutoff = DateTime.UtcNow - Security_firm_project.Pages.AttendancePages.CheckOutModel.MaxShiftLength;
            OpenCheckIn = allAttendance.FirstOrDefault(a => a.CheckOutTimestamp == null && a.Timestamp >= openCutoff);
            LastCheckOutUtc = allAttendance.Where(a => a.CheckOutTimestamp != null).Select(a => a.CheckOutTimestamp).Max();

            var includeAssigned = Security_firm_project.Services.GuardIncidentScope.IsGuardOnly(User);

            var allIncidents = await (await Security_firm_project.Services.GuardIncidentScope.ApplyAsync(_context, User, _context.DigitalOB.Include(d => d.Site)))
                .Where(d =>
                    d.GuardId.ToLower() == gIdLower ||
                    d.GuardId.ToLower() == gEmailLower ||
                    d.GuardId.ToLower() == canonicalLower ||
                    (includeAssigned && d.AssignedGuardId != null && d.AssignedGuardId.ToLower() == canonicalLower))
                .OrderByDescending(d => d.Timestamp)
                .ToListAsync();

            TotalIncidentCount = allIncidents.Count;
            TodayIncidentCount = allIncidents.Count(d => d.Timestamp.Date == todayUtc);
            RecentIncidents = allIncidents.Take(5).ToList();
            OpenIncidentCount = allIncidents.Count(d => !IncidentSections.IsResolvedForGuard(d));

            // Summary counts (local calendar week starting Monday / month), all within GuardIncidentScope.
            var nowLocal = DateTime.Now;
            var monthStartUtc = new DateTime(nowLocal.Year, nowLocal.Month, 1, 0, 0, 0, DateTimeKind.Local).ToUniversalTime();
            var weekStartUtc = nowLocal.Date.AddDays(-(((int)nowLocal.DayOfWeek + 6) % 7)).ToUniversalTime();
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
            CurrentShift = await ShiftResolver.ResolveForOrgAsync(_context, await ShiftResolver.ResolveOrgIdAsync(_context, User));
            if (guardUser != null)
                UpcomingShifts = await ShiftRoster.UpcomingForGuardAsync(_context, guardUser.Id);
        }
    }
}
