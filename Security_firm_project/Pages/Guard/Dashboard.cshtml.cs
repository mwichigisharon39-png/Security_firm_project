using Microsoft.AspNetCore.Authorization;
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

        /// <summary>Day/Night the org's shift clock puts the guard on right now (EAT).</summary>
        public ShiftResolver.CurrentShift? CurrentShift { get; set; }

        public async Task OnGetAsync()
        {
            await LoadDataAsync();
        }

        private async Task LoadDataAsync()
        {
            var sites = await _context.Site.ToListAsync();

            var guardUser = await GuardIdentity.FindGuardAsync(_context, GuardId);
            if (guardUser != null)
            {
                CanonicalGuardId = GuardIdentity.CanonicalId(guardUser);
                GuardEmail = guardUser.Email;
                GuardPhone = guardUser.PhoneNumber;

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

            CurrentShift = await ShiftResolver.ResolveForOrgAsync(_context, await ShiftResolver.ResolveOrgIdAsync(_context, User));
        }
    }
}
