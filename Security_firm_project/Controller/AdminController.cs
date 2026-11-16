using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Security_firm_project.Data;
using Security_firm_project.Models;
using Security_firm_project.Services;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Claims;
using System.Threading.Tasks;

namespace Security_firm_project.Controllers
{
    [Authorize(Roles = "Admin,Office")]
    [ServiceFilter(typeof(OfficePermissionFilter))]
    [Route("[controller]")]
    public class AdminController : Controller
    {
        private readonly Security_firm_projectContext _context;
        private readonly IEmailSender _emailSender;
        private readonly ILogger<AdminController> _logger;

        public AdminController(
            Security_firm_projectContext context,
            IEmailSender emailSender,
            ILogger<AdminController> logger)
        {
            _context = context;
            _emailSender = emailSender;
            _logger = logger;
        }

        private int CurrentOrgId { get { var claim = User.Claims.FirstOrDefault(c => c.Type == "OrganizationId"); return claim != null && int.TryParse(claim.Value, out var orgId) ? orgId : -1; } }

        // â”€â”€ Live GPS beacon store (in-memory, per-guard) â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€
        public record LiveGpsEntry(double Lat, double Lng, DateTime UpdatedAt);
        public static readonly System.Collections.Concurrent.ConcurrentDictionary<string, LiveGpsEntry>
            LiveGpsStore = new(StringComparer.OrdinalIgnoreCase);

        public class CoveredSiteInfo
        {
            public string Name { get; set; } = string.Empty;
            public string Group { get; set; } = string.Empty;
            public bool IsDirect => Group == "Direct";
        }

        public class GuardViewModel
        {
            public string Id { get; set; } = string.Empty;
            public string Username { get; set; } = string.Empty;
            public string PhoneNumber { get; set; } = string.Empty;
            public string Email { get; set; } = string.Empty;
            public string AssignedSite { get; set; } = string.Empty;
            public string Role { get; set; } = string.Empty;
            public string Region { get; set; } = string.Empty;
            public string WorkId { get; set; } = string.Empty;
            public int DbUserId { get; set; }
            public List<string> AssignedZones { get; set; } = new();
            public List<int> AssignedZoneIds { get; set; } = new();
            public List<string> AssignedRegions { get; set; } = new();
            public List<int> AssignedRegionIds { get; set; } = new();
            /// <summary>Supervisors: "extra" sites assigned directly that are NOT inside any covered zone (zones are shown on their own).</summary>
            public List<CoveredSiteInfo> CoveredSites { get; set; } = new();

            /// <summary>Next-of-kin contact (null = none recorded).</summary>
            public GuardNextOfKin? NextOfKin { get; set; }

            // From latest DB check-in (fallback)
            public double? LastLatitude { get; set; }
            public double? LastLongitude { get; set; }
            public DateTime? LastSeen { get; set; }
            /// <summary>Check-out time of the guard's latest check-in today (null = still on shift).</summary>
            public DateTime? LastCheckOut { get; set; }
            public bool IsWithinGeofence { get; set; }

            // Live beacon (overrides check-in when available)
            public double? LiveLatitude { get; set; }
            public double? LiveLongitude { get; set; }
            public DateTime? LiveUpdatedAt { get; set; }
            public bool HasLiveGps => LiveLatitude.HasValue && LiveLongitude.HasValue;

            // Effective coords â€” prefer live, fallback to check-in
            public double? EffectiveLat => HasLiveGps ? LiveLatitude : LastLatitude;
            public double? EffectiveLng => HasLiveGps ? LiveLongitude : LastLongitude;
            public bool HasGps => EffectiveLat.HasValue && EffectiveLng.HasValue &&
                                  (EffectiveLat.Value != 0 || EffectiveLng.Value != 0);
            public string GoogleMapsUrl => HasGps
                ? $"https://www.google.com/maps?q={EffectiveLat!.Value},{EffectiveLng!.Value}"
                : "#";
        }

        public class AuditLogItem
        {
            public int Id { get; set; }
            public DateTime Timestamp { get; set; }
            public string Actor { get; set; } = string.Empty;
            public string Category { get; set; } = string.Empty;
            public string Action { get; set; } = string.Empty;
            public string Detail { get; set; } = string.Empty;
            public string Status { get; set; } = "Success";
            // Optional structured fields used by the Audit Logs detail modal (display only)
            public string? SiteName { get; set; }
            public string? Guard { get; set; }
            public string? Notes { get; set; }
            public double? Latitude { get; set; }
            public double? Longitude { get; set; }
            public string? PhotoPath { get; set; }
            public string? ExtraInfo { get; set; }
            public string? DetailUrl { get; set; }
            public string? DetailUrlLabel { get; set; }
        }

        public class SecurityLogItem
        {
            public int Id { get; set; }
            public DateTime Timestamp { get; set; }
            public string Credential { get; set; } = string.Empty; // Login email / username
            public string RoleOrType { get; set; } = string.Empty; // Staff, Admin, Guard, Supervisor, Client
            public string Action { get; set; } = string.Empty;     // User Login, Failed Login Attempt, Guard Login, User Logout
            public string IpAddress { get; set; } = string.Empty;
            public string Status { get; set; } = "Success";        // Success, Failed
            public string Details { get; set; } = string.Empty;
        }

        public class AuditLogsViewModel
        {
            public string ActiveTab { get; set; } = "Activity"; // "Activity" or "Security"
            public List<AuditLogItem> ActivityLogs { get; set; } = new();
            public List<SecurityLogItem> SecurityLogs { get; set; } = new();
            public int TotalActivityCount { get; set; }
            public int TotalSecurityCount { get; set; }
            public int SuccessfulLoginsCount { get; set; }
            public int FailedLoginsCount { get; set; }
            public string CategoryFilter { get; set; } = "";
            public string SearchFilter { get; set; } = "";
            public string DateFilter { get; set; } = "";
            public string StatusFilter { get; set; } = "";
            public string RoleFilter { get; set; } = "";
        }

        public class OverviewViewModel
        {
            public int TotalSites { get; set; }
            public int TotalGuards { get; set; }
            public int TodayCheckIns { get; set; }
            public int HighPriorityIncidents { get; set; }
            public int TotalOBEntries { get; set; }
            public int PendingInvitations { get; set; }
            public int TotalVisitsThisMonth { get; set; }
            public int OpenComplaints { get; set; }

            public List<Attendance> RecentCheckIns { get; set; } = new();
            public List<DigitalOB> RecentIncidents { get; set; } = new();
            public List<ClientComplaints> RecentComplaints { get; set; } = new();
            public List<GuardViewModel> ActiveGuardsToday { get; set; } = new();
            public List<GuardViewModel> OfflineGuardsToday { get; set; } = new();
            public List<AuditLogItem> RecentActivity { get; set; } = new();

            // Shift board (dashboard)
            public string DayShiftLabel { get; set; } = "06:00-18:00";
            public string NightShiftLabel { get; set; } = "18:00-06:00";
            public bool IsDayShiftNow { get; set; } = true;
            public List<SiteShiftStatus> DayShiftSites { get; set; } = new();
            public List<SiteShiftStatus> NightShiftSites { get; set; } = new();
            public int CriticalOpenIncidents { get; set; }
            public int PendingEmergencyExits { get; set; }
            public int SitesShortOfGuards { get; set; }
            public int GuardsInNow { get; set; }
            public int GuardsRequiredNow { get; set; }
            public int OpenCriticalCount { get; set; }
            public int OpenHighCount { get; set; }
            public int OpenOtherCount { get; set; }
            public List<DigitalOB> CriticalItems { get; set; } = new();
            public List<EmergencyExitRequest> PendingExitItems { get; set; } = new();
        }

        public class ShiftGuardEntry
        {
            public string Guard { get; set; } = "";
            public DateTime CheckInUtc { get; set; }
            public bool CheckedOut { get; set; }
        }

        public class SiteShiftStatus
        {
            public int SiteId { get; set; }
            public string SiteName { get; set; } = "";
            public int Required { get; set; }
            public int CheckedIn { get; set; }
            public List<string> Guards { get; set; } = new();
            public int? ZoneId { get; set; }
            public string? ZoneName { get; set; }
            public List<ShiftGuardEntry> Entries { get; set; } = new();
            /// <summary>"met", "short" or "none".</summary>
            public string Status => CheckedIn <= 0 && Required > 0 ? "none" : CheckedIn >= Required ? "met" : "short";
            /// <summary>Eligible temporary cover guards (not checked in). Cross-site labeled.</summary>
            public List<GuardCoverAssignment.Candidate> CoverCandidates { get; set; } = new();
            public List<GuardCoverAssignment.MissingGuard> MissingGuards { get; set; } = new();
            public List<string> CoverDescriptions { get; set; } = new();
        }

        // ???????????????????????????????????????????????????????????????????????
        //  OVERVIEW DASHBOARD TAB (Default Landing)
        // ???????????????????????????????????????????????????????????????????????

        [HttpGet("")]
        [HttpGet("Dashboard")]
        public async Task<IActionResult> Dashboard()
        {
            var today = DateTime.UtcNow.Date;
            var monthStart = new DateTime(DateTime.UtcNow.Year, DateTime.UtcNow.Month, 1, 0, 0, 0, DateTimeKind.Utc);

            var orgId = CurrentOrgId; var totalSites = await _context.Site.CountAsync(s => s.OrganizationId == orgId);
            var todayCheckIns = await _context.Attendance.Include(a => a.Site).CountAsync(a => a.Timestamp >= today && a.Site != null && a.Site.OrganizationId == orgId);
            var highPriorityIncidents = await _context.DigitalOB.Include(o => o.Site).CountAsync(o => (o.Priority == "High" || o.Priority == "Critical") && o.Site != null && o.Site.OrganizationId == orgId);
            var totalOBEntries = await _context.DigitalOB.Include(o => o.Site).CountAsync(o => o.Site != null && o.Site.OrganizationId == orgId);
            var visitsThisMonth = await _context.Supervisorvisits.Include(v => v.Site).CountAsync(v => v.VisitTime >= monthStart && v.Site != null && v.Site.OrganizationId == orgId);
            var openComplaints = await _context.ClientComplaints.Include(c => c.Site).CountAsync(c => c.Status == "Open" && c.Site != null && c.Site.OrganizationId == orgId)
                + await _context.DigitalOB.Include(o => o.Site).CountAsync(o => o.EntryType == "Complaint" && o.Status != "Resolved" && o.Site != null && o.Site.OrganizationId == orgId);

            int pendingInvites = 0;
            try
            {
                pendingInvites = await _context.ClientInvitations.CountAsync(i => !i.IsUsed && i.ExpiresAt > DateTime.UtcNow);
            }
            catch { }

            // Load company guards from DB (tenant-scoped). In-memory AccountController.Users
            // only holds legacy demo accounts for org 1/2 and misses real tenant staff (e.g. Annex org 6).
            var guardMap = new Dictionary<string, GuardViewModel>(StringComparer.OrdinalIgnoreCase);
            var dbGuards = await _context.Users
                .Where(u => u.Role == "Guard" && u.OrganizationId == orgId)
                .ToListAsync();
            foreach (var g in dbGuards)
            {
                var uName = !string.IsNullOrEmpty(g.Username) ? g.Username : (g.Email?.Split('@')[0] ?? "guard");
                guardMap[uName] = new GuardViewModel
                {
                    Id = uName,
                    Username = uName,
                    PhoneNumber = g.PhoneNumber ?? "",
                    Email = g.Email ?? "",
                    AssignedSite = g.AssignedSite ?? "",
                    Role = g.Role,
                    Region = g.Region ?? ""
                };
            }
            foreach (var u in Security_firm_project.Controllers.AccountController.Users
                .Where(u => u.Value.Role == "Guard"
                    && Security_firm_project.Controllers.AccountController.UserOrganizations.TryGetValue(u.Key, out var userOrgId)
                    && userOrgId == orgId))
            {
                if (guardMap.ContainsKey(u.Key)) continue;
                var key = u.Key.Contains("@") ? u.Key.Split('@')[0] : u.Key;
                if (guardMap.ContainsKey(key)) continue;
                guardMap[u.Key] = new GuardViewModel
                {
                    Id = u.Key,
                    Username = key,
                    Email = u.Key.Contains("@") ? u.Key : "",
                    AssignedSite = u.Value.AssignedSite,
                    Role = u.Value.Role,
                    Region = u.Value.Region
                };
            }
            var allGuards = guardMap.Values.OrderBy(g => g.Id).ToList();

            var recentCheckIns = await _context.Attendance.Include(a => a.Site).Where(a => a.Site != null && a.Site.OrganizationId == orgId).OrderByDescending(a => a.Timestamp).Take(6).ToListAsync();
            var recentIncidents = await _context.DigitalOB.Include(d => d.Site).Where(d => d.Site != null && d.Site.OrganizationId == orgId).OrderByDescending(d => d.Timestamp).Take(6).ToListAsync();

            var todayAttendanceList = await _context.Attendance
                .Include(a => a.Site)
                .Where(a => a.Timestamp >= today && a.Site != null && a.Site.OrganizationId == orgId)
                .OrderByDescending(a => a.Timestamp)
                .ToListAsync();

            var latestCheckInMap = todayAttendanceList
                .GroupBy(a => a.GuardId.ToLower())
                .ToDictionary(g => g.Key, g => g.First());

            foreach (var g in allGuards)
            {
                Attendance? att = null;
                if (latestCheckInMap.TryGetValue(g.Id.ToLower(), out att)
                    || (!string.IsNullOrEmpty(g.Username) && latestCheckInMap.TryGetValue(g.Username.ToLower(), out att))
                    || (!string.IsNullOrEmpty(g.Email) && latestCheckInMap.TryGetValue(g.Email.ToLower(), out att)))
                {
                    g.LastLatitude = att!.Latitude;
                    g.LastLongitude = att.Longitude;
                    g.LastSeen = att.Timestamp;
                    g.LastCheckOut = att.CheckOutTimestamp;
                    g.IsWithinGeofence = att.IsWithinGeofence;
                    if (string.IsNullOrEmpty(g.AssignedSite) && att.Site != null)
                    {
                        g.AssignedSite = att.Site.Name;
                    }
                }

                // Populate live beacon if present and fresh (< 5 min)
                if ((LiveGpsStore.TryGetValue(g.Id, out var liveEntry)
                    || (!string.IsNullOrEmpty(g.Username) && LiveGpsStore.TryGetValue(g.Username, out liveEntry))
                    || (!string.IsNullOrEmpty(g.Email) && LiveGpsStore.TryGetValue(g.Email, out liveEntry)))
                    && (DateTime.UtcNow - liveEntry.UpdatedAt).TotalMinutes < 5)
                {
                    g.LiveLatitude  = liveEntry.Lat;
                    g.LiveLongitude = liveEntry.Lng;
                    g.LiveUpdatedAt = liveEntry.UpdatedAt;
                }
            }

            var todayCheckedInGuardIds = todayAttendanceList
                .Where(a => a.IsWithinGeofence)
                .Select(a => a.GuardId.ToLower())
                .Distinct()
                .ToHashSet(StringComparer.OrdinalIgnoreCase);

            bool IsCheckedIn(GuardViewModel g) =>
                todayCheckedInGuardIds.Contains(g.Id)
                || (!string.IsNullOrEmpty(g.Username) && todayCheckedInGuardIds.Contains(g.Username))
                || (!string.IsNullOrEmpty(g.Email) && todayCheckedInGuardIds.Contains(g.Email));

            var activeGuards = allGuards.Where(IsCheckedIn).ToList();
            var offlineGuards = allGuards.Where(g => !IsCheckedIn(g)).ToList();

            var recentAudit = new List<AuditLogItem>(); // dashboard no longer shows the audit feed

            var recentComplaints = new List<ClientComplaints>(); // complaints table removed from dashboard

            // ---- Shift board: guards checked in vs required, per site, for the day and night shift ----
            var shiftSched = await _context.ShiftSchedules.AsNoTracking().FirstOrDefaultAsync(s => s.OrganizationId == orgId);
            var dayStartT = shiftSched?.DayStart ?? new TimeSpan(6, 0, 0);
            var nightStartT = shiftSched?.NightStart ?? shiftSched?.DayEnd ?? new TimeSpan(18, 0, 0);
            if (nightStartT <= dayStartT) nightStartT = dayStartT.Add(TimeSpan.FromHours(12));
            var eatNow = KenyaTime.Now();
            var eatToday = eatNow.Date;
            var eatOffset = TimeSpan.FromHours(3);
            var early = TimeSpan.FromHours(1); // early check-in tolerance; windows stay disjoint
            var dayWinStart = DateTime.SpecifyKind(eatToday + dayStartT - early - eatOffset, DateTimeKind.Utc);
            var dayWinEnd = DateTime.SpecifyKind(eatToday + nightStartT - early - eatOffset, DateTimeKind.Utc);
            // Night shift shown: the one that started this evening, or (before the day shift starts) last night's.
            var nightBase = eatNow.TimeOfDay < dayStartT - early ? eatToday.AddDays(-1) : eatToday;
            var nightWinStart = DateTime.SpecifyKind(nightBase + nightStartT - early - eatOffset, DateTimeKind.Utc);
            var nightWinEnd = DateTime.SpecifyKind(nightBase.AddDays(1) + dayStartT - early - eatOffset, DateTimeKind.Utc);
            var isDayNow = eatNow.TimeOfDay >= dayStartT - early && eatNow.TimeOfDay < nightStartT - early;

            var winFrom = dayWinStart < nightWinStart ? dayWinStart : nightWinStart;
            var winTo = dayWinEnd > nightWinEnd ? dayWinEnd : nightWinEnd;
            var shiftAtt = await _context.Attendance.AsNoTracking()
                .Where(a => a.SiteId != null && a.Timestamp >= winFrom && a.Timestamp < winTo && a.Site != null && a.Site.OrganizationId == orgId)
                .Select(a => new { SiteId = a.SiteId!.Value, a.GuardId, a.Timestamp, a.CheckOutTimestamp })
                .ToListAsync();
            var boardSites = await _context.Site.AsNoTracking()
                .Where(s => s.OrganizationId == orgId)
                .OrderBy(s => s.Name)
                .Select(s => new { s.Id, s.Name, s.DayGuardsRequired, s.NightGuardsRequired, s.ZoneId, ZoneName = s.Zone != null ? s.Zone.Name : null })
                .ToListAsync();

            List<SiteShiftStatus> BuildShift(DateTime from, DateTime to, bool day)
            {
                var bySite = shiftAtt.Where(a => a.Timestamp >= from && a.Timestamp < to)
                    .GroupBy(a => a.SiteId)
                    .ToDictionary(g => g.Key, g => g.Select(x => x.GuardId).Where(x => !string.IsNullOrWhiteSpace(x)).Distinct(StringComparer.OrdinalIgnoreCase).ToList());
                var recBySite = shiftAtt.Where(a => a.Timestamp >= from && a.Timestamp < to && !string.IsNullOrWhiteSpace(a.GuardId)).GroupBy(a => a.SiteId).ToDictionary(g => g.Key, g => g.ToList());
                return boardSites
                    .Select(s =>
                    {
                        var guards = bySite.TryGetValue(s.Id, out var gl) ? gl : new List<string>();
                        var entries = recBySite.TryGetValue(s.Id, out var rl)
                            ? rl.GroupBy(r => r.GuardId, StringComparer.OrdinalIgnoreCase).Select(g => g.OrderByDescending(r => r.Timestamp).First())
                                .Select(r => new ShiftGuardEntry { Guard = r.GuardId, CheckInUtc = r.Timestamp, CheckedOut = r.CheckOutTimestamp != null }).OrderBy(e => e.CheckInUtc).ToList()
                            : new List<ShiftGuardEntry>();
                        return new SiteShiftStatus { SiteId = s.Id, SiteName = s.Name, Required = day ? s.DayGuardsRequired : s.NightGuardsRequired, CheckedIn = guards.Count, Guards = guards, ZoneId = s.ZoneId, ZoneName = s.ZoneName, Entries = entries };
                    })
                    .Where(x => x.Required > 0 || x.CheckedIn > 0)
                    .ToList();
            }
            var dayBoard = BuildShift(dayWinStart, dayWinEnd, true);
            var nightBoard = BuildShift(nightWinStart, nightWinEnd, false);
            var criticalOpen = await _context.DigitalOB.CountAsync(o => o.Priority == "Critical" && o.Status != "Resolved" && o.Site != null && o.Site.OrganizationId == orgId);
            int pendingExits = 0;
            try { pendingExits = await _context.EmergencyExitRequests.CountAsync(r => r.OrganizationId == orgId && r.Status == "Pending"); } catch { }
            var openByPrio = await _context.DigitalOB.Where(o => o.Status != "Resolved" && o.Site != null && o.Site.OrganizationId == orgId)
                .GroupBy(o => o.Priority).Select(g => new { P = g.Key, C = g.Count() }).ToListAsync();
            var criticalItems = await _context.DigitalOB.AsNoTracking().Include(o => o.Site)
                .Where(o => o.Priority == "Critical" && o.Status != "Resolved" && o.Site != null && o.Site.OrganizationId == orgId)
                .OrderBy(o => o.Timestamp).Take(3).ToListAsync();
            var pendingExitItems = new List<EmergencyExitRequest>();
            try { pendingExitItems = await _context.EmergencyExitRequests.AsNoTracking().Include(r => r.Site).Where(r => r.OrganizationId == orgId && r.Status == "Pending").OrderBy(r => r.RequestedAt).Take(3).ToListAsync(); } catch { }
            var curBoard = isDayNow ? dayBoard : nightBoard;

            // Temporary shift cover (Digital OB "Guard Cover") â€” never mutates AssignedSite.
            // Attach candidates / covers to the current-shift board so Assign cover is inline.
            try
            {
                var shortSites = curBoard.Where(x => x.CheckedIn < x.Required).Select(x => x.SiteId).ToHashSet();
                var coverSites = await _context.Site.Where(s => s.OrganizationId == orgId && shortSites.Contains(s.Id)).ToListAsync();
                if (coverSites.Count > 0)
                {
                    var states = await GuardCoverAssignment.LoadStatesAsync(_context, User, coverSites, allowCrossSite: true);
                    var byId = states.ToDictionary(st => st.Site.Id);
                    foreach (var row in curBoard)
                    {
                        if (!byId.TryGetValue(row.SiteId, out var st)) continue;
                        row.CoverCandidates = st.Candidates;
                        row.MissingGuards = st.NotOnSite;
                        row.CoverDescriptions = st.Covers.Select(c => c.Description ?? "").Where(d => d.Length > 0).ToList();
                        // Prefer live on-site (open check-ins) for missing math when cover UI is shown.
                        if (st.OnSiteCount != row.CheckedIn && st.OnSiteCount >= 0)
                        {
                            // Keep board CheckedIn as historical window count; missing alert uses Max(Required-CheckedIn, Required-OnSite).
                        }
                    }
                }
                // Also show existing covers on sites that are already met (so admin sees "covers this shift").
                var allCurIds = curBoard.Select(x => x.SiteId).ToHashSet();
                var allCurSites = await _context.Site.Where(s => s.OrganizationId == orgId && allCurIds.Contains(s.Id)).ToListAsync();
                if (allCurSites.Count > 0)
                {
                    var allStates = await GuardCoverAssignment.LoadStatesAsync(_context, User, allCurSites, allowCrossSite: true);
                    foreach (var st in allStates)
                    {
                        var row = curBoard.FirstOrDefault(r => r.SiteId == st.Site.Id);
                        if (row == null) continue;
                        if (row.CoverCandidates.Count == 0) row.CoverCandidates = st.Candidates;
                        if (row.MissingGuards.Count == 0) row.MissingGuards = st.NotOnSite;
                        if (row.CoverDescriptions.Count == 0)
                            row.CoverDescriptions = st.Covers.Select(c => c.Description ?? "").Where(d => d.Length > 0).ToList();
                    }
                }
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Failed to load shift cover candidates for admin dashboard");
            }

            var vm = new OverviewViewModel
            {
                TotalSites = totalSites,
                TotalGuards = allGuards.Count,
                TodayCheckIns = todayCheckIns,
                HighPriorityIncidents = highPriorityIncidents,
                TotalOBEntries = totalOBEntries,
                PendingInvitations = pendingInvites,
                TotalVisitsThisMonth = visitsThisMonth,
                OpenComplaints = openComplaints,
                RecentCheckIns = recentCheckIns,
                RecentIncidents = recentIncidents,
                RecentComplaints = recentComplaints,
                ActiveGuardsToday = activeGuards,
                OfflineGuardsToday = offlineGuards,
                RecentActivity = recentAudit,
                DayShiftLabel = $"{dayStartT:hh\\:mm}-{nightStartT:hh\\:mm}",
                NightShiftLabel = $"{nightStartT:hh\\:mm}-{dayStartT:hh\\:mm}",
                IsDayShiftNow = isDayNow,
                DayShiftSites = dayBoard,
                NightShiftSites = nightBoard,
                CriticalOpenIncidents = criticalOpen,
                PendingEmergencyExits = pendingExits,
                GuardsInNow = curBoard.Sum(x => x.Entries.Count(e => !e.CheckedOut)),
                GuardsRequiredNow = curBoard.Sum(x => x.Required),
                OpenCriticalCount = openByPrio.Where(x => x.P == "Critical").Sum(x => x.C),
                OpenHighCount = openByPrio.Where(x => x.P == "High").Sum(x => x.C),
                OpenOtherCount = openByPrio.Where(x => x.P != "Critical" && x.P != "High").Sum(x => x.C),
                CriticalItems = criticalItems,
                PendingExitItems = pendingExitItems,
                SitesShortOfGuards = (isDayNow ? dayBoard : nightBoard).Count(x => x.CheckedIn < x.Required)
            };

            { var vToday = KenyaTime.Today(); ViewBag.VisitorsToday = await (await GuardVisitorsAsync(orgId)).CountAsync(v => v.TimeIn >= vToday && v.TimeIn < vToday.AddDays(1)); }
            // Top panel lists only unread notifications; read ones stay in the DB and appear in the collapsed history.
            ViewBag.Notifications = await _context.AdminNotifications.Where(Security_firm_project.Data.Security_firm_projectContext.AdminBellAllowed).Where(n => n.OrganizationId == orgId && n.ReadAt == null).OrderByDescending(n => n.CreatedAt).Take(50).ToListAsync();
            ViewBag.UnreadNotifications = await _context.AdminNotifications.Where(Security_firm_project.Data.Security_firm_projectContext.AdminBellAllowed).CountAsync(n => n.OrganizationId == orgId && n.ReadAt == null);
            ViewBag.ActiveTab = "Overview";
            return View(vm);
        }

        // ???????????????????????????????????????????????????????????????????????
        //  GUARDS TAB
        // ???????????????????????????????????????????????????????????????????????

        [HttpGet("Index")]
        [HttpGet("Guards")]
        public async Task<IActionResult> Index()
        {
            var orgId = CurrentOrgId;
            var sites = await _context.Site.Where(s => s.OrganizationId == orgId).ToListAsync();
            ViewBag.AvailableSites = sites;

            var guardMap = new Dictionary<string, GuardViewModel>(StringComparer.OrdinalIgnoreCase);

            var dbGuards = await _context.Users
                .Where(u => u.Role == "Guard" && u.OrganizationId == orgId)
                .ToListAsync();

            var dbGuardIds = dbGuards.Select(u => u.Id).ToList();
            var nokByUser = await _context.GuardNextOfKin.Where(k => dbGuardIds.Contains(k.UserId)).ToDictionaryAsync(k => k.UserId);

            foreach (var g in dbGuards)
            {
                var uName = !string.IsNullOrEmpty(g.Username) ? g.Username : g.Email?.Split('@')[0] ?? "guard";
                var phone = g.PhoneNumber ?? "";
                if (string.IsNullOrEmpty(phone) && Security_firm_project.Services.AccountData.Guards.TryGetValue(uName, out var gc)) phone = gc.PhoneNumber;

                guardMap[uName] = new GuardViewModel
                {
                    Id = uName,
                    Username = uName,
                    PhoneNumber = phone,
                    Email = g.Email ?? "",
                    AssignedSite = g.AssignedSite ?? "",
                    Role = g.Role,
                    Region = g.Region ?? "",
                    WorkId = g.WorkId ?? "",
                    NextOfKin = nokByUser.TryGetValue(g.Id, out var nk) ? nk : null
                };
            }

            foreach (var g in Security_firm_project.Services.AccountData.Guards.Values)
            {
                if (!string.IsNullOrEmpty(g.Email) && Security_firm_project.Controllers.AccountController.UserOrganizations.TryGetValue(g.Email, out var userOrgId) && userOrgId == orgId)
                {
                    if (!guardMap.ContainsKey(g.Username))
                    {
                        guardMap[g.Username] = new GuardViewModel
                        {
                            Id = g.Username,
                            Username = g.Username,
                            PhoneNumber = g.PhoneNumber,
                            Email = g.Email,
                            AssignedSite = g.AssignedSite,
                            Role = "Guard",
                            Region = g.Region
                        };
                    }
                }
            }

            var today = DateTime.UtcNow.Date;
            var todayAttendanceList = await _context.Attendance
                .Include(a => a.Site)
                .Where(a => a.Site != null && a.Site.OrganizationId == orgId && a.Timestamp >= today)
                .OrderByDescending(a => a.Timestamp)
                .ToListAsync();

            foreach (var g in guardMap.Values)
            {
                var att = todayAttendanceList.FirstOrDefault(a =>
                    a.GuardId.Equals(g.Id, StringComparison.OrdinalIgnoreCase) ||
                    (!string.IsNullOrEmpty(g.Email) && a.GuardId.Equals(g.Email, StringComparison.OrdinalIgnoreCase)));

                if (att != null)
                {
                    g.LastLatitude = att.Latitude;
                    g.LastLongitude = att.Longitude;
                    g.LastSeen = att.Timestamp;
                    g.LastCheckOut = att.CheckOutTimestamp;
                    g.IsWithinGeofence = att.IsWithinGeofence;
                    if (string.IsNullOrEmpty(g.AssignedSite) && att.Site != null)
                    {
                        g.AssignedSite = att.Site.Name;
                    }
                }

                // Populate live beacon if present and fresh (< 5 min)
                if (LiveGpsStore.TryGetValue(g.Id, out var liveEntry)
                    && (DateTime.UtcNow - liveEntry.UpdatedAt).TotalMinutes < 5)
                {
                    g.LiveLatitude  = liveEntry.Lat;
                    g.LiveLongitude = liveEntry.Lng;
                    g.LiveUpdatedAt = liveEntry.UpdatedAt;
                }
            }

            var guards = guardMap.Values.OrderBy(g => g.Username).ToList();

            ViewBag.ActiveTab = "Guards";
            ViewBag.CurrentOrgId = orgId;
            return View(guards);
        }

        // ????????????????????????????????????????????????????????????????
        //  ADD GUARD / SUPERVISOR ACTIONS
        // ????????????????????????????????????????????????????????????????

        // GET: Admin/AddGuard
        [HttpGet("AddGuard")]
        public IActionResult AddGuard()
        {
            var orgId = CurrentOrgId;
            ViewBag.AvailableSites = _context.Site.Include(s => s.Zone).Where(s => s.OrganizationId == orgId).OrderBy(s => s.Name).ToList();
            ViewBag.AvailableZones = _context.Zones.Where(z => z.OrganizationId == orgId).OrderBy(z => z.Name).ToList();
            ViewBag.AvailableRegions = _context.Regions.Where(r => r.OrganizationId == orgId && r.IsActive).OrderBy(r => r.Name).ToList();
            return View();
        }

        /// <summary>
        /// Normalize guard phone: trim, map leading letter O/o to digit 0, keep digits (optional leading +).
        /// Returns null if not a plausible phone after normalization.
        /// </summary>
        private static string? NormalizeGuardPhone(string? raw)
        {
            if (string.IsNullOrWhiteSpace(raw)) return null;
            var s = raw.Trim();
            if (s.Length > 0 && (s[0] == 'O' || s[0] == 'o'))
                s = '0' + s.Substring(1);
            var chars = new System.Text.StringBuilder();
            for (int i = 0; i < s.Length; i++)
            {
                char c = s[i];
                if (char.IsDigit(c)) chars.Append(c);
                else if (c == '+' && chars.Length == 0) chars.Append(c);
                else if (c == ' ' || c == '-' || c == '(' || c == ')') continue;
                else return null;
            }
            var normalized = chars.ToString();
            var digits = normalized.StartsWith("+") ? normalized.Substring(1) : normalized;
            if (digits.Length < 9 || digits.Length > 15) return null;
            return normalized;
        }

        /// <summary>Validate a Work ID (required, format, unique among the org's guards). Returns an error message or null.
        /// Guards not yet backfilled are matched by their username suffix (Name.WorkId).</summary>
        private async Task<string?> ValidateWorkIdAsync(string? wid, int? excludeUserId)
        {
            if (string.IsNullOrEmpty(wid)) return "Work ID (guard number) is required.";
            if (wid.Length > 30 || !System.Text.RegularExpressions.Regex.IsMatch(wid, "^[A-Za-z0-9_-]+$"))
                return "Work ID may only contain letters, numbers, '-' or '_' (max 30 characters).";
            var orgId = CurrentOrgId; var wl = wid.ToLower(); var suffix = "." + wl;
            var taken = await _context.Users.AnyAsync(u => u.OrganizationId == orgId && (excludeUserId == null || u.Id != excludeUserId)
                && ((u.WorkId != null && u.WorkId.ToLower() == wl)
                    || (u.WorkId == null && u.Role == "Guard" && u.Username != null && u.Username.ToLower().EndsWith(suffix))));
            return taken ? $"Work ID {wid} is already used by another guard in your organisation." : null;
        }

        // POST: Admin/AddGuard
        [HttpPost("AddGuard")]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> AddGuard(string? username, string? phoneNumber, string? email, string? password, string? region, int? siteId, string? guardEmailOptional = null, [Bind(Prefix = "nok")] NextOfKinInput? nok = null, string? guardName = null, string? workId = null)
        {
            nok ??= new NextOfKinInput();
            ViewBag.Nok = nok; // re-fill the Next of kin section if the form is shown again
            var nokErrors = nok.Validate();
            if (nokErrors.Count > 0)
            {
                foreach (var e in nokErrors) ModelState.AddModelError("", e);
                ViewBag.AvailableSites = _context.Site.Include(s => s.Zone).Where(s => s.OrganizationId == CurrentOrgId).OrderBy(s => s.Name).ToList(); ViewBag.AvailableZones = _context.Zones.Where(z => z.OrganizationId == CurrentOrgId).OrderBy(z => z.Name).ToList(); ViewBag.AvailableRegions = _context.Regions.Where(r => r.OrganizationId == CurrentOrgId && r.IsActive).OrderBy(r => r.Name).ToList();
                return View();
            }
            // The form posts the email as "guardEmailOptional" so browsers do not autofill a saved login email into it.
            if (string.IsNullOrWhiteSpace(email)) email = guardEmailOptional;
            // Login username is built as GuardName.WorkId (e.g. Ronoo.202); Work ID is required and unique within the org.
            var wid = workId?.Trim();
            if (!string.IsNullOrWhiteSpace(guardName) || !string.IsNullOrEmpty(wid))
            {
                ViewBag.GuardName = guardName; ViewBag.WorkId = wid;
                var gname = guardName?.Trim() ?? string.Empty;
                var widErr = await ValidateWorkIdAsync(wid, null);
                if (widErr == null && (gname.Length == 0 || !System.Text.RegularExpressions.Regex.IsMatch(gname, "^[A-Za-z0-9_-]+$")))
                    widErr = "Guard name is required and may only contain letters, numbers, '-' or '_' (no spaces or dots).";
                if (widErr != null)
                {
                    ModelState.AddModelError("", widErr);
                    ViewBag.AvailableSites = _context.Site.Include(s => s.Zone).Where(s => s.OrganizationId == CurrentOrgId).OrderBy(s => s.Name).ToList(); ViewBag.AvailableZones = _context.Zones.Where(z => z.OrganizationId == CurrentOrgId).OrderBy(z => z.Name).ToList(); ViewBag.AvailableRegions = _context.Regions.Where(r => r.OrganizationId == CurrentOrgId && r.IsActive).OrderBy(r => r.Name).ToList();
                    return View();
                }
                username = gname + "." + wid;
            }
            var uName = (username ?? email?.Split('@')[0])?.Trim() ?? string.Empty;
            var phoneNorm = NormalizeGuardPhone(phoneNumber);
            var phone = phoneNorm ?? string.Empty;
            // Email is optional for guards: never invent one (guards log in with username + phone).
            string? mail = !string.IsNullOrWhiteSpace(email) ? email.Trim().ToLower() : null;
            if (mail != null && !new System.ComponentModel.DataAnnotations.EmailAddressAttribute().IsValid(mail))
            {
                ModelState.AddModelError("", "Enter a valid email address, or leave Email empty.");
                ViewBag.AvailableSites = _context.Site.Include(s => s.Zone).Where(s => s.OrganizationId == CurrentOrgId).OrderBy(s => s.Name).ToList(); ViewBag.AvailableZones = _context.Zones.Where(z => z.OrganizationId == CurrentOrgId).OrderBy(z => z.Name).ToList(); ViewBag.AvailableRegions = _context.Regions.Where(r => r.OrganizationId == CurrentOrgId && r.IsActive).OrderBy(r => r.Name).ToList();
                return View();
            }
            if (!string.IsNullOrWhiteSpace(password))
            {
                var pwError = PasswordPolicy.Validate(password);
                if (pwError != null)
                {
                    ModelState.AddModelError("", pwError);
                    ViewBag.AvailableSites = _context.Site.Include(s => s.Zone).Where(s => s.OrganizationId == CurrentOrgId).OrderBy(s => s.Name).ToList(); ViewBag.AvailableZones = _context.Zones.Where(z => z.OrganizationId == CurrentOrgId).OrderBy(z => z.Name).ToList(); ViewBag.AvailableRegions = _context.Regions.Where(r => r.OrganizationId == CurrentOrgId && r.IsActive).OrderBy(r => r.Name).ToList();
                    return View();
                }
            }
            var pwd = !string.IsNullOrWhiteSpace(password) ? password : (!string.IsNullOrWhiteSpace(phone) ? phone : "Guard@123");

            if (string.IsNullOrWhiteSpace(uName) || phoneNorm == null)
            {
                ModelState.AddModelError("", "Username and a valid phone number are required. Use digits (optional +); a leading letter O is corrected to 0.");
                ViewBag.AvailableSites = _context.Site.Include(s => s.Zone).Where(s => s.OrganizationId == CurrentOrgId).OrderBy(s => s.Name).ToList(); ViewBag.AvailableZones = _context.Zones.Where(z => z.OrganizationId == CurrentOrgId).OrderBy(z => z.Name).ToList(); ViewBag.AvailableRegions = _context.Regions.Where(r => r.OrganizationId == CurrentOrgId && r.IsActive).OrderBy(r => r.Name).ToList();
                return View();
            }

            var existing = await _context.Users.FirstOrDefaultAsync(u =>
                (u.Username != null && u.Username.ToLower() == uName.ToLower()) ||
                (mail != null && u.Email != null && u.Email.ToLower() == mail));

            if (existing != null)
            {
                ModelState.AddModelError("", "A user with this username or email already exists.");
                ViewBag.AvailableSites = _context.Site.Include(s => s.Zone).Where(s => s.OrganizationId == CurrentOrgId).OrderBy(s => s.Name).ToList(); ViewBag.AvailableZones = _context.Zones.Where(z => z.OrganizationId == CurrentOrgId).OrderBy(z => z.Name).ToList(); ViewBag.AvailableRegions = _context.Regions.Where(r => r.OrganizationId == CurrentOrgId && r.IsActive).OrderBy(r => r.Name).ToList();
                return View();
            }

            string assignedSite = string.Empty;
            if (siteId.HasValue)
            {
                var site = await _context.Site.FirstOrDefaultAsync(s => s.Id == siteId.Value);
                if (_context.IsInCurrentTenant(site)) assignedSite = site!.Name;
            }

            // Store an Identity hash (never plaintext). Guard portal login still uses username+phone;
            // the hash is for staff-tab / fallback password paths and ResetGuardLogin consistency.
            var hasher = new Microsoft.AspNetCore.Identity.PasswordHasher<User>();
            var newUser = new User
            {
                Username = uName,
                PhoneNumber = phone,
                Email = mail,
                PasswordHash = hasher.HashPassword(null!, pwd),
                Role = "Guard",
                AssignedSite = assignedSite,
                Region = region ?? string.Empty,
                WorkId = string.IsNullOrEmpty(wid) ? null : wid,
                OrganizationId = CurrentOrgId
            };
            _context.Users.Add(newUser);
            await _context.SaveChangesAsync();

            if (!nok.IsEmpty)
            {
                var kin = new GuardNextOfKin { UserId = newUser.Id, CreatedAt = DateTime.UtcNow, UpdatedBy = User.Identity?.Name };
                nok.ApplyTo(kin);
                _context.GuardNextOfKin.Add(kin);
                await _context.SaveChangesAsync();
                await LogAuditAsync("Administration", "Guard Next of Kin Added", $"Next of kin recorded for guard {uName}: {kin.FullName} ({kin.RelationshipDisplay})");
            }

            AccountController.Users[uName.ToLower()] = (phone, "Guard", assignedSite, region ?? string.Empty);
            if (!string.IsNullOrEmpty(mail))
                AccountController.Users[mail] = (phone, "Guard", assignedSite, region ?? string.Empty);

            AccountController.UserOrganizations[uName.ToLower()] = CurrentOrgId;
            if (!string.IsNullOrEmpty(mail))
                AccountController.UserOrganizations[mail] = CurrentOrgId;

            Security_firm_project.Services.AccountData.Guards[uName.ToLower()] = new Security_firm_project.Services.AccountData.GuardCredential
            {
                Username = uName,
                PhoneNumber = phone,
                Email = mail ?? string.Empty,
                AssignedSite = assignedSite,
                Region = region ?? string.Empty
            };

            TempData["Success"] = "Guard '" + uName + "' created successfully. Login: Username '" + uName + "' and Phone '" + phone + "'.";
            return RedirectToAction(nameof(Index));
        }



        // ----------------------------------------------------------------
        //  GUARD NEXT OF KIN (view / add / edit / remove)
        // ----------------------------------------------------------------

        /// <summary>Finds a guard in the admin's organization by username or email (tenant-safe).</summary>
        private async Task<User?> FindOrgGuardAsync(string? username)
        {
            var key = (username ?? "").Trim().ToLower();
            if (key.Length == 0) return null;
            var orgId = CurrentOrgId;
            return await _context.Users.FirstOrDefaultAsync(u => u.Role == "Guard" && u.OrganizationId == orgId &&
                ((u.Username != null && u.Username.ToLower() == key) || (u.Email != null && u.Email.ToLower() == key)));
        }

        /// <summary>Row for the Next of Kin search page.</summary>
        public class NextOfKinGuardRow
        {
            public string Username { get; set; } = string.Empty;
            public string Display { get; set; } = string.Empty;
            public string? Email { get; set; }
            public string? AssignedSite { get; set; }
            public bool HasNextOfKin { get; set; }
        }

        // GET: Admin/NextOfKin?q=wanj&username=Wanjiru.115
        // Search the organization's guards by name/username/email; selecting one shows the masked next-of-kin card.
        // Editing reuses GuardNextOfKin; reveal uses RevealNextOfKin / RevealId (audited).
        [HttpGet("NextOfKin")]
        public async Task<IActionResult> NextOfKin(string? q, string? username)
        {
            var orgId = CurrentOrgId;
            var rows = await _context.Users.AsNoTracking()
                .Where(u => u.Role == "Guard" && u.OrganizationId == orgId)
                .Select(u => new NextOfKinGuardRow
                {
                    Username = u.Username ?? u.Email ?? "",
                    Display = u.Username ?? u.Email ?? ("#" + u.Id),
                    Email = u.Email,
                    AssignedSite = u.AssignedSite,
                    HasNextOfKin = _context.GuardNextOfKin.Any(k => k.UserId == u.Id)
                })
                .OrderBy(r => r.Display)
                .ToListAsync();
            var term = (q ?? "").Trim();
            ViewBag.Query = term;
            if (term.Length > 0)
                rows = rows.Where(r => r.Display.Contains(term, StringComparison.OrdinalIgnoreCase)
                    || (r.Email ?? "").Contains(term, StringComparison.OrdinalIgnoreCase)).ToList();

            User? selected = null;
            GuardNextOfKin? kin = null;
            if (!string.IsNullOrWhiteSpace(username))
            {
                selected = await FindOrgGuardAsync(username);
                if (selected == null) TempData["Error"] = "Guard not found in your organization.";
                else kin = await _context.GuardNextOfKin.AsNoTracking().FirstOrDefaultAsync(k => k.UserId == selected.Id);
            }
            ViewBag.Selected = selected;
            ViewBag.SelectedKey = selected == null ? null : (selected.Username ?? selected.Email);
            ViewBag.Kin = kin;
            ViewBag.UpdatedInfo = kin == null ? null : $"{(kin.UpdatedAt ?? kin.CreatedAt).ToLocalTime():dd MMM yyyy HH:mm}{(string.IsNullOrEmpty(kin.UpdatedBy) ? "" : " by " + kin.UpdatedBy)}";
            ViewBag.ActiveTab = "NextOfKin";
            return View(rows);
        }

        // GET: Admin/GuardNextOfKin?username=guard1[&edit=true]
        // Without edit=true an existing record is shown only as the masked card (no form, so no full values in the page).
        [HttpGet("GuardNextOfKin")]
        public async Task<IActionResult> GuardNextOfKin(string? username, bool edit = false)
        {
            var guard = await FindOrgGuardAsync(username);
            if (guard == null)
            {
                TempData["Error"] = "Guard not found in your organization.";
                return RedirectToAction(nameof(Index));
            }
            var kin = await _context.GuardNextOfKin.FirstOrDefaultAsync(k => k.UserId == guard.Id);
            ViewBag.GuardName = guard.Username ?? guard.Email;
            ViewBag.HasRecord = kin != null;
            ViewBag.Kin = kin;
            ViewBag.Editing = kin == null || edit;
            ViewBag.UpdatedInfo = kin == null ? null : $"{(kin.UpdatedAt ?? kin.CreatedAt).ToLocalTime():dd MMM yyyy HH:mm}{(string.IsNullOrEmpty(kin.UpdatedBy) ? "" : " by " + kin.UpdatedBy)}";
            var input = kin != null && !edit ? new NextOfKinInput() : NextOfKinInput.From(kin);
            input.NationalIdNumber = null; // never prefill the full ID in HTML; show it masked instead
            ViewData["NokIdMasked"] = IdMasking.Mask(kin?.NationalIdNumber);
            return View(input);
        }

        // POST: Admin/GuardNextOfKin
        [HttpPost("GuardNextOfKin")]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> GuardNextOfKin(string? username, [Bind(Prefix = "nok")] NextOfKinInput? nok)
        {
            var guard = await FindOrgGuardAsync(username);
            if (guard == null)
            {
                TempData["Error"] = "Guard not found in your organization.";
                return RedirectToAction(nameof(Index));
            }
            nok ??= new NextOfKinInput();
            var guardName = guard.Username ?? guard.Email ?? ("#" + guard.Id);
            var kin = await _context.GuardNextOfKin.FirstOrDefaultAsync(k => k.UserId == guard.Id);
            var wantsRemove = nok.IsEmpty;
            var errors = nok.Validate();
            if (errors.Count > 0)
            {
                foreach (var e in errors) ModelState.AddModelError("", e);
                ViewBag.GuardName = guardName;
                ViewBag.HasRecord = kin != null;
                ViewBag.Kin = kin;
                ViewBag.Editing = true;
                nok.NationalIdNumber = null; // don't echo an ID back into the form
                ViewData["NokIdMasked"] = IdMasking.Mask(kin?.NationalIdNumber);
                return View(nok);
            }
            // Blank ID field = keep the stored ID (unless "Remove saved ID" was ticked).
            if (nok.NationalIdNumber == null && !nok.ClearNationalId && kin != null) nok.NationalIdNumber = kin.NationalIdNumber;

            if (wantsRemove)
            {
                if (kin != null)
                {
                    _context.GuardNextOfKin.Remove(kin);
                    await _context.SaveChangesAsync();
                    await LogAuditAsync("Administration", "Guard Next of Kin Removed", $"Next of kin removed for guard {guardName}", "Warning");
                    TempData["Success"] = $"Next of kin removed for {guardName}.";
                }
                return RedirectToAction(nameof(NextOfKin), new { username = guard.Username ?? guard.Email });
            }

            var isNew = kin == null;
            kin ??= new GuardNextOfKin { UserId = guard.Id, CreatedAt = DateTime.UtcNow };
            var changed = nok.ApplyTo(kin);
            if (isNew) _context.GuardNextOfKin.Add(kin);
            if (isNew || changed.Count > 0)
            {
                kin.UpdatedAt = isNew ? null : DateTime.UtcNow;
                kin.UpdatedBy = User.Identity?.Name;
                await _context.SaveChangesAsync();
                // Audit lists which fields changed, not their values (personal data).
                await LogAuditAsync("Administration", isNew ? "Guard Next of Kin Added" : "Guard Next of Kin Updated",
                    isNew ? $"Next of kin recorded for guard {guardName}: {kin.FullName} ({kin.RelationshipDisplay})"
                          : $"Next of kin updated for guard {guardName}: {string.Join(", ", changed)}");
            }
            TempData["Success"] = $"Next of kin saved for {guardName}.";
            return RedirectToAction(nameof(NextOfKin), new { username = guard.Username ?? guard.Email });
        }


        // ----------------------------------------------------------------
        //  REVEAL MASKED ID (admin only, own organization, audited)
        // ----------------------------------------------------------------

        // POST: Admin/RevealId  (kind = "visitor" | "nok", id = record id)
        [HttpPost("RevealId")]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> RevealId(string? kind, int id)
        {
            Response.Headers["Cache-Control"] = "no-store";
            var orgId = CurrentOrgId;
            string? value = null, subject = null;
            if (string.Equals(kind, "visitor", StringComparison.OrdinalIgnoreCase))
            {
                var v = await (await GuardVisitorsAsync(orgId)).FirstOrDefaultAsync(x => x.Id == id);
                if (v != null) { value = v.IdNumber; subject = $"visitor {v.VisitorName} (visitor #{v.Id}, site {v.Site?.Name})"; }
            }
            else if (string.Equals(kind, "nok", StringComparison.OrdinalIgnoreCase))
            {
                var k = await _context.GuardNextOfKin.Include(x => x.User)
                    .FirstOrDefaultAsync(x => x.Id == id && x.User != null && x.User.Role == "Guard" && x.User.OrganizationId == orgId);
                if (k != null) { value = k.NationalIdNumber; subject = $"next of kin {k.FullName} of guard {k.User!.Username ?? k.User.Email}"; }
            }
            if (string.IsNullOrEmpty(value))
            {
                await LogAuditAsync("Administration", "ID Reveal Denied", $"Reveal requested for {kind} #{id}: not found in this organization", "Warning");
                return NotFound(new { ok = false });
            }
            // Audit who revealed whose ID (actor + time are recorded by LogAuditAsync); never the value itself.
            await LogAuditAsync("Administration", "ID Number Revealed", $"Full ID number shown for {subject}");
            return Json(new { ok = true, value });
        }

        // POST: Admin/RevealNextOfKin  (id = GuardNextOfKin.Id) - full phone / email / address for the
        // masked next-of-kin card. Admin + own organization only, audited (values never logged).
        [HttpPost("RevealNextOfKin")]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> RevealNextOfKin(int id)
        {
            Response.Headers["Cache-Control"] = "no-store";
            var orgId = CurrentOrgId;
            var k = await _context.GuardNextOfKin.AsNoTracking().Include(x => x.User)
                .FirstOrDefaultAsync(x => x.Id == id && x.User != null && x.User.Role == "Guard" && x.User.OrganizationId == orgId);
            if (k == null)
            {
                await LogAuditAsync("Administration", "Next of Kin Reveal Denied", $"Reveal requested for next of kin #{id}: not found in this organization", "Warning");
                return NotFound(new { ok = false });
            }
            await LogAuditAsync("Administration", "Next of Kin Viewed", $"Next-of-kin contact details shown for guard {k.User!.Username ?? k.User.Email}");
            return Json(NextOfKinMasking.RevealPayload(k));
        }
        // GET: Admin/AddSupervisor
        [HttpGet("AddSupervisor")]
        public IActionResult AddSupervisor()
        {
            var orgId = CurrentOrgId;
            ViewBag.AvailableSites = _context.Site.Include(s => s.Zone).Where(s => s.OrganizationId == orgId).OrderBy(s => s.Name).ToList();
            ViewBag.AvailableZones = _context.Zones.Where(z => z.OrganizationId == orgId).OrderBy(z => z.Name).ToList();
            ViewBag.AvailableRegions = _context.Regions.Where(r => r.OrganizationId == orgId && r.IsActive).OrderBy(r => r.Name).ToList();
            return View();
        }

        // POST: Admin/AddSupervisor
        [HttpPost("AddSupervisor")]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> AddSupervisor(string email, string password, string region, int? siteId)
        {
            if (string.IsNullOrWhiteSpace(email) || string.IsNullOrWhiteSpace(password))
            {
                ModelState.AddModelError("", "Email and password are required.");
                return View();
            }
            var supPwError = PasswordPolicy.Validate(password);
            if (supPwError != null)
            {
                ModelState.AddModelError("", supPwError);
                return View();
            }

            var existing = await _context.Users.FirstOrDefaultAsync(u => u.Email == email.Trim().ToLower());
            if (existing != null)
            {
                ModelState.AddModelError("", "User with this email already exists.");
                return View();
            }

            string assignedSite = string.Empty;
            if (siteId.HasValue)
            {
                var site = await _context.Site.FirstOrDefaultAsync(s => s.Id == siteId.Value);
                if (_context.IsInCurrentTenant(site)) assignedSite = site!.Name;
            }

            var hasher = new Microsoft.AspNetCore.Identity.PasswordHasher<User>();
            var newUser = new User
            {
                Email = email.Trim().ToLower(),
                PasswordHash = hasher.HashPassword(null!, password),
                Role = "Supervisor",
                AssignedSite = assignedSite,
                Region = region ?? string.Empty,
                OrganizationId = CurrentOrgId,
                MustChangePassword = true
            };
            _context.Users.Add(newUser);
            await _context.SaveChangesAsync();

            // Do not keep supervisor passwords in the in-memory Users map â€” DB PasswordHash is authoritative.
            AccountController.Users[email.Trim().ToLower()] = (string.Empty, "Supervisor", assignedSite, region ?? string.Empty);
            AccountController.UserOrganizations[email.Trim().ToLower()] = CurrentOrgId;

            return RedirectToAction(nameof(Supervisors));
        }


        [HttpGet("Supervisors")]
        public async Task<IActionResult> Supervisors()
        {
            var orgId = CurrentOrgId;
            var sites = await _context.Site.Where(s => s.OrganizationId == orgId).ToListAsync();
            var zones = await _context.Zones.Where(z => z.OrganizationId == orgId).OrderBy(z => z.Name).ToListAsync();
            var regions = await _context.Regions.Where(r => r.OrganizationId == orgId).OrderByDescending(r => r.IsActive).ThenBy(r => r.Name).ToListAsync();
            ViewBag.AvailableSites = sites;
            ViewBag.AvailableZones = zones;
            ViewBag.AvailableRegions = regions;

            // Load company supervisors from DB (same tenant scoping as Guards Index).
            var supervisorMap = new Dictionary<string, GuardViewModel>(StringComparer.OrdinalIgnoreCase);
            var dbSupervisors = await _context.Users
                .Where(u => u.Role == "Supervisor" && u.OrganizationId == orgId)
                .Include(u => u.SupervisorZones)
                    .ThenInclude(sz => sz.Zone)
                .Include(u => u.SupervisorRegions)
                    .ThenInclude(sr => sr.Region)
                .ToListAsync();

            // Extra sites are worked out in memory from the org's sites loaded above (no per-supervisor queries):
            // sites assigned directly (Site.SupervisorUserId or the supervisor's AssignedSite) that are not in a covered zone
            // (direct headed zones OR zones under headed regions).
            List<CoveredSiteInfo> CoveredSitesFor(int? userId, ICollection<int> zoneIds, string? assignedSite)
            {
                var direct = (assignedSite ?? "").Trim();
                return sites.Where(st => !(st.ZoneId != null && zoneIds.Contains(st.ZoneId.Value))
                        && ((userId != null && st.SupervisorUserId == userId) || (direct.Length > 0 && string.Equals(st.Name, direct, StringComparison.OrdinalIgnoreCase))))
                    .Select(st => new CoveredSiteInfo { Name = st.Name, Group = "Direct" })
                    .OrderBy(c => c.Name).ToList();
            }

            foreach (var s in dbSupervisors)
            {
                var id = !string.IsNullOrEmpty(s.Email) ? s.Email : (s.Username ?? $"supervisor-{s.Id}");
                var headedRegionIds = s.SupervisorRegions.Select(sr => sr.RegionId).ToHashSet();
                var zoneIdsViaRegion = zones.Where(z => z.RegionId.HasValue && headedRegionIds.Contains(z.RegionId.Value)).Select(z => z.Id);
                var effectiveZoneIds = s.SupervisorZones.Select(sz => sz.ZoneId).Concat(zoneIdsViaRegion).ToHashSet();
                supervisorMap[id] = new GuardViewModel
                {
                    Id = id,
                    Username = s.Username ?? "",
                    PhoneNumber = s.PhoneNumber ?? "",
                    Email = s.Email ?? "",
                    AssignedSite = s.AssignedSite ?? "",
                    Role = s.Role,
                    Region = s.Region ?? "",
                    DbUserId = s.Id,
                    AssignedZones = s.SupervisorZones.Select(sz => sz.Zone?.Name ?? $"Zone #{sz.ZoneId}").ToList(),
                    AssignedZoneIds = s.SupervisorZones.Select(sz => sz.ZoneId).ToList(),
                    AssignedRegions = s.SupervisorRegions.Select(sr => sr.Region?.Name ?? $"Region #{sr.RegionId}").ToList(),
                    AssignedRegionIds = s.SupervisorRegions.Select(sr => sr.RegionId).ToList(),
                    CoveredSites = CoveredSitesFor(s.Id, effectiveZoneIds, s.AssignedSite)
                };
            }
            foreach (var u in Security_firm_project.Controllers.AccountController.Users
                .Where(u => u.Value.Role == "Supervisor"
                    && Security_firm_project.Controllers.AccountController.UserOrganizations.TryGetValue(u.Key, out var userOrgId)
                    && userOrgId == orgId))
            {
                if (supervisorMap.ContainsKey(u.Key)) continue;
                supervisorMap[u.Key] = new GuardViewModel
                {
                    Id = u.Key,
                    Email = u.Key,
                    AssignedSite = u.Value.AssignedSite,
                    Role = u.Value.Role,
                    Region = u.Value.Region,
                    CoveredSites = CoveredSitesFor(null, Array.Empty<int>(), u.Value.AssignedSite)
                };
            }
            var supervisors = supervisorMap.Values.OrderBy(g => g.Id).ToList();

            ViewBag.ActiveTab = "Supervisors";
            ViewBag.CurrentOrgId = orgId;
            return View(supervisors);
        }

        [HttpPost("AssignSupervisorZones")]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> AssignSupervisorZones(string supervisorIdentifier, List<int>? zoneIds, string? returnUrl = null)
        {
            var orgId = CurrentOrgId;
            var identifier = supervisorIdentifier?.Trim().ToLower() ?? "";
            var user = await _context.Users
                .Include(u => u.SupervisorZones)
                .FirstOrDefaultAsync(u => u.OrganizationId == orgId && u.Role == "Supervisor" &&
                    ((u.Email != null && u.Email.ToLower() == identifier) ||
                     (u.Username != null && u.Username.ToLower() == identifier)));

            if (user == null)
            {
                TempData["Error"] = "Supervisor not found in your organization.";
                return RedirectToAction(nameof(Supervisors));
            }

            var selectedIds = zoneIds ?? new List<int>();

            // Remove unselected zones
            var toRemove = user.SupervisorZones.Where(sz => !selectedIds.Contains(sz.ZoneId)).ToList();
            if (toRemove.Any())
            {
                _context.SupervisorZones.RemoveRange(toRemove);
            }

            // Add new zones
            var currentZoneIds = user.SupervisorZones.Select(sz => sz.ZoneId).ToHashSet();
            foreach (var zid in selectedIds)
            {
                if (!currentZoneIds.Contains(zid))
                {
                    var zone = await _context.Zones.FirstOrDefaultAsync(z => z.Id == zid && z.OrganizationId == orgId);
                    if (zone != null)
                    {
                        _context.SupervisorZones.Add(new SupervisorZone
                        {
                            UserId = user.Id,
                            ZoneId = zid,
                            AssignedAt = DateTime.UtcNow
                        });
                    }
                }
            }

            await _context.SaveChangesAsync();
            var supName = !string.IsNullOrEmpty(user.Username) ? user.Username : user.Email;
            await LogAuditAsync("Zone", "Supervisor Zones Updated", $"Assigned zones updated for supervisor '{supName}' ({selectedIds.Count} zones assigned)");
            TempData["Success"] = $"Assigned zones updated for supervisor '{supName}'.";

            if (!string.IsNullOrEmpty(returnUrl) && Url.IsLocalUrl(returnUrl)) return LocalRedirect(returnUrl);
            return RedirectToAction(nameof(Supervisors));
        }

        
        [HttpPost("AssignSupervisorRegions")]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> AssignSupervisorRegions(string supervisorIdentifier, List<int>? regionIds, string? returnUrl = null)
        {
            var orgId = CurrentOrgId;
            var identifier = supervisorIdentifier?.Trim().ToLower() ?? "";
            var user = await _context.Users
                .Include(u => u.SupervisorRegions)
                .FirstOrDefaultAsync(u => u.OrganizationId == orgId && u.Role == "Supervisor" &&
                    ((u.Email != null && u.Email.ToLower() == identifier) ||
                     (u.Username != null && u.Username.ToLower() == identifier)));

            if (user == null)
            {
                TempData["Error"] = "Supervisor not found in your organization.";
                return RedirectToAction(nameof(Supervisors));
            }

            var selectedIds = regionIds ?? new List<int>();
            var toRemove = user.SupervisorRegions.Where(sr => !selectedIds.Contains(sr.RegionId)).ToList();
            if (toRemove.Any())
                _context.SupervisorRegions.RemoveRange(toRemove);

            var currentIds = user.SupervisorRegions.Select(sr => sr.RegionId).ToHashSet();
            foreach (var rid in selectedIds)
            {
                if (!currentIds.Contains(rid))
                {
                    var region = await _context.Regions.FirstOrDefaultAsync(r => r.Id == rid && r.OrganizationId == orgId);
                    if (region != null)
                    {
                        _context.SupervisorRegions.Add(new SupervisorRegion
                        {
                            UserId = user.Id,
                            RegionId = rid,
                            AssignedAt = DateTime.UtcNow
                        });
                    }
                }
            }

            await _context.SaveChangesAsync();
            var supName = !string.IsNullOrEmpty(user.Username) ? user.Username : user.Email;
            await LogAuditAsync("Region", "Supervisor Regions Updated", $"Assigned regions updated for supervisor '{supName}' ({selectedIds.Count} regions assigned)");
            TempData["Success"] = $"Assigned regions updated for supervisor '{supName}'.";

            if (!string.IsNullOrEmpty(returnUrl) && Url.IsLocalUrl(returnUrl)) return LocalRedirect(returnUrl);
            return RedirectToAction(nameof(Supervisors));
        }
[HttpPost("AssignSite")]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> AssignSite(string guardId, int siteId, string? returnUrl = null, string? workId = null)
        {
            IActionResult RedirectBack()
            {
                if (!string.IsNullOrEmpty(returnUrl) && Url.IsLocalUrl(returnUrl))
                    return LocalRedirect(returnUrl);
                return RedirectToAction(nameof(Index));
            }

            var identifier = guardId?.Trim().ToLower() ?? string.Empty;
            if (string.IsNullOrEmpty(identifier))
                return RedirectBack();

            var site = await _context.Site.FirstOrDefaultAsync(s => s.Id == siteId);
            if (!_context.IsInCurrentTenant(site))
            {
                TempData["Error"] = "Selected site does not exist.";
                return RedirectBack();
            }

            // The Guards page posts the username while the Supervisors page posts the email.
            // Accept either so the assignment resolves for both, scoped to the caller's org.
            var orgId = CurrentOrgId;
            var user = await _context.Users.FirstOrDefaultAsync(u =>
                u.OrganizationId == orgId &&
                ((u.Email != null && u.Email.ToLower() == identifier) ||
                 (u.Username != null && u.Username.ToLower() == identifier)));

            if (user == null)
            {
                TempData["Error"] = "User not found in your organisation.";
                return RedirectBack();
            }

            // Work ID edit (Guards page only posts it). The login username is NOT changed.
            if (workId != null)
            {
                var newWid = workId.Trim();
                if (newWid.Length == 0) { if (user.Role == "Guard") { TempData["Error"] = "Work ID (guard number) is required."; return RedirectBack(); } }
                else if (!string.Equals(newWid, user.WorkId, StringComparison.Ordinal))
                {
                    var widErr = await ValidateWorkIdAsync(newWid, user.Id);
                    if (widErr != null) { TempData["Error"] = widErr; return RedirectBack(); }
                    var oldWid = user.WorkId;
                    user.WorkId = newWid;
                    await LogAuditAsync("Administration", "Guard Work ID Updated", $"{user.Username}: Work ID {(oldWid ?? "(none)")} -> {newWid} (login username unchanged)");
                }
            }

            // Persist assignment
            var siteChanged = !string.Equals(user.AssignedSite, site!.Name, StringComparison.OrdinalIgnoreCase);
            user.AssignedSite = site.Name;
            if (siteChanged)
                GuardNotifications.Add(_context, user, "SiteAssignment", $"You have been assigned to site {site.Name} by {User.Identity?.Name ?? "admin"}.", "/Guard/Dashboard");
            await _context.SaveChangesAsync();

            // Keep static dictionary in sync (it is keyed by both username and email)
            foreach (var key in new[] { user.Username?.ToLower(), user.Email?.ToLower() })
            {
                if (!string.IsNullOrEmpty(key) && AccountController.Users.TryGetValue(key, out var existing))
                    AccountController.Users[key] = (existing.Password, existing.Role, site.Name, existing.Region);
            }

            await LogAuditAsync("Administration", "User Assigned to Site",
                $"User {identifier} assigned to {site.Name}");

            TempData["Success"] = $"Assigned {(string.IsNullOrEmpty(user.Username) ? user.Email : user.Username)} to {site.Name}.";
            return RedirectBack();
        }


        /// <summary>
        /// Temporary shift cover from the Admin dashboard missing-guards card.
        /// Records Digital OB "Guard Cover" + audit + notifications. Does NOT change AssignedSite.
        /// </summary>
        [HttpPost("AssignCover")]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> AssignCover(int siteId, int coverUserId, int? missingUserId, string? note, bool confirmCover, string? returnUrl = null)
        {
            IActionResult Back()
            {
                if (!string.IsNullOrEmpty(returnUrl) && Url.IsLocalUrl(returnUrl))
                    return LocalRedirect(returnUrl);
                return RedirectToAction(nameof(Dashboard));
            }

            var site = await _context.Site.FirstOrDefaultAsync(s => s.Id == siteId);
            if (!_context.IsInCurrentTenant(site))
            {
                TempData["Error"] = "Site not found in your organisation.";
                return Back();
            }

            var (ok, msg) = await GuardCoverAssignment.AssignAsync(_context, User, siteId, coverUserId, missingUserId, note,
                allowCrossSite: true, confirmed: confirmCover);
            if (ok) TempData["Success"] = msg;
            else TempData["Error"] = msg;
            return Back();
        }

        [HttpPost("DeleteUser")]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> DeleteUser(string email, string? returnUrl = null)
        {
            IActionResult RedirectBack()
            {
                if (!string.IsNullOrEmpty(returnUrl) && Url.IsLocalUrl(returnUrl))
                    return LocalRedirect(returnUrl);
                return RedirectToAction(nameof(Index));
            }

            if (string.IsNullOrWhiteSpace(email))
                return RedirectBack();

            var normalized = email.Trim().ToLower();
            var currentEmail = (User.FindFirstValue(ClaimTypes.Name) ?? User.Identity?.Name ?? "").Trim().ToLower();

            if (!string.IsNullOrEmpty(currentEmail) && normalized == currentEmail)
            {
                TempData["Error"] = "You cannot delete your own account.";
                return RedirectBack();
            }

            var orgId = CurrentOrgId;
            // The Guards page posts the username; the Supervisors/Clients pages post the email.
            // Resolve on either so the delete actually finds the account.
            var dbUser = await _context.Users.FirstOrDefaultAsync(u =>
                (u.Email != null && u.Email.ToLower() == normalized) ||
                (u.Username != null && u.Username.ToLower() == normalized));

            bool inOrg = false;
            if (AccountController.UserOrganizations.TryGetValue(normalized, out var mapOrgId) && mapOrgId == orgId)
                inOrg = true;
            if (dbUser != null && dbUser.OrganizationId == orgId)
                inOrg = true;

            if (!inOrg)
            {
                TempData["Error"] = "User not found in your organisation.";
                return RedirectBack();
            }

            string role = dbUser?.Role ?? string.Empty;
            if (string.IsNullOrEmpty(role) && AccountController.Users.TryGetValue(normalized, out var staticUser))
                role = staticUser.Role;

            var allowed = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "Guard", "Supervisor", "Client" };
            if (!allowed.Contains(role))
            {
                TempData["Error"] = "Only Guard, Supervisor, or Client accounts can be deleted from this tool.";
                return RedirectBack();
            }

            if (dbUser != null)
            {
                _context.Users.Remove(dbUser);
                await _context.SaveChangesAsync();
            }

            // Clear every in-memory key for this account (username and email), otherwise a
            // deleted guard stays in the demo credential map and is re-created on next login.
            var keysToRemove = new[] { normalized, dbUser?.Username?.ToLower(), dbUser?.Email?.ToLower() }
                .Where(k => !string.IsNullOrEmpty(k))
                .Distinct()
                .ToList();
            foreach (var key in keysToRemove)
            {
                AccountController.Users.Remove(key!);
                AccountController.UserOrganizations.Remove(key!);
                Security_firm_project.Services.AccountData.Guards.Remove(key!);
            }

            await LogAuditAsync("Administration", "User Deleted",
                $"Deleted {role} account {normalized}", "Warning");
            TempData["Success"] = $"Deleted {normalized}.";

            return RedirectBack();
        }

        // â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•
        //  ZONES & SITES MANAGEMENT
        // â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•â•


        // ===================== REGIONS MANAGEMENT =====================

        public class RegionsAdminViewModel
        {
            public List<Region> Regions { get; set; } = new();
            public Dictionary<int, int> ZoneCounts { get; set; } = new();
        }

        [HttpGet("Regions")]
        public async Task<IActionResult> Regions()
        {
            var orgId = CurrentOrgId;
            var regions = await _context.Regions
                .Where(r => r.OrganizationId == orgId)
                .OrderByDescending(r => r.IsActive).ThenBy(r => r.Name)
                .ToListAsync();
            var zoneCounts = await _context.Zones
                .Where(z => z.OrganizationId == orgId && z.RegionId != null)
                .GroupBy(z => z.RegionId!.Value)
                .Select(g => new { Id = g.Key, Count = g.Count() })
                .ToDictionaryAsync(x => x.Id, x => x.Count);
            ViewBag.ActiveTab = "Regions";
            return View(new RegionsAdminViewModel { Regions = regions, ZoneCounts = zoneCounts });
        }

        [HttpPost("CreateRegion")]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> CreateRegion(string name, string? description, bool isActive = false)
        {
            if (string.IsNullOrWhiteSpace(name))
            {
                TempData["Error"] = "Region name is required.";
                return RedirectToAction(nameof(Regions));
            }
            var orgId = CurrentOrgId;
            var region = new Region
            {
                Name = name.Trim(),
                Description = description?.Trim(),
                OrganizationId = orgId,
                IsActive = isActive,
                CreatedAt = DateTime.UtcNow
            };
            _context.Regions.Add(region);
            await _context.SaveChangesAsync();
            await LogAuditAsync("Region", "Region Created", $"New region: {region.Name}");
            TempData["Success"] = $"Region '{region.Name}' created.";
            return RedirectToAction(nameof(Regions));
        }

        [HttpPost("EditRegion")]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> EditRegion(int regionId, string name, string? description, bool isActive = false)
        {
            if (string.IsNullOrWhiteSpace(name))
            {
                TempData["Error"] = "Region name cannot be empty.";
                return RedirectToAction(nameof(Regions));
            }
            var region = await _context.Regions.FirstOrDefaultAsync(r => r.Id == regionId);
            if (!_context.IsInCurrentTenant(region))
            {
                TempData["Error"] = "Region not found or does not belong to your organization.";
                return RedirectToAction(nameof(Regions));
            }
            region!.Name = name.Trim();
            region.Description = description?.Trim();
            region.IsActive = isActive;
            await _context.SaveChangesAsync();
            await LogAuditAsync("Region", "Region Updated", $"Region updated: {region.Name} (ID {regionId})");
            TempData["Success"] = $"Region '{region.Name}' updated.";
            return RedirectToAction(nameof(Regions));
        }

        [HttpPost("DeleteRegion")]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> DeleteRegion(int regionId)
        {
            var region = await _context.Regions.Include(r => r.Zones).FirstOrDefaultAsync(r => r.Id == regionId);
            if (!_context.IsInCurrentTenant(region))
            {
                TempData["Error"] = "Region not found or does not belong to your organization.";
                return RedirectToAction(nameof(Regions));
            }
            var name = region!.Name;
            foreach (var z in region.Zones)
                z.RegionId = null;
            var links = await _context.SupervisorRegions.Where(sr => sr.RegionId == regionId).ToListAsync();
            _context.SupervisorRegions.RemoveRange(links);
            _context.Regions.Remove(region);
            await _context.SaveChangesAsync();
            await LogAuditAsync("Region", "Region Deleted", $"Deleted region: {name} (ID {regionId})");
            TempData["Success"] = $"Region '{name}' deleted. Its zones are now Unassigned.";
            return RedirectToAction(nameof(Regions));
        }

        /// <summary>Cascade JSON: regions for the current org (active first).</summary>
        [HttpGet("api/regions")]
        public async Task<IActionResult> GetRegionsApi(bool includeInactive = false)
        {
            var orgId = CurrentOrgId;
            var q = _context.Regions.Where(r => r.OrganizationId == orgId);
            if (!includeInactive) q = q.Where(r => r.IsActive);
            var list = await q.OrderBy(r => r.Name)
                .Select(r => new { id = r.Id, name = r.Name, isActive = r.IsActive })
                .ToListAsync();
            return Json(list);
        }

        /// <summary>Cascade JSON: zones optionally filtered by regionId. regionId=0 means Unassigned (RegionId null).</summary>
        [HttpGet("api/zones-by-region")]
        public async Task<IActionResult> GetZonesByRegion(int? regionId = null)
        {
            var orgId = CurrentOrgId;
            var q = _context.Zones.Where(z => z.OrganizationId == orgId);
            if (regionId == 0) q = q.Where(z => z.RegionId == null);
            else if (regionId.HasValue) q = q.Where(z => z.RegionId == regionId);
            var list = await q.OrderBy(z => z.Name)
                .Select(z => new { id = z.Id, name = z.Name, regionId = z.RegionId })
                .ToListAsync();
            return Json(list);
        }

        /// <summary>Cascade JSON: sites optionally filtered by zoneId. zoneId=0 means standalone (ZoneId null).</summary>
        [HttpGet("api/sites-by-zone")]
        public async Task<IActionResult> GetSitesByZone(int? zoneId = null, int? regionId = null)
        {
            var orgId = CurrentOrgId;
            var q = _context.Site.AsQueryable().Where(s => s.OrganizationId == orgId);
            if (zoneId == 0) q = q.Where(s => s.ZoneId == null);
            else if (zoneId.HasValue) q = q.Where(s => s.ZoneId == zoneId);
            else if (regionId == 0) q = q.Where(s => s.ZoneId == null || s.Zone == null || s.Zone.RegionId == null);
            else if (regionId.HasValue) q = q.Where(s => s.Zone != null && s.Zone.RegionId == regionId);
            var list = await q.OrderBy(s => s.Name)
                .Select(s => new { id = s.Id, name = s.Name, zoneId = s.ZoneId, regionId = s.Zone != null ? s.Zone.RegionId : null })
                .ToListAsync();
            return Json(list);
        }

        public class SupervisorInfo
        {
            public int UserId { get; set; }
            public string DisplayName { get; set; } = string.Empty;
            public string Email { get; set; } = string.Empty;
            public string PhoneNumber { get; set; } = string.Empty;
            public string Region { get; set; } = string.Empty;
        }

        public class ZoneDetailViewModel
        {
            public int Id { get; set; }
            public string Name { get; set; } = string.Empty;
            public string? Description { get; set; }
            public DateTime CreatedAt { get; set; }
            public int? RegionId { get; set; }
            public string? RegionName { get; set; }
            public List<Site> Sites { get; set; } = new();
            public List<SupervisorInfo> Supervisors { get; set; } = new();
        }

        public class ZonesAdminViewModel
        {
            public List<ZoneDetailViewModel> Zones { get; set; } = new();
            public List<Site> UnassignedSites { get; set; } = new();
            public List<SupervisorInfo> AllSupervisors { get; set; } = new();
            public List<Zone> AllZonesList { get; set; } = new();
            public List<Region> AllRegions { get; set; } = new();
            /// <summary>siteId â†’ list of (Label, Value) credential pairs stored for that site.</summary>
            public Dictionary<int, List<(string Label, string Value)>> SiteCredentials { get; set; } = new();
        }

        // Debug endpoint to list supervisors and their assigned sites
        [HttpGet("DebugSupervisors")]
        public async Task<IActionResult> DebugSupervisors()
        {
            var supervisors = await _context.Users
                .Where(u => u.Role == "Supervisor")
                .Select(u => new { u.Id, u.Email, u.AssignedSite })
                .ToListAsync();

            return Json(supervisors);
        }

        [HttpGet("Zones")]
        public async Task<IActionResult> Zones()
        {
            var orgId = CurrentOrgId;

            var zones = await _context.Zones
                .Where(z => z.OrganizationId == orgId)
                .Include(z => z.Region)
                .Include(z => z.Sites)
                    .ThenInclude(s => s.SupervisorUser)
                .Include(z => z.SupervisorZones)
                    .ThenInclude(sz => sz.User)
                .OrderBy(z => z.Region != null ? z.Region.Name : "zzz")
                .ThenBy(z => z.Name)
                .ToListAsync();

            var allRegions = await _context.Regions
                .Where(r => r.OrganizationId == orgId)
                .OrderByDescending(r => r.IsActive).ThenBy(r => r.Name)
                .ToListAsync();

            var unassignedSites = await _context.Site
                .Where(s => s.OrganizationId == orgId && s.ZoneId == null)
                .Include(s => s.SupervisorUser)
                .OrderBy(s => s.Name)
                .ToListAsync();

            var dbSupervisors = await _context.Users
                .Where(u => u.Role == "Supervisor" && u.OrganizationId == orgId)
                .OrderBy(u => u.Email ?? u.Username)
                .ToListAsync();

            var supervisorList = dbSupervisors.Select(s => new SupervisorInfo
            {
                UserId = s.Id,
                DisplayName = !string.IsNullOrWhiteSpace(s.Username) ? s.Username : (s.Email ?? $"Supervisor #{s.Id}"),
                Email = s.Email ?? "",
                PhoneNumber = s.PhoneNumber ?? "",
                Region = s.Region ?? ""
            }).ToList();

            var zoneDetailList = zones.Select(z => new ZoneDetailViewModel
            {
                Id = z.Id,
                Name = z.Name,
                Description = z.Description,
                CreatedAt = z.CreatedAt,
                RegionId = z.RegionId,
                RegionName = z.Region?.Name,
                Sites = z.Sites.OrderBy(s => s.Name).ToList(),
                Supervisors = z.SupervisorZones
                    .Where(sz => sz.User != null)
                    .Select(sz => new SupervisorInfo
                    {
                        UserId = sz.UserId,
                        DisplayName = !string.IsNullOrWhiteSpace(sz.User.Username) ? sz.User.Username : (sz.User.Email ?? $"Supervisor #{sz.User.Id}"),
                        Email = sz.User.Email ?? "",
                        PhoneNumber = sz.User.PhoneNumber ?? "",
                        Region = sz.User.Region ?? ""
                    }).ToList()
            }).ToList();

            var model = new ZonesAdminViewModel
            {
                Zones = zoneDetailList,
                UnassignedSites = unassignedSites,
                AllSupervisors = supervisorList,
                AllZonesList = zones,
            AllRegions = allRegions
            };

            // Load credentials (secrets) for every site so the view can render them inline
            var allSiteIds = zones.SelectMany(z => z.Sites).Select(s => s.Id)
                .Concat(unassignedSites.Select(s => s.Id))
                .Distinct()
                .ToList();

            if (allSiteIds.Count > 0)
            {
                // Secrets are stored with key prefix "site:{id}:"
                var prefixBase = "site:";
                var rawSecrets = await _context.Secrets
                    .Where(sec => sec.Key.StartsWith(prefixBase))
                    .ToListAsync();

                foreach (var siteId in allSiteIds)
                {
                    var prefix = $"site:{siteId}:";
                    var creds = rawSecrets
                        .Where(s => s.Key.StartsWith(prefix))
                        .OrderBy(s => s.Key)
                        .Select(s => (
                            Label: s.Key.Substring(prefix.Length).Replace('_', ' '),
                            Value: s.Value
                        ))
                        .ToList();
                    if (creds.Count > 0)
                        model.SiteCredentials[siteId] = creds;
                }
            }

            ViewBag.ActiveTab = "Zones";
            return View(model);
        }

        // Backward compatibility: Sites redirects to Zones tab
        [HttpGet("Sites")]
        public IActionResult Sites()
        {
            return RedirectToAction(nameof(Zones));
        }

        [HttpGet("api/zones")]
        [HttpGet("GetZones")]
        public async Task<IActionResult> GetZones()
        {
            var orgId = CurrentOrgId;
            var zones = await _context.Zones
                .Where(z => z.OrganizationId == orgId)
                .Include(z => z.Sites)
                .Include(z => z.SupervisorZones)
                    .ThenInclude(sz => sz.User)
                .OrderBy(z => z.Name)
                .Select(z => new
                {
                    id = z.Id,
                    name = z.Name,
                    description = z.Description,
                    createdAt = z.CreatedAt,
                    sitesCount = z.Sites.Count,
                    sites = z.Sites.Select(s => new {
                        id = s.Id,
                        name = s.Name,
                        address = s.Address,
                        latitude = s.Latitude,
                        longitude = s.Longitude,
                        geofenceRadius = s.GeofenceRadiusMeters,
                        geofenceBuffer = s.GeofenceBufferMeters
                    }),
                    supervisorsCount = z.SupervisorZones.Count,
                    supervisors = z.SupervisorZones.Select(sz => new {
                        userId = sz.UserId,
                        displayName = !string.IsNullOrEmpty(sz.User.Username) ? sz.User.Username : sz.User.Email,
                        email = sz.User.Email,
                        phone = sz.User.PhoneNumber
                    })
                })
                .ToListAsync();

            return Json(zones);
        }

        [HttpPost("CreateZone")]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> CreateZone(string name, string? description, int? regionId = null, List<int>? supervisorIds = null, List<int>? siteIds = null)
        {
            if (string.IsNullOrWhiteSpace(name))
            {
                TempData["Error"] = "Zone name is required.";
                return RedirectToAction(nameof(Zones));
            }

            var orgId = CurrentOrgId;
            int? resolvedRegionId = null;
            if (regionId.HasValue && regionId.Value > 0)
            {
                var reg = await _context.Regions.FirstOrDefaultAsync(r => r.Id == regionId.Value && r.OrganizationId == orgId);
                if (reg == null)
                {
                    TempData["Error"] = "Selected region was not found.";
                    return RedirectToAction(nameof(Zones));
                }
                resolvedRegionId = reg.Id;
            }

            var zone = new Zone
            {
                Name = name.Trim(),
                Description = description?.Trim(),
                OrganizationId = orgId,
                RegionId = resolvedRegionId,
                CreatedAt = DateTime.UtcNow
            };

            _context.Zones.Add(zone);
            await _context.SaveChangesAsync();

            // Assign supervisors
            if (supervisorIds != null && supervisorIds.Count > 0)
            {
                foreach (var uid in supervisorIds.Distinct())
                {
                    var user = await _context.Users.FirstOrDefaultAsync(u => u.Id == uid && u.OrganizationId == orgId && u.Role == "Supervisor");
                    if (user != null)
                    {
                        _context.SupervisorZones.Add(new SupervisorZone
                        {
                            UserId = user.Id,
                            ZoneId = zone.Id,
                            AssignedAt = DateTime.UtcNow
                        });
                    }
                }
                await _context.SaveChangesAsync();
            }

            // Assign selected standalone sites to the new zone
            int sitesAssigned = 0;
            if (siteIds != null && siteIds.Count > 0)
            {
                var sitesToAssign = await _context.Site
                    .Where(s => siteIds.Contains(s.Id) && s.OrganizationId == orgId && s.ZoneId == null)
                    .ToListAsync();
                foreach (var site in sitesToAssign)
                {
                    site.ZoneId = zone.Id;
                    sitesAssigned++;
                }
                if (sitesAssigned > 0)
                    await _context.SaveChangesAsync();
            }

            var msg = $"Zone '{zone.Name}' created successfully.";
            if (sitesAssigned > 0) msg += $" {sitesAssigned} site(s) moved into this zone.";
            await LogAuditAsync("Zone", "Zone Created", $"New zone: {zone.Name}" +
                (supervisorIds?.Count > 0 ? $", {supervisorIds.Count} supervisor(s)" : "") +
                (sitesAssigned > 0 ? $", {sitesAssigned} site(s) assigned" : ""));
            TempData["Success"] = msg;
            return RedirectToAction(nameof(Zones));
        }

        [HttpPost("EditZone")]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> EditZone(int zoneId, string name, string? description, int? regionId = null)
        {
            if (string.IsNullOrWhiteSpace(name))
            {
                TempData["Error"] = "Zone name cannot be empty.";
                return RedirectToAction(nameof(Zones));
            }

            var zone = await _context.Zones.FirstOrDefaultAsync(z => z.Id == zoneId);
            if (!_context.IsInCurrentTenant(zone))
            {
                TempData["Error"] = "Zone not found or does not belong to your organization.";
                return RedirectToAction(nameof(Zones));
            }

            zone!.Name = name.Trim();
            zone.Description = description?.Trim();
            if (regionId.HasValue)
            {
                if (regionId.Value <= 0)
                    zone.RegionId = null;
                else
                {
                    var reg = await _context.Regions.FirstOrDefaultAsync(r => r.Id == regionId.Value && r.OrganizationId == CurrentOrgId);
                    if (reg == null)
                    {
                        TempData["Error"] = "Selected region was not found.";
                        return RedirectToAction(nameof(Zones));
                    }
                    zone.RegionId = reg.Id;
                }
            }

            await _context.SaveChangesAsync();
            await LogAuditAsync("Zone", "Zone Updated", $"Zone updated: {zone.Name} (ID {zoneId})");
            TempData["Success"] = $"Zone '{zone.Name}' updated successfully.";
            return RedirectToAction(nameof(Zones));
        }

        [HttpPost("DeleteZone")]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> DeleteZone(int zoneId)
        {
            var zone = await _context.Zones.Include(z => z.Sites).FirstOrDefaultAsync(z => z.Id == zoneId);
            if (!_context.IsInCurrentTenant(zone))
            {
                TempData["Error"] = "Zone not found or does not belong to your organization.";
                return RedirectToAction(nameof(Zones));
            }

            var zoneName = zone!.Name;

            foreach (var site in zone.Sites)
            {
                site.ZoneId = null;
            }

            // Staff directory entries linked to this zone lose the zone link (site links are kept).
            await _context.StaffMembers.Where(s => s.ZoneId == zoneId)
                .ExecuteUpdateAsync(u => u.SetProperty(s => s.ZoneId, (int?)null));

            var supZones = await _context.SupervisorZones.Where(sz => sz.ZoneId == zoneId).ToListAsync();
            _context.SupervisorZones.RemoveRange(supZones);

            _context.Zones.Remove(zone);
            await _context.SaveChangesAsync();

            await LogAuditAsync("Zone", "Zone Deleted", $"Zone deleted: {zoneName} (ID {zoneId})", "Warning");
            TempData["Success"] = $"Zone '{zoneName}' deleted. Sites originally under this zone are now unassigned.";
            return RedirectToAction(nameof(Zones));
        }

        [HttpPost("AssignSiteToZone")]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> AssignSiteToZone(int siteId, int? zoneId, string? returnUrl = null)
        {
            var site = await _context.Site.FirstOrDefaultAsync(s => s.Id == siteId);
            if (!_context.IsInCurrentTenant(site))
            {
                TempData["Error"] = "Site not found or does not belong to your organization.";
                return RedirectToAction(nameof(Zones));
            }

            string targetZoneName = "Unassigned";
            if (zoneId.HasValue && zoneId.Value > 0)
            {
                var zone = await _context.Zones.FirstOrDefaultAsync(z => z.Id == zoneId.Value);
                if (!_context.IsInCurrentTenant(zone))
                {
                    TempData["Error"] = "Target zone not found or does not belong to your organization.";
                    return RedirectToAction(nameof(Zones));
                }
                site!.ZoneId = zoneId.Value;
                targetZoneName = zone!.Name;
            }
            else
            {
                site!.ZoneId = null;
            }

            await _context.SaveChangesAsync();
            await LogAuditAsync("Zone", "Site Zone Assigned", $"Site '{site.Name}' assigned to zone '{targetZoneName}'");
            TempData["Success"] = $"Site '{site.Name}' assigned to {targetZoneName}.";

            if (!string.IsNullOrEmpty(returnUrl) && Url.IsLocalUrl(returnUrl)) return LocalRedirect(returnUrl);
            return RedirectToAction(nameof(Zones));
        }

        [HttpPost("AssignSupervisorToZone")]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> AssignSupervisorToZone(int userId, int zoneId, string? returnUrl = null)
        {
            var orgId = CurrentOrgId;
            var user = await _context.Users.FirstOrDefaultAsync(u => u.Id == userId && u.OrganizationId == orgId && u.Role == "Supervisor");
            if (user == null)
            {
                TempData["Error"] = "Supervisor not found in your organization.";
                return RedirectToAction(nameof(Zones));
            }

            var zone = await _context.Zones.FirstOrDefaultAsync(z => z.Id == zoneId);
            if (!_context.IsInCurrentTenant(zone))
            {
                TempData["Error"] = "Zone not found in your organization.";
                return RedirectToAction(nameof(Zones));
            }

            var existing = await _context.SupervisorZones.FirstOrDefaultAsync(sz => sz.UserId == userId && sz.ZoneId == zoneId);
            if (existing == null)
            {
                _context.SupervisorZones.Add(new SupervisorZone
                {
                    UserId = userId,
                    ZoneId = zoneId,
                    AssignedAt = DateTime.UtcNow
                });
                await _context.SaveChangesAsync();
                var supName = !string.IsNullOrEmpty(user.Username) ? user.Username : user.Email;
                await LogAuditAsync("Zone", "Supervisor Assigned to Zone", $"Supervisor '{supName}' assigned to zone '{zone!.Name}'");
                TempData["Success"] = $"Supervisor '{supName}' assigned to zone '{zone.Name}'.";
            }
            else
            {
                TempData["Error"] = "Supervisor is already assigned to this zone.";
            }

            if (!string.IsNullOrEmpty(returnUrl) && Url.IsLocalUrl(returnUrl)) return LocalRedirect(returnUrl);
            return RedirectToAction(nameof(Zones));
        }

        [HttpPost("RemoveSupervisorFromZone")]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> RemoveSupervisorFromZone(int userId, int zoneId, string? returnUrl = null)
        {
            var supZone = await _context.SupervisorZones
                .Include(sz => sz.User)
                .Include(sz => sz.Zone)
                .FirstOrDefaultAsync(sz => sz.UserId == userId && sz.ZoneId == zoneId);

            if (supZone != null)
            {
                var userName = supZone.User?.Username ?? supZone.User?.Email ?? $"User {userId}";
                var zoneName = supZone.Zone?.Name ?? $"Zone {zoneId}";
                _context.SupervisorZones.Remove(supZone);
                await _context.SaveChangesAsync();
                await LogAuditAsync("Zone", "Supervisor Removed from Zone", $"Supervisor '{userName}' removed from zone '{zoneName}'");
                TempData["Success"] = $"Supervisor '{userName}' removed from zone '{zoneName}'.";
            }

            if (!string.IsNullOrEmpty(returnUrl) && Url.IsLocalUrl(returnUrl)) return LocalRedirect(returnUrl);
            return RedirectToAction(nameof(Zones));
        }

        [HttpPost("CreateSiteUnderZone")]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> CreateSiteUnderZone(int zoneId, string name, string address, double latitude, double longitude, double bufferMargin, double geofenceRadius = 100.0, int? supervisorUserId = null, int? dayGuardsRequired = null, int? nightGuardsRequired = null)
        {
            var zone = await _context.Zones.FirstOrDefaultAsync(z => z.Id == zoneId);
            if (!_context.IsInCurrentTenant(zone))
            {
                TempData["Error"] = "Target zone not found or does not belong to your company.";
                return RedirectToAction(nameof(Zones));
            }

            return await AddSite(name, address, latitude, longitude, bufferMargin, geofenceRadius, zoneId, supervisorUserId, Url.Action(nameof(Zones), "Admin"), dayGuardsRequired, nightGuardsRequired);
        }

        [HttpPost("AddSite")]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> AddSite(string name, string address, double latitude, double longitude, double bufferMargin, double geofenceRadius = 100.0, int? zoneId = null, int? supervisorUserId = null, string? returnUrl = null, int? dayGuardsRequired = null, int? nightGuardsRequired = null)
        {
            if (!string.IsNullOrWhiteSpace(name))
            {
                int? assignedSupervisorId = null;
                if (supervisorUserId.HasValue && supervisorUserId.Value > 0)
                {
                    var sup = await _context.Users.FirstOrDefaultAsync(u => u.Id == supervisorUserId.Value && u.OrganizationId == CurrentOrgId && u.Role == "Supervisor");
                    if (sup != null)
                    {
                        assignedSupervisorId = sup.Id;
                    }
                }

                var site = new Site
                {
                    Name = name.Trim(),
                    Address = address?.Trim() ?? "",
                    Latitude = latitude,
                    Longitude = longitude,
                    GeofenceRadiusMeters = geofenceRadius <= 0 ? 100.0 : geofenceRadius,
                    GeofenceBufferMeters = bufferMargin < 0 ? 0 : bufferMargin,
                    ClientUserId = 0,
                    OrganizationId = CurrentOrgId,
                    ZoneId = (zoneId.HasValue && zoneId.Value > 0 ? zoneId.Value : null),
                    SupervisorUserId = assignedSupervisorId,
                    DayGuardsRequired = GuardCoverage.Clamp(dayGuardsRequired ?? 1),
                    NightGuardsRequired = GuardCoverage.Clamp(nightGuardsRequired ?? 1)
                };
                _context.Site.Add(site);
                await _context.SaveChangesAsync();

                string zoneMsg = site.ZoneId.HasValue ? $"under Zone ID {site.ZoneId}" : "as a Standalone Site (no zone)";
                string supMsg = assignedSupervisorId.HasValue ? $", with direct supervisor assigned" : "";
                await LogAuditAsync("Site", "Site Created", $"New site created: {site.Name} ({site.Address}) {zoneMsg} â€” buffer {site.GeofenceBufferMeters}m{supMsg}; guards required day {site.DayGuardsRequired} / night {site.NightGuardsRequired}");
                TempData["Success"] = $"Site '{site.Name}' created successfully ({zoneMsg}).";
            }

            if (!string.IsNullOrEmpty(returnUrl) && Url.IsLocalUrl(returnUrl)) return LocalRedirect(returnUrl);
            return RedirectToAction(nameof(Zones));
        }

        [HttpPost("EditSite")]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> EditSite(int siteId, string name, string address, double latitude, double longitude, double bufferMargin, double geofenceRadius = 100.0, int clientUserId = 0, int? zoneId = null, int? supervisorUserId = null, string? returnUrl = null, int? dayGuardsRequired = null, int? nightGuardsRequired = null)
        {
            var site = await _context.Site.FirstOrDefaultAsync(s => s.Id == siteId);
            if (!_context.IsInCurrentTenant(site))
            {
                TempData["Error"] = "That site does not belong to your company.";
                return RedirectToAction(nameof(Zones));
            }

            site!.Name = (name ?? site.Name).Trim();
            site.Address = address?.Trim() ?? site.Address;
            if (latitude != 0 || longitude != 0)
            {
                site.Latitude = latitude;
                site.Longitude = longitude;
            }
            var oldBuffer = site.GeofenceBufferMeters;
            var oldRadius = site.GeofenceRadiusMeters;
            site.GeofenceRadiusMeters = geofenceRadius <= 0 ? (site.GeofenceRadiusMeters <= 0 ? 100.0 : site.GeofenceRadiusMeters) : geofenceRadius;
            site.GeofenceBufferMeters = bufferMargin < 0 ? 0 : bufferMargin;
            site.ClientUserId = clientUserId;
            var oldDay = site.DayGuardsRequired;
            var oldNight = site.NightGuardsRequired;
            if (dayGuardsRequired.HasValue) site.DayGuardsRequired = GuardCoverage.Clamp(dayGuardsRequired.Value);
            if (nightGuardsRequired.HasValue) site.NightGuardsRequired = GuardCoverage.Clamp(nightGuardsRequired.Value);

            if (zoneId.HasValue)
            {
                site.ZoneId = zoneId.Value > 0 ? zoneId.Value : null;
            }

            if (supervisorUserId.HasValue)
            {
                if (supervisorUserId.Value > 0)
                {
                    var sup = await _context.Users.FirstOrDefaultAsync(u => u.Id == supervisorUserId.Value && u.OrganizationId == CurrentOrgId && u.Role == "Supervisor");
                    site.SupervisorUserId = sup?.Id;
                }
                else
                {
                    site.SupervisorUserId = null;
                }
            }

            await _context.SaveChangesAsync();
            await LogAuditAsync("Site", "Site Updated", $"Site updated: {site.Name} â€” buffer +{site.GeofenceBufferMeters} m");
            if (oldDay != site.DayGuardsRequired || oldNight != site.NightGuardsRequired)
                await LogAuditAsync("Site", "Guard Requirements Updated", $"{site.Name}: day {oldDay} -> {site.DayGuardsRequired}, night {oldNight} -> {site.NightGuardsRequired} (set by admin)");
            var changes = new List<string>();
            if (oldDay != site.DayGuardsRequired || oldNight != site.NightGuardsRequired)
                changes.Add($"guards required now day {site.DayGuardsRequired} / night {site.NightGuardsRequired}");
            if (oldRadius != site.GeofenceRadiusMeters) changes.Add($"geofence radius {site.GeofenceRadiusMeters} m");
            if (oldBuffer != site.GeofenceBufferMeters) changes.Add($"buffer margin {site.GeofenceBufferMeters} m");
            TempData["Success"] = changes.Count > 0
                ? $"Updated site '{site.Name}': {string.Join(", ", changes)}."
                : $"Updated site '{site.Name}'.";

            if (!string.IsNullOrEmpty(returnUrl) && Url.IsLocalUrl(returnUrl)) return LocalRedirect(returnUrl);
            return RedirectToAction(nameof(Zones));
        }

        [HttpPost("AssignSiteSupervisor")]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> AssignSiteSupervisor(int siteId, int? supervisorUserId, string? returnUrl = null)
        {
            var site = await _context.Site.FirstOrDefaultAsync(s => s.Id == siteId);
            if (!_context.IsInCurrentTenant(site))
            {
                TempData["Error"] = "Site not found or does not belong to your company.";
                return RedirectToAction(nameof(Zones));
            }

            if (supervisorUserId.HasValue && supervisorUserId.Value > 0)
            {
                var orgId = CurrentOrgId;
                var sup = await _context.Users.FirstOrDefaultAsync(u => u.Id == supervisorUserId.Value && u.OrganizationId == orgId && u.Role == "Supervisor");
                if (sup == null)
                {
                    TempData["Error"] = "Selected supervisor not found.";
                    return RedirectToAction(nameof(Zones));
                }
                site!.SupervisorUserId = sup.Id;
                var supName = !string.IsNullOrWhiteSpace(sup.Username) ? sup.Username : sup.Email;
                await LogAuditAsync("Site", "Supervisor Assigned to Site", $"Supervisor '{supName}' assigned directly to site '{site.Name}'");
                TempData["Success"] = $"Supervisor '{supName}' assigned directly to site '{site.Name}'.";
            }
            else
            {
                site!.SupervisorUserId = null;
                await LogAuditAsync("Site", "Supervisor Removed from Site", $"Direct supervisor removed from site '{site.Name}'");
                TempData["Success"] = $"Direct supervisor removed from site '{site.Name}'.";
            }

            await _context.SaveChangesAsync();
            if (!string.IsNullOrEmpty(returnUrl) && Url.IsLocalUrl(returnUrl)) return LocalRedirect(returnUrl);
            return RedirectToAction(nameof(Zones));
        }

        [HttpPost("DeleteSite")]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> DeleteSite(int siteId, string? returnUrl = null)
        {
            var site = await _context.Site.FirstOrDefaultAsync(s => s.Id == siteId);
            if (!_context.IsInCurrentTenant(site))
            {
                TempData["Error"] = "That site does not belong to your company.";
                return RedirectToAction(nameof(Zones));
            }

            var siteName = site!.Name;

            if (await _context.Attendance.AnyAsync(a => a.SiteId == siteId))
            {
                TempData["Error"] = $"'{siteName}' has attendance records and can't be deleted.";
                return RedirectToAction(nameof(Zones));
            }

            // Guard requirement requests keep their history but lose the site link.
            await _context.GuardRequirementRequests.Where(r => r.SiteId == siteId)
                .ExecuteUpdateAsync(u => u.SetProperty(r => r.SiteId, (int?)null));

            // Staff directory entries linked to this site become org-wide rather than blocking the delete.
            await _context.StaffMembers.Where(s => s.SiteId == siteId)
                .ExecuteUpdateAsync(u => u.SetProperty(s => s.SiteId, (int?)null));

            await PatrolService.RemoveForSiteAsync(_context, site.Id);
            _context.Site.Remove(site);
            try
            {
                await _context.SaveChangesAsync();
            }
            catch (DbUpdateException)
            {
                TempData["Error"] = $"'{siteName}' is referenced by other records and can't be deleted.";
                return RedirectToAction(nameof(Zones));
            }

            await LogAuditAsync("Site", "Site Deleted", $"Site deleted: {siteName} (ID {siteId})", "Warning");
            TempData["Success"] = $"Deleted site '{siteName}'.";

            if (!string.IsNullOrEmpty(returnUrl) && Url.IsLocalUrl(returnUrl)) return LocalRedirect(returnUrl);
            return RedirectToAction(nameof(Zones));
        }

        // SHIFT SCHEDULE + PUBLIC HOLIDAYS TAB

        public class ShiftsViewModel
        {
            /// <summary>Saved default hours, or built-in defaults.</summary>
            public ShiftSchedule Schedule { get; set; } = new();
            public List<Holiday> Holidays { get; set; } = new();
            public ShiftResolver.CurrentShift Now { get; set; } = default!;

            /// <summary>Shifts configured for specific days of the week (Monday-Sunday).</summary>
            public List<ShiftDefinition> DayShifts { get; set; } = new();

            /// <summary>Active day tab in the UI.</summary>
            public DayOfWeek SelectedDay { get; set; } = DayOfWeek.Monday;

            public List<ShiftDefinition> GetShiftsForDay(DayOfWeek day) =>
                DayShifts.Where(s => s.DayOfWeek == day).OrderBy(s => s.DisplayOrder).ThenBy(s => s.StartTime).ToList();
        }

        [HttpGet("Shifts")]
        public async Task<IActionResult> Shifts(string? day)
        {
            var orgId = CurrentOrgId;
            var schedule = orgId > 0
                ? await _context.ShiftSchedules.FirstOrDefaultAsync(s => s.OrganizationId == orgId) ?? new ShiftSchedule()
                : new ShiftSchedule();
            var holidays = orgId > 0
                ? await _context.Holidays.Include(h => h.Shifts).Where(h => h.OrganizationId == orgId).OrderBy(h => h.Date).ToListAsync()
                : new List<Holiday>();
            var dayShifts = orgId > 0
                ? await _context.ShiftDefinitions.Where(s => s.OrganizationId == orgId && s.DayOfWeek != null && s.HolidayId == null).OrderBy(s => s.DayOfWeek).ThenBy(s => s.DisplayOrder).ThenBy(s => s.StartTime).ToListAsync()
                : new List<ShiftDefinition>();

            var selectedDay = DayOfWeek.Monday;
            if (!string.IsNullOrWhiteSpace(day) && Enum.TryParse<DayOfWeek>(day, true, out var parsedDay))
            {
                selectedDay = parsedDay;
            }
            else
            {
                selectedDay = KenyaTime.Today().DayOfWeek;
            }

            var model = new ShiftsViewModel
            {
                Schedule = schedule,
                Holidays = holidays,
                DayShifts = dayShifts,
                SelectedDay = selectedDay,
                Now = await ShiftResolver.ResolveForOrgAsync(_context, orgId)
            };

            ViewBag.ActiveTab = "Shifts";
            return View(model);
        }

        [HttpPost("SaveShifts")]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> SaveShifts(string? dayStart, string? dayEnd, string? nightStart, string? nightEnd,
                                                    bool useHolidayTimes,
                                                    string? holidayDayStart, string? holidayDayEnd,
                                                    string? holidayNightStart, string? holidayNightEnd)
        {
            var orgId = CurrentOrgId;
            if (orgId <= 0)
            {
                TempData["Error"] = "Your admin account has no company attached, so shift hours can't be saved.";
                return RedirectToAction(nameof(Shifts));
            }

            var times = new[] { dayStart, dayEnd, nightStart, nightEnd };
            if (useHolidayTimes)
                times = times.Concat(new[] { holidayDayStart, holidayDayEnd, holidayNightStart, holidayNightEnd }).ToArray();

            if (!times.All(t => TimeSpan.TryParse(t, out _)))
            {
                TempData["Error"] = "Every shift time needs a value, e.g. 07:00.";
                return RedirectToAction(nameof(Shifts));
            }
            if (TimeSpan.Parse(dayStart!) == TimeSpan.Parse(dayEnd!) || TimeSpan.Parse(nightStart!) == TimeSpan.Parse(nightEnd!))
            {
                TempData["Error"] = "A shift's start and end can't be the same time - that would make it last 24 hours.";
                return RedirectToAction(nameof(Shifts));
            }

            var schedule = await _context.ShiftSchedules.FirstOrDefaultAsync(s => s.OrganizationId == orgId);
            if (schedule == null)
            {
                schedule = new ShiftSchedule { OrganizationId = orgId };
                _context.ShiftSchedules.Add(schedule);
            }

            schedule.DayStart = TimeSpan.Parse(dayStart!);
            schedule.DayEnd = TimeSpan.Parse(dayEnd!);
            schedule.NightStart = TimeSpan.Parse(nightStart!);
            schedule.NightEnd = TimeSpan.Parse(nightEnd!);
            schedule.UseHolidayTimes = useHolidayTimes;
            if (useHolidayTimes)
            {
                schedule.HolidayDayStart = TimeSpan.Parse(holidayDayStart!);
                schedule.HolidayDayEnd = TimeSpan.Parse(holidayDayEnd!);
                schedule.HolidayNightStart = TimeSpan.Parse(holidayNightStart!);
                schedule.HolidayNightEnd = TimeSpan.Parse(holidayNightEnd!);
            }
            schedule.UpdatedAt = DateTime.UtcNow;
            schedule.UpdatedBy = User.Identity?.Name;

            await _context.SaveChangesAsync();
            await LogAuditAsync("Shifts", "Shift Hours Updated",
                $"Day {schedule.DayStart:hh\\:mm}-{schedule.DayEnd:hh\\:mm}, night {schedule.NightStart:hh\\:mm}-{schedule.NightEnd:hh\\:mm}" +
                (schedule.UseHolidayTimes ? ", holiday hours on" : ", holiday hours off (ordinary times apply)"));
            TempData["Success"] = "Shift hours saved. Guard check-in now pre-picks the shift from this clock.";
            return RedirectToAction(nameof(Shifts));
        }

        [HttpPost("SaveDayShift")]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> SaveDayShift(int? id, DayOfWeek dayOfWeek, string? shiftName, string? startTime, string? endTime)
        {
            var orgId = CurrentOrgId;
            if (orgId <= 0)
            {
                TempData["Error"] = "Your admin account has no company attached.";
                return RedirectToAction(nameof(Shifts), new { day = dayOfWeek.ToString() });
            }

            if (string.IsNullOrWhiteSpace(shiftName))
            {
                TempData["Error"] = "Shift name is required (e.g. Morning, Afternoon, Night).";
                return RedirectToAction(nameof(Shifts), new { day = dayOfWeek.ToString() });
            }

            if (!TimeSpan.TryParse(startTime, out var start) || !TimeSpan.TryParse(endTime, out var end))
            {
                TempData["Error"] = "Valid start and end times are required (e.g. 06:00, 14:00).";
                return RedirectToAction(nameof(Shifts), new { day = dayOfWeek.ToString() });
            }

            if (start == end)
            {
                TempData["Error"] = "A shift's start and end can't be the same time.";
                return RedirectToAction(nameof(Shifts), new { day = dayOfWeek.ToString() });
            }

            var cleanName = shiftName.Trim();

            if (id.HasValue && id.Value > 0)
            {
                var shift = await _context.ShiftDefinitions.FirstOrDefaultAsync(s => s.Id == id.Value && s.OrganizationId == orgId);
                if (shift == null)
                {
                    TempData["Error"] = "Shift not found.";
                    return RedirectToAction(nameof(Shifts), new { day = dayOfWeek.ToString() });
                }

                shift.ShiftName = cleanName;
                shift.StartTime = start;
                shift.EndTime = end;
                shift.DayOfWeek = dayOfWeek;
                await _context.SaveChangesAsync();
                await LogAuditAsync("Shifts", "Day Shift Updated", $"{dayOfWeek}: {cleanName} ({start:hh\\:mm} - {end:hh\\:mm})");
                TempData["Success"] = $"Updated {cleanName} shift for {dayOfWeek}.";
            }
            else
            {
                var order = await _context.ShiftDefinitions.CountAsync(s => s.OrganizationId == orgId && s.DayOfWeek == dayOfWeek && s.HolidayId == null);
                var shift = new ShiftDefinition
                {
                    OrganizationId = orgId,
                    DayOfWeek = dayOfWeek,
                    ShiftName = cleanName,
                    StartTime = start,
                    EndTime = end,
                    DisplayOrder = order,
                    CreatedAt = DateTime.UtcNow
                };
                _context.ShiftDefinitions.Add(shift);
                await _context.SaveChangesAsync();
                await LogAuditAsync("Shifts", "Day Shift Added", $"{dayOfWeek}: {cleanName} ({start:hh\\:mm} - {end:hh\\:mm})");
                TempData["Success"] = $"Added {cleanName} shift for {dayOfWeek}.";
            }

            return RedirectToAction(nameof(Shifts), new { day = dayOfWeek.ToString() });
        }

        /// <summary>One row of the multi-row "add shifts" form (day-of-week or holiday).</summary>
        public class ShiftBatchRow
        {
            public string? Name { get; set; }
            public string? Start { get; set; }
            public string? End { get; set; }
            public string? Error { get; set; }
        }

        /// <summary>Rows + per-row errors carried back to the Shifts page after a failed batch (nothing saved).</summary>
        public class ShiftBatchState
        {
            public string Scope { get; set; } = "";
            public List<ShiftBatchRow> Rows { get; set; } = new();
        }

        public const string ShiftBatchTempKey = "ShiftBatch";

        /// <summary>
        /// Validates a batch of shift rows (blank rows ignored). Rules per row: name required (max 60),
        /// valid start/end, start != end (end before start = overnight). Names must be unique within the
        /// batch and against shifts already saved for the same day/holiday. Returns null when any row fails.
        /// </summary>
        internal static List<(string Name, TimeSpan Start, TimeSpan End)>? ValidateShiftBatch(List<ShiftBatchRow> rows, IEnumerable<string> existingNames)
        {
            var existing = new HashSet<string>(existingNames.Select(n => n.Trim()), StringComparer.OrdinalIgnoreCase);
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var ok = new List<(string, TimeSpan, TimeSpan)>();
            var failed = false;
            foreach (var r in rows)
            {
                r.Error = null;
                var name = r.Name?.Trim();
                if (string.IsNullOrEmpty(name) && string.IsNullOrWhiteSpace(r.Start) && string.IsNullOrWhiteSpace(r.End)) continue;
                string? err = null;
                TimeSpan s = default, e = default;
                if (string.IsNullOrEmpty(name)) err = "Shift name is required.";
                else if (name.Length > 60) err = "Shift name must be at most 60 characters.";
                else if (!TimeSpan.TryParse(r.Start, out s) || !TimeSpan.TryParse(r.End, out e) || s < TimeSpan.Zero || s >= TimeSpan.FromDays(1) || e < TimeSpan.Zero || e >= TimeSpan.FromDays(1))
                    err = "Valid start and end times are required.";
                else if (s == e) err = "Start and end can't be the same time.";
                else if (existing.Contains(name)) err = $"A shift named '{name}' already exists here.";
                else if (!seen.Add(name)) err = $"'{name}' is used on more than one row.";
                if (err != null) { r.Error = err; failed = true; }
                else ok.Add((name!, s, e));
            }
            return failed ? null : ok;
        }

        private void StashShiftBatch(string scope, List<ShiftBatchRow> rows) =>
            TempData[ShiftBatchTempKey] = System.Text.Json.JsonSerializer.Serialize(new ShiftBatchState
            {
                Scope = scope,
                Rows = rows.Where(r => !(string.IsNullOrWhiteSpace(r.Name) && string.IsNullOrWhiteSpace(r.Start) && string.IsNullOrWhiteSpace(r.End))).Take(50).ToList()
            });

        internal static string DescribeShifts(IEnumerable<(string Name, TimeSpan Start, TimeSpan End)> list) =>
            string.Join("; ", list.Select(x => $"{x.Name} ({x.Start:hh\\:mm} - {x.End:hh\\:mm})"));

        [HttpPost("SaveDayShiftsBatch")]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> SaveDayShiftsBatch(DayOfWeek dayOfWeek, List<ShiftBatchRow>? rows)
        {
            rows ??= new();
            var orgId = CurrentOrgId;
            if (orgId <= 0)
            {
                TempData["Error"] = "Your admin account has no company attached.";
                return RedirectToAction(nameof(Shifts), new { day = dayOfWeek.ToString() });
            }

            var existing = await _context.ShiftDefinitions.Where(s => s.OrganizationId == orgId && s.DayOfWeek == dayOfWeek && s.HolidayId == null)
                .Select(s => s.ShiftName).ToListAsync();
            var valid = ValidateShiftBatch(rows, existing);
            if (valid == null)
            {
                StashShiftBatch("day:" + dayOfWeek, rows);
                TempData["Error"] = "Nothing was saved. Fix the highlighted rows and click Save all shifts again.";
                return RedirectToAction(nameof(Shifts), new { day = dayOfWeek.ToString() });
            }
            if (valid.Count == 0)
            {
                TempData["Error"] = "Fill in at least one shift row (blank rows are ignored).";
                return RedirectToAction(nameof(Shifts), new { day = dayOfWeek.ToString() });
            }

            var order = existing.Count;
            foreach (var (name, start, end) in valid)
                _context.ShiftDefinitions.Add(new ShiftDefinition
                {
                    OrganizationId = orgId, DayOfWeek = dayOfWeek, ShiftName = name, StartTime = start, EndTime = end,
                    DisplayOrder = order++, CreatedAt = DateTime.UtcNow
                });
            await _context.SaveChangesAsync(); // single SaveChanges = one transaction: all rows or none
            await LogAuditAsync("Shifts", "Day Shifts Added", $"{dayOfWeek}: {valid.Count} shift(s): {DescribeShifts(valid)}");
            TempData["Success"] = $"Saved {valid.Count} shift(s) for {dayOfWeek}.";
            return RedirectToAction(nameof(Shifts), new { day = dayOfWeek.ToString() });
        }

        [HttpPost("SaveHolidayShiftsBatch")]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> SaveHolidayShiftsBatch(int holidayId, List<ShiftBatchRow>? rows)
        {
            rows ??= new();
            var orgId = CurrentOrgId;
            if (orgId <= 0) return RedirectToAction(nameof(Shifts));

            var holiday = await _context.Holidays.Include(h => h.Shifts).FirstOrDefaultAsync(h => h.Id == holidayId && h.OrganizationId == orgId);
            if (holiday == null)
            {
                TempData["Error"] = "Holiday not found.";
                return RedirectToAction(nameof(Shifts));
            }

            var valid = ValidateShiftBatch(rows, holiday.Shifts.Select(s => s.ShiftName));
            if (valid == null)
            {
                StashShiftBatch("holiday:" + holidayId, rows);
                TempData["Error"] = $"Nothing was saved for {holiday.Name}. Fix the highlighted rows and click Save all shifts again.";
                return RedirectToAction(nameof(Shifts));
            }
            if (valid.Count == 0)
            {
                TempData["Error"] = "Fill in at least one shift row (blank rows are ignored).";
                return RedirectToAction(nameof(Shifts));
            }

            var order = holiday.Shifts.Count;
            foreach (var (name, start, end) in valid)
                _context.ShiftDefinitions.Add(new ShiftDefinition
                {
                    OrganizationId = orgId, HolidayId = holidayId, ShiftName = name, StartTime = start, EndTime = end,
                    DisplayOrder = order++, CreatedAt = DateTime.UtcNow
                });
            await _context.SaveChangesAsync(); // single SaveChanges = one transaction: all rows or none
            await LogAuditAsync("Shifts", "Holiday Shifts Added", $"{holiday.Name} ({holiday.Date:dd MMM yyyy}): {valid.Count} shift(s): {DescribeShifts(valid)}");
            TempData["Success"] = $"Saved {valid.Count} shift(s) for {holiday.Name} ({holiday.Date:dd MMM yyyy}).";
            return RedirectToAction(nameof(Shifts));
        }

        [HttpPost("DeleteShiftDefinition")]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> DeleteShiftDefinition(int id, string? returnDay, int? returnHolidayId)
        {
            var orgId = CurrentOrgId;
            var shift = await _context.ShiftDefinitions.FirstOrDefaultAsync(s => s.Id == id && s.OrganizationId == orgId);
            if (shift == null)
            {
                TempData["Error"] = "Shift definition not found.";
                return RedirectToAction(nameof(Shifts));
            }

            var name = shift.ShiftName;
            var day = shift.DayOfWeek;
            var holidayId = shift.HolidayId;

            _context.ShiftDefinitions.Remove(shift);
            await _context.SaveChangesAsync();
            await LogAuditAsync("Shifts", "Shift Removed", $"Removed shift '{name}'", "Warning");
            TempData["Success"] = $"Removed shift '{name}'.";

            if (holidayId.HasValue || returnHolidayId.HasValue)
                return RedirectToAction(nameof(Shifts));

            return RedirectToAction(nameof(Shifts), new { day = returnDay ?? day?.ToString() ?? "Monday" });
        }

        [HttpPost("ClearDayShifts")]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> ClearDayShifts(DayOfWeek dayOfWeek)
        {
            var orgId = CurrentOrgId;
            if (orgId <= 0) return RedirectToAction(nameof(Shifts));

            var shifts = await _context.ShiftDefinitions
                .Where(s => s.OrganizationId == orgId && s.DayOfWeek == dayOfWeek && s.HolidayId == null)
                .ToListAsync();

            if (shifts.Any())
            {
                _context.ShiftDefinitions.RemoveRange(shifts);
                await _context.SaveChangesAsync();
                await LogAuditAsync("Shifts", "Day Shifts Cleared", $"Reset {dayOfWeek} to default schedule", "Warning");
                TempData["Success"] = $"Reset {dayOfWeek} to use default shift hours.";
            }

            return RedirectToAction(nameof(Shifts), new { day = dayOfWeek.ToString() });
        }

        [HttpPost("CopyDayShifts")]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> CopyDayShifts(DayOfWeek sourceDay, string? target)
        {
            var orgId = CurrentOrgId;
            if (orgId <= 0) return RedirectToAction(nameof(Shifts));

            var sourceShifts = await _context.ShiftDefinitions
                .Where(s => s.OrganizationId == orgId && s.DayOfWeek == sourceDay && s.HolidayId == null)
                .OrderBy(s => s.DisplayOrder)
                .ThenBy(s => s.StartTime)
                .ToListAsync();

            if (!sourceShifts.Any())
            {
                TempData["Error"] = $"{sourceDay} has no custom shifts configured to copy.";
                return RedirectToAction(nameof(Shifts), new { day = sourceDay.ToString() });
            }

            List<DayOfWeek> targetDays;
            if (string.Equals(target, "all", StringComparison.OrdinalIgnoreCase))
            {
                targetDays = Enum.GetValues<DayOfWeek>().Where(d => d != sourceDay).ToList();
            }
            else if (Enum.TryParse<DayOfWeek>(target, true, out var tDay))
            {
                targetDays = new List<DayOfWeek> { tDay };
            }
            else
            {
                TempData["Error"] = "Invalid target day for copying.";
                return RedirectToAction(nameof(Shifts), new { day = sourceDay.ToString() });
            }

            foreach (var tDay in targetDays)
            {
                var existing = await _context.ShiftDefinitions
                    .Where(s => s.OrganizationId == orgId && s.DayOfWeek == tDay && s.HolidayId == null)
                    .ToListAsync();
                _context.ShiftDefinitions.RemoveRange(existing);

                foreach (var src in sourceShifts)
                {
                    _context.ShiftDefinitions.Add(new ShiftDefinition
                    {
                        OrganizationId = orgId,
                        DayOfWeek = tDay,
                        ShiftName = src.ShiftName,
                        StartTime = src.StartTime,
                        EndTime = src.EndTime,
                        DisplayOrder = src.DisplayOrder,
                        CreatedAt = DateTime.UtcNow
                    });
                }
            }

            await _context.SaveChangesAsync();
            await LogAuditAsync("Shifts", "Shifts Copied", $"Copied {sourceShifts.Count} shifts from {sourceDay} to {(target == "all" ? "all days" : target)}");
            TempData["Success"] = $"Successfully copied shifts from {sourceDay} to {(target == "all" ? "all other days of the week" : target)}.";
            return RedirectToAction(nameof(Shifts), new { day = sourceDay.ToString() });
        }

        [HttpPost("AddHolidayShift")]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> AddHolidayShift(int holidayId, string? shiftName, string? startTime, string? endTime)
        {
            var orgId = CurrentOrgId;
            if (orgId <= 0) return RedirectToAction(nameof(Shifts));

            var holiday = await _context.Holidays.Include(h => h.Shifts).FirstOrDefaultAsync(h => h.Id == holidayId && h.OrganizationId == orgId);
            if (holiday == null)
            {
                TempData["Error"] = "Holiday not found.";
                return RedirectToAction(nameof(Shifts));
            }

            if (string.IsNullOrWhiteSpace(shiftName))
            {
                TempData["Error"] = "Shift name is required for holiday shift (e.g. Morning, Afternoon, Night).";
                return RedirectToAction(nameof(Shifts));
            }

            if (!TimeSpan.TryParse(startTime, out var start) || !TimeSpan.TryParse(endTime, out var end))
            {
                TempData["Error"] = "Valid start and end times are required.";
                return RedirectToAction(nameof(Shifts));
            }

            if (start == end)
            {
                TempData["Error"] = "A shift's start and end can't be the same time.";
                return RedirectToAction(nameof(Shifts));
            }

            var cleanName = shiftName.Trim();
            var shift = new ShiftDefinition
            {
                OrganizationId = orgId,
                HolidayId = holidayId,
                ShiftName = cleanName,
                StartTime = start,
                EndTime = end,
                DisplayOrder = holiday.Shifts.Count,
                CreatedAt = DateTime.UtcNow
            };

            _context.ShiftDefinitions.Add(shift);
            await _context.SaveChangesAsync();
            await LogAuditAsync("Shifts", "Holiday Shift Added", $"{holiday.Name}: {cleanName} ({start:hh\\:mm} - {end:hh\\:mm})");
            TempData["Success"] = $"Added shift '{cleanName}' to {holiday.Name} ({holiday.Date:dd MMM yyyy}).";
            return RedirectToAction(nameof(Shifts));
        }

        [HttpPost("ClearHolidayShifts")]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> ClearHolidayShifts(int holidayId)
        {
            var orgId = CurrentOrgId;
            if (orgId <= 0) return RedirectToAction(nameof(Shifts));

            var holiday = await _context.Holidays.Include(h => h.Shifts).FirstOrDefaultAsync(h => h.Id == holidayId && h.OrganizationId == orgId);
            if (holiday == null)
            {
                TempData["Error"] = "Holiday not found.";
                return RedirectToAction(nameof(Shifts));
            }

            if (holiday.Shifts.Any())
            {
                _context.ShiftDefinitions.RemoveRange(holiday.Shifts);
                await _context.SaveChangesAsync();
                await LogAuditAsync("Shifts", "Holiday Shifts Reset", $"Reset custom shifts for {holiday.Name}", "Warning");
                TempData["Success"] = $"Reset {holiday.Name} to use general holiday hours.";
            }

            return RedirectToAction(nameof(Shifts));
        }

        [HttpPost("AddHoliday")]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> AddHoliday(string? date, string? name)
        {
            var orgId = CurrentOrgId;
            if (orgId <= 0 || string.IsNullOrWhiteSpace(name) || !DateTime.TryParse(date, out var picked))
            {
                TempData["Error"] = "Pick a date and name the holiday first.";
                return RedirectToAction(nameof(Shifts));
            }

            var day = picked.Date;
            if (await _context.Holidays.AnyAsync(h => h.OrganizationId == orgId && h.Date == day))
            {
                TempData["Error"] = $"{day:dd MMM yyyy} is already on the holiday list.";
                return RedirectToAction(nameof(Shifts));
            }

            _context.Holidays.Add(new Holiday
            {
                OrganizationId = orgId,
                Date = day,
                Name = name.Trim(),
                CreatedAt = DateTime.UtcNow
            });
            await _context.SaveChangesAsync();
            await LogAuditAsync("Shifts", "Holiday Added", $"{name.Trim()} on {day:dd MMM yyyy}");
            TempData["Success"] = $"Added {name.Trim()} ({day:dd MMM yyyy}).";
            return RedirectToAction(nameof(Shifts));
        }

        [HttpPost("DeleteHoliday")]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> DeleteHoliday(int id)
        {
            // The tenant query filter already hides other companies' rows.
            var holiday = await _context.Holidays.FirstOrDefaultAsync(h => h.Id == id);
            if (holiday == null)
            {
                TempData["Error"] = "That holiday is not in your list any more.";
                return RedirectToAction(nameof(Shifts));
            }

            _context.Holidays.Remove(holiday);
            await _context.SaveChangesAsync();
            await LogAuditAsync("Shifts", "Holiday Removed", $"{holiday.Name} on {holiday.Date:dd MMM yyyy}", "Warning");
            TempData["Success"] = $"Removed {holiday.Name} ({holiday.Date:dd MMM yyyy}).";
            return RedirectToAction(nameof(Shifts));
        }

        // ???????????????????????????????????????????????????????????????????????
        //  ATTENDANCE TAB
        // ???????????????????????????????????????????????????????????????????????

        [HttpGet("Attendance")]
        public async Task<IActionResult> Attendance(string? guardFilter, int? siteFilter, string? dateFilter,
                                                    string? svFilter, int? svSiteFilter, string? svDateFilter,
                                                    string? attendanceTab)
        {
            var orgId = CurrentOrgId;

            // â”€â”€ Guard check-ins â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€
            var query = _context.Attendance
                .Include(a => a.Site)
                .Where(a => a.Site != null && a.Site.OrganizationId == orgId)
                .AsQueryable();

            if (!string.IsNullOrWhiteSpace(guardFilter))
                query = query.Where(a => a.GuardId.Contains(guardFilter));

            if (siteFilter.HasValue)
                query = query.Where(a => a.SiteId == siteFilter.Value);

            if (DateTime.TryParse(dateFilter, out var dt))
                query = query.Where(a => a.Timestamp.Date == dt.Date);

            var records = await query.OrderByDescending(a => a.Timestamp).Take(200).ToListAsync();

            // â”€â”€ Supervisor visits (attendance) â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€
            var svQuery = _context.Supervisorvisits
                .Include(v => v.Site)
                .Where(v => v.Site != null && v.Site.OrganizationId == orgId)
                .AsQueryable();

            if (!string.IsNullOrWhiteSpace(svFilter))
                svQuery = svQuery.Where(v => v.SupervisorId.Contains(svFilter));

            if (svSiteFilter.HasValue)
                svQuery = svQuery.Where(v => v.SiteId == svSiteFilter.Value);

            if (DateTime.TryParse(svDateFilter, out var svDt))
                svQuery = svQuery.Where(v => v.VisitTime.Date == svDt.Date);

            var supervisorRecords = await svQuery.OrderByDescending(v => v.VisitTime).Take(200).ToListAsync();

            var sites = await _context.Site.Where(s => s.OrganizationId == orgId).ToListAsync();

            ViewBag.ActiveTab = "Attendance";
            ViewBag.AttendanceTab = attendanceTab ?? "guards";
            ViewBag.Sites = sites;
            ViewBag.GuardFilter = guardFilter;
            ViewBag.SiteFilter = siteFilter;
            ViewBag.DateFilter = dateFilter;
            ViewBag.SvFilter = svFilter;
            ViewBag.SvSiteFilter = svSiteFilter;
            ViewBag.SvDateFilter = svDateFilter;
            ViewBag.SupervisorVisits = supervisorRecords;
            return View(records);
        }

        /// <summary>
        /// Admin closes an open guard check-in (including stale ones older than 24 h).
        /// Org-scoped: only check-ins at a site in the admin's own organisation.
        /// Check-out time defaults to now; an admin-picked time must be between check-in and now.
        /// Marked CheckOutByAdmin with the admin's name and optional note so it is distinct from a guard check-out.
        /// </summary>
        [HttpPost("CloseShift")]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> CloseShift(int id, string? checkOutTime, string? note, string? returnUrl = null)
        {
            IActionResult Back() => !string.IsNullOrEmpty(returnUrl) && Url.IsLocalUrl(returnUrl)
                ? LocalRedirect(returnUrl)
                : RedirectToAction(nameof(Attendance));

            var orgId = CurrentOrgId;
            var att = await _context.Attendance
                .Include(a => a.Site)
                .FirstOrDefaultAsync(a => a.Id == id && a.Site != null && a.Site.OrganizationId == orgId);

            if (att == null)
            {
                TempData["AttendanceError"] = "That check-in was not found in your organisation.";
                await LogAuditAsync("Attendance", "Close Shift Denied", $"Attendance #{id} | Not found for org {orgId}", "Failed");
                return Back();
            }

            if (att.CheckOutTimestamp != null)
            {
                TempData["AttendanceError"] = $"{att.GuardId}'s shift was already closed at {att.CheckOutTimestamp.Value.ToLocalTime():dd MMM yyyy HH:mm}.";
                return Back();
            }

            var nowUtc = DateTime.UtcNow;
            var closeUtc = nowUtc;
            if (!string.IsNullOrWhiteSpace(checkOutTime))
            {
                if (!DateTime.TryParse(checkOutTime, System.Globalization.CultureInfo.InvariantCulture,
                        System.Globalization.DateTimeStyles.AssumeLocal, out var picked))
                {
                    TempData["AttendanceError"] = "The check-out time you entered could not be read. Use the date/time picker.";
                    return Back();
                }
                closeUtc = picked.ToUniversalTime();
            }

            // Compare at minute precision (the picker has no seconds).
            var checkInUtc = DateTime.SpecifyKind(att.Timestamp, DateTimeKind.Utc);
            var checkInMinute = new DateTime(checkInUtc.Ticks - checkInUtc.Ticks % TimeSpan.TicksPerMinute, DateTimeKind.Utc);
            if (closeUtc < checkInMinute)
            {
                TempData["AttendanceError"] = $"Check-out time can't be earlier than the check-in ({checkInUtc.ToLocalTime():dd MMM yyyy HH:mm}).";
                return Back();
            }
            if (closeUtc < checkInUtc) closeUtc = checkInUtc; // same minute as check-in
            if (closeUtc > nowUtc.AddMinutes(1))
            {
                TempData["AttendanceError"] = "Check-out time can't be in the future.";
                return Back();
            }
            if (closeUtc > nowUtc) closeUtc = nowUtc;

            note = string.IsNullOrWhiteSpace(note) ? null : note.Trim();
            if (note != null && note.Length > 500) note = note[..500];
            var actor = User.FindFirstValue(ClaimTypes.Name) ?? User.FindFirstValue(ClaimTypes.Email) ?? "admin";
            if (actor.Length > 256) actor = actor[..256];

            var rows = await _context.Attendance
                .Where(a => a.Id == att.Id && a.CheckOutTimestamp == null)
                .ExecuteUpdateAsync(s => s
                    .SetProperty(a => a.CheckOutTimestamp, closeUtc)
                    .SetProperty(a => a.CheckOutByAdmin, true)
                    .SetProperty(a => a.CheckOutClosedBy, actor)
                    .SetProperty(a => a.CheckOutNote, note));

            if (rows == 0)
            {
                TempData["AttendanceError"] = $"{att.GuardId}'s shift was closed by someone else just now.";
                return Back();
            }

            var mins = Math.Max(0, (int)Math.Round((closeUtc - checkInUtc).TotalMinutes));
            TempData["AttendanceSuccess"] =
                $"Closed {att.GuardId}'s shift at {att.Site?.Name ?? "site"}: checked in {checkInUtc.ToLocalTime():dd MMM HH:mm}, " +
                $"check-out set to {closeUtc.ToLocalTime():dd MMM HH:mm} ({mins / 60}h {mins % 60}m). Marked as closed by admin.";
            await LogAuditAsync("Attendance", "Admin Closed Shift",
                $"Attendance #{att.Id} | Guard: {att.GuardId} | Site: {att.Site?.Name} | Check-in: {checkInUtc:O} | Check-out: {closeUtc:O} | Note: {note ?? "-"}");
            return Back();
        }

        // ???????????????????????????????????????????????????????????????????????
        //  ADD CLIENT TAB
        // ???????????????????????????????????????????????????????????????????????

        [HttpGet("AddClient")]
        public async Task<IActionResult> AddClient()
        {
            List<ClientInvitation> pending = new();
            try
            {
                var orgId = CurrentOrgId; var orgAdmins = Security_firm_project.Controllers.AccountController.UserOrganizations.Where(kvp => kvp.Value == orgId).Select(kvp => kvp.Key.ToLower()).ToList(); var cutoff = DateTime.UtcNow.AddDays(-30); pending = await _context.ClientInvitations.Where(i => !i.IsUsed && i.ExpiresAt > cutoff && orgAdmins.Contains(i.SentByEmail.ToLower())).OrderByDescending(i => i.CreatedAt).ToListAsync();
            }
            catch { }

            ViewBag.ActiveTab = "AddClient";
            ViewBag.PendingInvitations = pending;
            ViewBag.EmailConfigured = _emailSender.IsConfigured;
            ViewBag.AvailableSites = await _context.Site.Include(s => s.Zone).Where(s => s.OrganizationId == CurrentOrgId).OrderBy(s => s.Name).ToListAsync();
            ViewBag.AvailableZones = await _context.Zones.Where(z => z.OrganizationId == CurrentOrgId).OrderBy(z => z.Name).ToListAsync();
            ViewBag.AvailableRegions = await _context.Regions.Where(r => r.OrganizationId == CurrentOrgId && r.IsActive).OrderBy(r => r.Name).ToListAsync();

            // Clients created manually who have not yet set their own password.
            var awaiting = await _context.Users
                .Where(u => u.Role == "Client" && u.OrganizationId == CurrentOrgId && u.PasswordHash == "" && u.Email != null)
                .OrderBy(u => u.Email)
                .Select(u => new { u.Id, Email = u.Email! })
                .ToListAsync();
            var awaitingEmails = awaiting.Select(a => a.Email.ToLower()).ToList();
            var tokens = await _context.PasswordResetTokens
                .Where(t => awaitingEmails.Contains(t.Email.ToLower()))
                .GroupBy(t => t.Email.ToLower())
                .Select(g => new { Email = g.Key, Last = g.Max(t => t.ExpiresAt), Open = g.Any(t => !t.IsUsed && t.ExpiresAt > DateTime.UtcNow) })
                .ToListAsync();
            ViewBag.AwaitingPassword = awaiting.Select(a =>
            {
                var tk = tokens.FirstOrDefault(x => x.Email == a.Email.ToLower());
                return new AwaitingPasswordRow(a.Id, a.Email, tk?.Last, tk?.Open ?? false);
            }).ToList();
            return View();
        }

        public sealed record AwaitingPasswordRow(int UserId, string Email, DateTime? LinkExpiresUtc, bool LinkActive);

        private async Task<(bool Emailed, string? Error)> SendOnboardingEmailAsync(string to, string subject, string html)
        {
            if (!_emailSender.IsConfigured) return (false, null);
            try
            {
                await _emailSender.SendAsync(to, subject, html);
                return (true, null);
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Failed to send onboarding email to {Recipient}", to);
                return (false, ex.Message);
            }
        }

        private void ShowLinkResult(string email, string link, bool emailed, string? error, string kind)
        {
            TempData["InviteLink"] = emailed ? null : link;
            TempData["InviteEmail"] = email;
            TempData["InviteEmailed"] = emailed;
            TempData["InviteEmailError"] = error;
            TempData["InviteKind"] = kind;
        }

        /// <summary>Name of the organization an invite belongs to (falls back to the current admin's org).</summary>
        private async Task<string?> InviteOrgNameAsync(int? orgId)
        {
            var id = orgId is int o && o > 0 ? o : CurrentOrgId;
            if (id <= 0) return null;
            var name = await _context.Organizations.IgnoreQueryFilters().Where(x => x.Id == id).Select(x => x.Name).FirstOrDefaultAsync();
            return string.IsNullOrWhiteSpace(name) ? null : name.Trim();
        }

        private static string InviteEmailSubject(string? orgName) =>
            string.IsNullOrWhiteSpace(orgName) ? "Your nanosec client invitation" : $"{orgName}: your nanosec client invitation";

        private string InviteEmailHtml(string link, DateTime expiresUtc, string? orgName = null) =>
            ClientOnboarding.BuildEmail(string.IsNullOrWhiteSpace(orgName) ? "You're invited to nanosec" : $"{orgName} invited you to nanosec",
                (string.IsNullOrWhiteSpace(orgName) ? "You have" : $"{orgName} has") + " invited you to the nanosec client portal. Click the button below to enter your details, choose how many guards you want on site, and set your own password.",
                "Complete your registration", link, expiresUtc, orgName);

        private string SetPasswordEmailHtml(string link, DateTime expiresUtc) =>
            ClientOnboarding.BuildEmail("Set your nanosec password",
                "Your nanosec client account has been created. Click the button below to set your own password and sign in.",
                "Set your password", link, expiresUtc);

        [HttpPost("ResendInvite")]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> ResendInvite(int id)
        {
            var orgId = CurrentOrgId;
            var orgAdmins = Security_firm_project.Controllers.AccountController.UserOrganizations.Where(kvp => kvp.Value == orgId).Select(kvp => kvp.Key.ToLower()).ToList();
            var inv = await _context.ClientInvitations.FirstOrDefaultAsync(i => i.Id == id && !i.IsUsed && orgAdmins.Contains(i.SentByEmail.ToLower()));
            if (inv == null)
            {
                TempData["Error"] = "Invitation not found or already used.";
                return RedirectToAction(nameof(AddClient));
            }
            inv.Token = ClientOnboarding.NewToken();
            inv.CreatedAt = DateTime.UtcNow;
            inv.ExpiresAt = DateTime.UtcNow + ClientOnboarding.LinkLifetime;
            await _context.SaveChangesAsync();
            var link = Url.Action("Register", "Client", new { token = inv.Token }, Request.Scheme)!;
            var invOrgName = await InviteOrgNameAsync(inv.OrganizationId);
            var (emailed, error) = await SendOnboardingEmailAsync(inv.InvitedEmail, InviteEmailSubject(invOrgName), InviteEmailHtml(link, inv.ExpiresAt, invOrgName));
            await LogAuditAsync("Client", "Client Invitation Resent",
                $"Invitation for {inv.InvitedEmail} re-issued by {User.Identity?.Name} (previous link invalidated; {(emailed ? "emailed" : "link shown to admin")}){(error == null ? "" : ": " + error)}",
                error == null ? "Success" : "Warning");
            ShowLinkResult(inv.InvitedEmail, link, emailed, error, "invite");
            return RedirectToAction(nameof(AddClient));
        }

        [HttpPost("ResendSetPassword")]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> ResendSetPassword(int userId)
        {
            var user = await _context.Users.FirstOrDefaultAsync(u => u.Id == userId && u.Role == "Client" && u.OrganizationId == CurrentOrgId && u.PasswordHash == "" && u.Email != null);
            if (user == null)
            {
                TempData["Error"] = "Client not found, or they have already set a password.";
                return RedirectToAction(nameof(AddClient));
            }
            var (link, expiresUtc) = await IssueSetPasswordTokenAsync(user.Email!);
            var (emailed, error) = await SendOnboardingEmailAsync(user.Email!, "Set your nanosec password", SetPasswordEmailHtml(link, expiresUtc));
            await LogAuditAsync("Client", "Set-Password Link Resent",
                $"Set-password link for {user.Email} re-issued by {User.Identity?.Name} (previous links invalidated; {(emailed ? "emailed" : "link shown to admin")}){(error == null ? "" : ": " + error)}",
                error == null ? "Success" : "Warning");
            ShowLinkResult(user.Email!, link, emailed, error, "password");
            return RedirectToAction(nameof(AddClient));
        }

        private async Task<(string Link, DateTime ExpiresUtc)> IssueSetPasswordTokenAsync(string email)
        {
            var lower = email.Trim().ToLower();
            await _context.PasswordResetTokens.Where(t => t.Email.ToLower() == lower && !t.IsUsed)
                .ExecuteUpdateAsync(u => u.SetProperty(t => t.IsUsed, true));
            var tok = new PasswordResetToken
            {
                Token = ClientOnboarding.NewToken(),
                Email = lower,
                CreatedAt = DateTime.UtcNow,
                ExpiresAt = DateTime.UtcNow + ClientOnboarding.LinkLifetime,
                IsUsed = false
            };
            _context.PasswordResetTokens.Add(tok);
            await _context.SaveChangesAsync();
            return (Url.Action("SetPassword", "Client", new { token = tok.Token }, Request.Scheme)!, tok.ExpiresAt);
        }

        [HttpPost("AddClientManually")]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> AddClientManually(string clientEmail, string assignedSite, string? temporaryPassword = null, int? dayGuardsRequired = null, int? nightGuardsRequired = null)
        {
            if (!string.IsNullOrWhiteSpace(clientEmail))
            {
                var email = clientEmail.Trim().ToLower();
                if (!new System.ComponentModel.DataAnnotations.EmailAddressAttribute().IsValid(email))
                {
                    TempData["Error"] = $"'{clientEmail}' is not a valid e-mail address.";
                    return RedirectToAction(nameof(AddClient));
                }
                var exists = Security_firm_project.Controllers.AccountController.Users.ContainsKey(email)
                    || await _context.Users.IgnoreQueryFilters().AnyAsync(u => u.Email != null && u.Email.ToLower() == email);
                if (exists)
                {
                    TempData["Error"] = $"An account for {email} already exists.";
                    return RedirectToAction(nameof(AddClient));
                }

                var tempPw = temporaryPassword?.Trim() ?? "";
                var hasTempPw = tempPw.Length > 0;
                if (hasTempPw)
                {
                    var pwErr = PasswordPolicy.Validate(tempPw);
                    if (pwErr != null)
                    {
                        TempData["Error"] = pwErr;
                        return RedirectToAction(nameof(AddClient));
                    }
                }

                // Temp password from admin => MustChangePassword on first login.
                // No temp password => empty hash + emailed set-password link (client chooses; flag stays false).
                var hasherClient = new Microsoft.AspNetCore.Identity.PasswordHasher<User>();
                var user = new User
                {
                    Email = email,
                    PasswordHash = hasTempPw ? hasherClient.HashPassword(null!, tempPw) : string.Empty,
                    Role = "Client",
                    AssignedSite = assignedSite ?? string.Empty,
                    OrganizationId = CurrentOrgId,
                    MustChangePassword = hasTempPw
                };
                _context.Users.Add(user);
                await _context.SaveChangesAsync();

                Security_firm_project.Controllers.AccountController.Users[email] = (string.Empty, "Client", assignedSite ?? "", "");
                Security_firm_project.Controllers.AccountController.UserOrganizations[email] = CurrentOrgId;

                if (hasTempPw)
                {
                    await LogAuditAsync("Client", "Client Created Manually", $"Client account {email} created manually by admin with temporary password (must change on first login)");
                    TempData["Success"] = $"Client {email} created. They must change the temporary password on first login at /client/login.";
                }
                else
                {
                    await LogAuditAsync("Client", "Client Created Manually", $"Client account {email} created manually by admin (no password; awaiting client)");

                    var (link, expiresUtc) = await IssueSetPasswordTokenAsync(email);
                    var (emailed, error) = await SendOnboardingEmailAsync(email, "Set your nanosec password", SetPasswordEmailHtml(link, expiresUtc));
                    await LogAuditAsync("Client", emailed ? "Set-Password Link Emailed" : "Set-Password Link Generated",
                        $"Set-password link for {email} {(emailed ? "emailed" : "shown to admin (email not sent)")} by {User.Identity?.Name}{(error == null ? "" : ": " + error)}",
                        error == null ? "Success" : "Warning");
                    ShowLinkResult(email, link, emailed, error, "password");
                }

                if (!string.IsNullOrWhiteSpace(assignedSite) && (dayGuardsRequired.HasValue || nightGuardsRequired.HasValue))
                {
                    var siteName = assignedSite.Trim().ToLower();
                    var site = await _context.Site.FirstOrDefaultAsync(s => s.OrganizationId == CurrentOrgId && s.Name.ToLower() == siteName);
                    if (site != null)
                    {
                        var od = site.DayGuardsRequired;
                        var on = site.NightGuardsRequired;
                        if (dayGuardsRequired.HasValue) site.DayGuardsRequired = GuardCoverage.Clamp(dayGuardsRequired.Value);
                        if (nightGuardsRequired.HasValue) site.NightGuardsRequired = GuardCoverage.Clamp(nightGuardsRequired.Value);
                        await _context.SaveChangesAsync();
                        await LogAuditAsync("Site", "Guard Requirements Updated", $"{site.Name}: day {od} -> {site.DayGuardsRequired}, night {on} -> {site.NightGuardsRequired} (set by admin when adding client {email})");
                    }
                }
            }
            return RedirectToAction(nameof(AddClient));
        }

        [HttpPost("ResetGuardLogin")]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> ResetGuardLogin(string guardUsername, string? newUsername, string? newPhone, string? newPassword)
        {
            var currentKey = guardUsername?.Trim().ToLower() ?? string.Empty;
            var senderEmail = User.FindFirstValue(ClaimTypes.Name) ?? User.Identity?.Name ?? "admin@security.com";

            if (currentKey.Length == 0)
            {
                TempData["ResetGuardError"] = "Enter the guard's current username.";
                return RedirectToAction(nameof(AddGuard));
            }

            if (!string.IsNullOrWhiteSpace(newPassword))
            {
                var npError = PasswordPolicy.Validate(newPassword);
                if (npError != null)
                {
                    TempData["ResetGuardError"] = "New " + char.ToLower(npError[0]) + npError.Substring(1);
                    return RedirectToAction(nameof(AddGuard));
                }
            }

            var guardKey = currentKey.Contains("@") ? currentKey.Split('@')[0] : currentKey;
            var user = await _context.Users.FirstOrDefaultAsync(u =>
                u.Role == "Guard" && (
                    (u.Username != null && (u.Username.ToLower() == currentKey || u.Username.ToLower() == guardKey)) ||
                    (u.Email != null && (u.Email.ToLower() == currentKey || u.Email.ToLower() == guardKey + "@security.com"))));
            if (user == null)
            {
                TempData["ResetGuardError"] = $"No guard account found for '{guardUsername}'.";
                return RedirectToAction(nameof(AddGuard));
            }

            var changes = new List<string>();
            var oldUsername = user.Username ?? string.Empty;
            var newUsernameNorm = newUsername?.Trim().ToLower();

            if (!string.IsNullOrEmpty(newUsernameNorm) && newUsernameNorm != oldUsername.ToLower())
            {
                var taken = await _context.Users.AnyAsync(u => u.Username != null && u.Username.ToLower() == newUsernameNorm)
                    || Security_firm_project.Services.AccountData.Guards.ContainsKey(newUsernameNorm)
                    || Security_firm_project.Controllers.AccountController.Users.ContainsKey(newUsernameNorm);
                if (taken)
                {
                    TempData["ResetGuardError"] = $"The username '{newUsernameNorm}' is already in use by another account.";
                    return RedirectToAction(nameof(AddGuard));
                }

                // Move the in-memory credential and organization mappings so logins keep resolving
                var keys = new[] { oldUsername.ToLower(), user.Email?.ToLower() ?? "" }
                    .Where(k => k.Length > 0).Distinct();
                foreach (var key in keys)
                {
                    if (Security_firm_project.Controllers.AccountController.Users.TryGetValue(key, out var cred))
                    {
                        Security_firm_project.Controllers.AccountController.Users.Remove(key);
                        Security_firm_project.Controllers.AccountController.Users[newUsernameNorm] = cred;
                    }
                    if (Security_firm_project.Controllers.AccountController.UserOrganizations.TryGetValue(key, out var orgId))
                    {
                        Security_firm_project.Controllers.AccountController.UserOrganizations.Remove(key);
                        Security_firm_project.Controllers.AccountController.UserOrganizations[newUsernameNorm] = orgId;
                    }
                }
                if (Security_firm_project.Services.AccountData.Guards.TryGetValue(oldUsername.ToLower(), out var guardCred))
                {
                    Security_firm_project.Services.AccountData.Guards.Remove(oldUsername.ToLower());
                    guardCred.Username = newUsername!.Trim();
                    Security_firm_project.Services.AccountData.Guards[newUsernameNorm] = guardCred;
                }

                user.Username = newUsername!.Trim();
                changes.Add($"username changed to {newUsername!.Trim()}");
            }

            if (!string.IsNullOrWhiteSpace(newPhone))
            {
                var phoneNorm = NormalizeGuardPhone(newPhone);
                if (phoneNorm == null)
                {
                    TempData["ResetGuardError"] = "New phone number is invalid. Use digits (optional +); leading letter O becomes 0.";
                    return RedirectToAction(nameof(AddGuard));
                }
                user.PhoneNumber = phoneNorm;

                // Guards log in with username + phone; keep the in-memory credential copies in sync
                var keys = new[] { (user.Username ?? oldUsername).ToLower(), user.Email?.ToLower() ?? "" }
                    .Where(k => k.Length > 0).Distinct();
                foreach (var key in keys)
                {
                    if (Security_firm_project.Controllers.AccountController.Users.TryGetValue(key, out var cred))
                        Security_firm_project.Controllers.AccountController.Users[key] = (phoneNorm, cred.Role, cred.AssignedSite, cred.Region);
                }
                if (Security_firm_project.Services.AccountData.Guards.TryGetValue((user.Username ?? oldUsername).ToLower(), out var guardCred))
                    guardCred.PhoneNumber = phoneNorm;

                changes.Add("phone number updated");
            }

            if (!string.IsNullOrWhiteSpace(newPassword))
            {
                var hasher = new Microsoft.AspNetCore.Identity.PasswordHasher<User>();
                user.PasswordHash = hasher.HashPassword(user, newPassword);
                changes.Add("password reset");
            }

            if (changes.Count == 0)
            {
                TempData["ResetGuardError"] = "Nothing to update â€” enter a new username, phone number or password.";
                return RedirectToAction(nameof(AddGuard));
            }

            try
            {
                await _context.SaveChangesAsync();
            }
            catch (Exception ex)
            {
                TempData["ResetGuardError"] = "Could not save the changes: " + ex.Message;
                return RedirectToAction(nameof(AddGuard));
            }

            await LogAuditAsync(
                "Guard",
                "Guard Login Details Updated",
                $"{string.Join("; ", changes)} for guard {user.Username} by {senderEmail}");

            TempData["ResetGuardSuccess"] = $"Login details updated for guard {user.Username}: {string.Join("; ", changes)}.";
            return RedirectToAction(nameof(AddGuard));
        }

        [HttpPost("AddClient")]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> AddClient(string clientEmail, int dayGuardsRequired = 1, int nightGuardsRequired = 1, int? siteId = null)
        {
            if (string.IsNullOrWhiteSpace(clientEmail))
            {
                ModelState.AddModelError("", "Client e-mail is required.");
                ViewBag.ActiveTab = "AddClient";
                ViewBag.PendingInvitations = new List<ClientInvitation>();
                ViewBag.EmailConfigured = _emailSender.IsConfigured;
                return View();
            }

            var token = ClientOnboarding.NewToken();

            var senderEmail = User.FindFirstValue(ClaimTypes.Name) ?? User.Identity?.Name ?? "admin@security.com";

            var link = Url.Action("Register", "Client",
                new { token = token }, Request.Scheme)!;

            var invitation = new ClientInvitation
            {
                Token        = token,
                InvitedEmail = clientEmail.Trim().ToLower(),
                SentByEmail  = senderEmail,
                CreatedAt    = DateTime.UtcNow,
                ExpiresAt    = DateTime.UtcNow + ClientOnboarding.LinkLifetime,
                IsUsed       = false,
                OrganizationId = CurrentOrgId > 0 ? CurrentOrgId : null
            };
            invitation.SiteId = siteId is int psid && psid > 0 && await _context.Site.AnyAsync(s => s.Id == psid && s.OrganizationId == CurrentOrgId) ? psid : null;
            invitation.DayGuardsRequired = GuardCoverage.Clamp(dayGuardsRequired);
            invitation.NightGuardsRequired = GuardCoverage.Clamp(nightGuardsRequired);

            try
            {
                _context.ClientInvitations.Add(invitation);
                await _context.SaveChangesAsync();
            }
            catch (Exception ex)
            {
                ModelState.AddModelError("", "Could not save invitation: " + ex.Message);
                ViewBag.ActiveTab = "AddClient";
                ViewBag.PendingInvitations = new List<ClientInvitation>();
                ViewBag.EmailConfigured = _emailSender.IsConfigured;
                return View();
            }

            // Deliver the invite by e-mail when configured; otherwise show the link to the admin.
            var inviteOrgName = await InviteOrgNameAsync(invitation.OrganizationId);
            var (emailed, emailError) = await SendOnboardingEmailAsync(invitation.InvitedEmail, InviteEmailSubject(inviteOrgName), InviteEmailHtml(link, invitation.ExpiresAt, inviteOrgName));
            await LogAuditAsync("Client",
                emailed ? "Client Invitation Emailed" : "Client Registration Link Generated",
                emailed
                    ? $"Invitation emailed to {invitation.InvitedEmail} by {senderEmail} (suggested guards: day {invitation.DayGuardsRequired} / night {invitation.NightGuardsRequired})"
                    : $"Registration link generated for {invitation.InvitedEmail} by {senderEmail} (suggested guards: day {invitation.DayGuardsRequired} / night {invitation.NightGuardsRequired}; email not sent){(emailError == null ? string.Empty : ": " + emailError)}",
                emailError == null ? "Success" : "Warning");
            ShowLinkResult(clientEmail.Trim(), link, emailed, emailError, "invite");
            return RedirectToAction(nameof(AddClient));
        }

        // CLIENTS TAB

        public class ClientViewModel
        {
            public string Email { get; set; } = string.Empty;
            public string AssignedSite { get; set; } = string.Empty;
            public int OpenComplaints { get; set; }
            public int TotalComplaints { get; set; }
            public List<ClientComplaints> Complaints { get; set; } = new();
        }

        [HttpGet("Clients")]
        public async Task<IActionResult> Clients()
        {
            var orgId = CurrentOrgId;

            // Fetch manually created clients from DB
            var dbClients = await _context.Users
                .Where(u => u.Role == "Client" && u.OrganizationId == orgId)
                .Select(u => new ClientViewModel
                {
                    Email = u.Email,
                    AssignedSite = u.AssignedSite ?? ""
                })
                .ToListAsync();
            
            var clients = dbClients.OrderBy(c => c.Email).ToList();

            var orgAdmins = await _context.Users
                .Where(u => u.OrganizationId == orgId && (u.Role == "Admin" || u.Role == "SuperAdmin"))
                .Select(u => u.Email.ToLower())
                .ToListAsync();

            var registeredViaInvite = await _context.ClientInvitations
                .Where(i => i.IsUsed && orgAdmins.Contains(i.SentByEmail.ToLower()))
                .Select(i => i.InvitedEmail.ToLower())
                .Distinct()
                .ToListAsync();

            foreach (var email in registeredViaInvite)
            {
                if (!clients.Any(c => c.Email.ToLower() == email))
                {
                    var u = await _context.Users.FirstOrDefaultAsync(x => x.Email.ToLower() == email);
                    clients.Add(new ClientViewModel { Email = email, AssignedSite = u?.AssignedSite ?? "" });
                }
            }

            var allComplaints = await _context.ClientComplaints
                .Include(c => c.Site)
                .Where(c => c.Site != null && c.Site.OrganizationId == orgId)
                .ToListAsync();

            foreach (var client in clients)
            {
                var cc = allComplaints.Where(c => c.ClientUserId.ToLower() == client.Email.ToLower()).OrderByDescending(c => c.CreatedAt).ToList();
                client.TotalComplaints = cc.Count;
                client.OpenComplaints = cc.Count(c => c.Status == "Open");
                client.Complaints = cc;
            }

            ViewBag.PendingSiteChanges = await _context.SiteChangeRequests
                .Include(r => r.FromSite)
                .Where(r => r.OrganizationId == orgId && r.Status == "Pending")
                .OrderBy(r => r.CreatedAt)
                .ToListAsync();

            var pendingGuardReqs = await _context.GuardRequirementRequests
                .Include(r => r.Site)
                .Where(r => r.OrganizationId == orgId && r.Status == "Pending")
                .OrderBy(r => r.CreatedAt)
                .ToListAsync();
            var guardClientPks = pendingGuardReqs.Select(r => r.ClientUserPk).Where(id => id > 0).Distinct().ToList();
            var guardClients = guardClientPks.Count == 0
                ? new Dictionary<int, User>()
                : await _context.Users.AsNoTracking().Where(u => guardClientPks.Contains(u.Id)).ToDictionaryAsync(u => u.Id);
            var guardClientLabels = new Dictionary<int, string>();
            foreach (var r in pendingGuardReqs)
            {
                guardClients.TryGetValue(r.ClientUserPk, out var u);
                var name = (u?.Username ?? "").Trim();
                var email = (u?.Email ?? "").Trim();
                string label;
                if (name.Length > 0 && email.Length > 0 && !name.Equals(email, StringComparison.OrdinalIgnoreCase))
                    label = $"{name} Â· {email}";
                else if (email.Length > 0) label = email;
                else if (name.Length > 0) label = name;
                else label = string.IsNullOrWhiteSpace(r.ClientUserId) ? "Unknown client" : r.ClientUserId;
                guardClientLabels[r.Id] = label;
            }
            ViewBag.PendingGuardRequirements = pendingGuardReqs;
            ViewBag.PendingGuardClientLabels = guardClientLabels;

            ViewBag.ActiveTab = "Clients";
            ViewBag.CurrentOrgId = orgId;
            ViewBag.AvailableSites = await _context.Site.Where(s => s.OrganizationId == orgId).ToListAsync();
            return View(clients);
        }


        // ???????????????????????????????????????????????????????????????????????
        //  AUDIT LOGS TAB
        // ???????????????????????????????????????????????????????????????????????

        [HttpGet("AuditLogs")]
        public async Task<IActionResult> AuditLogs(string? tab, string? categoryFilter, string? searchFilter, string? dateFilter, string? statusFilter, string? roleFilter)
        {
            var activeTab = string.Equals(tab, "security", StringComparison.OrdinalIgnoreCase) ? "Security" : "Activity";

            var activityLogs = await GetUnifiedAuditLogsAsync();
            var securityLogs = await GetSecurityLogsAsync();

            // Activity Logs Filtering
            var filteredActivity = activityLogs;
            if (!string.IsNullOrWhiteSpace(categoryFilter))
            {
                if (categoryFilter.Equals("FieldOps", StringComparison.OrdinalIgnoreCase))
                    filteredActivity = filteredActivity.Where(l => l.Category == "Supervision" || l.Category == "Client" || l.Category == "Complaint").ToList();
                else
                    filteredActivity = filteredActivity.Where(l => l.Category.Equals(categoryFilter, StringComparison.OrdinalIgnoreCase)).ToList();
            }
            if (!string.IsNullOrWhiteSpace(searchFilter))
            {
                var sf = searchFilter.Trim().ToLower();
                filteredActivity = filteredActivity.Where(l => l.Actor.ToLower().Contains(sf) ||
                                                               l.Action.ToLower().Contains(sf) ||
                                                               l.Detail.ToLower().Contains(sf)).ToList();
            }
            if (DateTime.TryParse(dateFilter, out var dtAct))
            {
                filteredActivity = filteredActivity.Where(l => l.Timestamp.Date == dtAct.Date).ToList();
            }

            // Security Logs Filtering
            var filteredSecurity = securityLogs;
            if (!string.IsNullOrWhiteSpace(statusFilter))
            {
                filteredSecurity = filteredSecurity.Where(s => s.Status.Equals(statusFilter, StringComparison.OrdinalIgnoreCase)).ToList();
            }
            if (!string.IsNullOrWhiteSpace(roleFilter))
            {
                filteredSecurity = filteredSecurity.Where(s => s.RoleOrType.Contains(roleFilter, StringComparison.OrdinalIgnoreCase)).ToList();
            }
            if (!string.IsNullOrWhiteSpace(searchFilter))
            {
                var sf = searchFilter.Trim().ToLower();
                filteredSecurity = filteredSecurity.Where(s => s.Credential.ToLower().Contains(sf) ||
                                                               s.IpAddress.ToLower().Contains(sf) ||
                                                               s.Action.ToLower().Contains(sf) ||
                                                               s.Details.ToLower().Contains(sf)).ToList();
            }
            if (DateTime.TryParse(dateFilter, out var dtSec))
            {
                filteredSecurity = filteredSecurity.Where(s => s.Timestamp.Date == dtSec.Date).ToList();
            }

            var vm = new AuditLogsViewModel
            {
                ActiveTab = activeTab,
                ActivityLogs = filteredActivity,
                SecurityLogs = filteredSecurity,
                TotalActivityCount = activityLogs.Count,
                TotalSecurityCount = securityLogs.Count,
                SuccessfulLoginsCount = securityLogs.Count(s => s.Status.Equals("Success", StringComparison.OrdinalIgnoreCase)),
                FailedLoginsCount = securityLogs.Count(s => s.Status.Equals("Failed", StringComparison.OrdinalIgnoreCase)),
                CategoryFilter = categoryFilter ?? "",
                SearchFilter = searchFilter ?? "",
                DateFilter = dateFilter ?? "",
                StatusFilter = statusFilter ?? "",
                RoleFilter = roleFilter ?? ""
            };

            ViewBag.ActiveTab = "AuditLogs";
            ViewBag.CategoryFilter = categoryFilter ?? "";
            ViewBag.SearchFilter = searchFilter ?? "";
            ViewBag.DateFilter = dateFilter ?? "";
            ViewBag.StatusFilter = statusFilter ?? "";
            ViewBag.RoleFilter = roleFilter ?? "";
            ViewBag.TotalCount = activeTab == "Security" ? filteredSecurity.Count : filteredActivity.Count;

            // Named explicitly: this action is also reached through the ActivityLogs and
            // SecurityLogs routes below, and View(model) would resolve the view from the
            // routed action name and fail to find ActivityLogs.cshtml/SecurityLogs.cshtml.
            return View(nameof(AuditLogs), vm);
        }

        [HttpGet("ActivityLogs")]
        public Task<IActionResult> ActivityLogs(string? categoryFilter, string? searchFilter, string? dateFilter)
            => AuditLogs("activity", categoryFilter, searchFilter, dateFilter, null, null);

        [HttpGet("SecurityLogs")]
        public Task<IActionResult> SecurityLogs(string? searchFilter, string? dateFilter, string? statusFilter, string? roleFilter)
            => AuditLogs("security", null, searchFilter, dateFilter, statusFilter, roleFilter);

        // ?? Helper: Log explicit audit entry ??????????????????????????????????
        private async Task LogAuditAsync(string category, string action, string detail, string status = "Success")
        {
            try
            {
                var actor = User.FindFirstValue(ClaimTypes.Name) ?? User.Identity?.Name ?? "admin@security.com";
                _context.AuditLogs.Add(new AuditLog
                {
                    Timestamp = DateTime.UtcNow,
                    Actor = actor,
                    Category = category,
                    Action = action,
                    Detail = detail,
                    Status = status
                });
                await _context.SaveChangesAsync();
            }
            catch { }
        }

        // ?? Helper: Aggregate unified audit logs across operations ????????????
        private async Task<List<AuditLogItem>> GetUnifiedAuditLogsAsync()
        {
            var list = new List<AuditLogItem>(); var orgId = CurrentOrgId; var orgAdmins = Security_firm_project.Controllers.AccountController.UserOrganizations.Where(kvp => kvp.Value == orgId).Select(kvp => kvp.Key.ToLower()).ToList();

            // 1. Explicit DB AuditLogs (excluding Security auth events)
            try
            {
                var dbLogs = await _context.AuditLogs.Where(l => l.Category != "Security" && orgAdmins.Contains(l.Actor.ToLower())).OrderByDescending(a => a.Timestamp).Take(200).ToListAsync();
                foreach (var l in dbLogs)
                {
                    list.Add(new AuditLogItem
                    {
                        Id = l.Id,
                        Timestamp = l.Timestamp,
                        Actor = l.Actor,
                        Category = l.Category,
                        Action = l.Action,
                        Detail = l.Detail,
                        Status = l.Status
                    });
                }
            }
            catch { }

            // 2. Attendance check-ins
            try
            {
                var attendances = await _context.Attendance.Include(a => a.Site).Where(a => a.Site != null && a.Site.OrganizationId == orgId).OrderByDescending(a => a.Timestamp).Take(60).ToListAsync();
                foreach (var a in attendances)
                {
                    list.Add(new AuditLogItem
                    {
                        Timestamp = a.Timestamp,
                        Actor = a.GuardId,
                        Category = "Attendance",
                        Action = a.IsWithinGeofence ? "Guard Check-In" : "Guard Check-In (Out of Geofence)",
                        Detail = $"Site: {a.Site?.Name ?? a.SiteId.ToString()} | Loc: {a.Latitude:F4}, {a.Longitude:F4}",
                        Status = a.IsWithinGeofence ? "Success" : "Warning",
                        Id = a.Id,
                        SiteName = a.Site?.Name ?? a.SiteId?.ToString(),
                        Guard = a.GuardId,
                        Latitude = a.Latitude,
                        Longitude = a.Longitude,
                        PhotoPath = a.PhotoPath,
                        Notes = a.CheckOutNote,
                        ExtraInfo = $"Shift: {a.Shift} | Within geofence: {(a.IsWithinGeofence ? "Yes" : "No")}" + (a.CheckOutTimestamp.HasValue ? $" | Checked out (UTC): {a.CheckOutTimestamp:yyyy-MM-dd HH:mm}" + (a.CheckOutByAdmin ? $" by admin {a.CheckOutClosedBy}" : "") : " | Not checked out"),
                        DetailUrl = "/Admin/Attendance",
                        DetailUrlLabel = "Open Attendance records"
                    });
                }
            }
            catch { }

            // 3. Digital OB Incidents
            try
            {
                var incidents = await _context.DigitalOB.Include(d => d.Site).Where(d => d.Site != null && d.Site.OrganizationId == orgId).OrderByDescending(d => d.Timestamp).Take(60).ToListAsync();
                foreach (var inc in incidents)
                {
                    list.Add(new AuditLogItem
                    {
                        Timestamp = inc.Timestamp,
                        Actor = inc.GuardId,
                        Category = "Incident",
                        Action = $"Incident Log: {inc.IncidentType}",
                        Detail = $"Site: {inc.Site?.Name ?? inc.SiteId.ToString()} | Priority: {inc.Priority} | {inc.Description}",
                        Status = (inc.Priority == "Critical" || inc.Priority == "High") ? "Warning" : "Success",
                        Id = inc.Id,
                        SiteName = inc.Site?.Name ?? inc.SiteId.ToString(),
                        Guard = inc.GuardId,
                        PhotoPath = inc.PhotoPath,
                        Notes = inc.Description,
                        ExtraInfo = $"Entry type: {inc.EntryType} | Priority: {inc.Priority} | Shift: {inc.Shift} | Status: {inc.Status}" + (string.IsNullOrWhiteSpace(inc.ResolutionNotes) ? "" : $" | Resolution: {inc.ResolutionNotes}"),
                        DetailUrl = "/Admin/Incidents",
                        DetailUrlLabel = "Open in Incidents"
                    });
                }
            }
            catch { }

            // 4. Supervisor Visits
            try
            {
                var visits = await _context.Supervisorvisits.Include(v => v.Site).Where(v => v.Site != null && v.Site.OrganizationId == orgId).OrderByDescending(v => v.VisitTime).Take(40).ToListAsync();
                foreach (var v in visits)
                {
                    list.Add(new AuditLogItem
                    {
                        Timestamp = v.VisitTime,
                        Actor = v.SupervisorId,
                        Category = "Supervision",
                        Action = "Supervisor Site Inspection",
                        Detail = $"Site: {v.Site?.Name ?? v.SiteId.ToString()} | Satisfactory: {(v.IsSiteSatisfactory ? "Yes" : "No")} | {v.Remarks}",
                        Status = v.IsSiteSatisfactory ? "Success" : "Warning",
                        SiteName = v.Site?.Name ?? v.SiteId.ToString(),
                        Notes = v.Remarks,
                        ExtraInfo = $"Site satisfactory: {(v.IsSiteSatisfactory ? "Yes" : "No")}"
                    });
                }
            }
            catch { }

            // 5. Client Complaints
            try
            {
                var complaints = await _context.ClientComplaints.Include(c => c.Site).Where(c => c.Site != null && c.Site.OrganizationId == orgId).OrderByDescending(c => c.CreatedAt).Take(40).ToListAsync();
                foreach (var c in complaints)
                {
                    list.Add(new AuditLogItem
                    {
                        Timestamp = c.CreatedAt,
                        Actor = c.ClientUserId,
                        Category = "Complaint",
                        Action = $"Complaint: {c.Subject}",
                        Detail = $"Site: {c.Site?.Name ?? c.SiteId.ToString()} | Status: {c.Status} | {c.Description}",
                        Status = c.Status == "Resolved" ? "Success" : "Warning",
                        SiteName = c.Site?.Name ?? c.SiteId.ToString(),
                        Notes = c.Description,
                        ExtraInfo = $"Subject: {c.Subject} | Complaint status: {c.Status}",
                        DetailUrl = "/Admin/Complaints",
                        DetailUrlLabel = "Open Complaints"
                    });
                }
            }
            catch { }

            // 6. Client Invitations
            try
            {
                var invites = await _context.ClientInvitations.Where(i => orgAdmins.Contains(i.SentByEmail.ToLower())).OrderByDescending(i => i.CreatedAt).Take(40).ToListAsync();
                foreach (var inv in invites)
                {
                    list.Add(new AuditLogItem
                    {
                        Timestamp = inv.CreatedAt,
                        Actor = string.IsNullOrEmpty(inv.SentByEmail) ? "admin@security.com" : inv.SentByEmail,
                        Category = "Client",
                        Action = inv.IsUsed ? "Client Registered" : "Registration Link Sent",
                        Detail = $"Recipient: {inv.InvitedEmail} | Expires: {inv.ExpiresAt:dd MMM yyyy} | Used: {inv.IsUsed}",
                        Status = "Success",
                        ExtraInfo = $"Recipient: {inv.InvitedEmail} | Expires (UTC): {inv.ExpiresAt:yyyy-MM-dd HH:mm} | Used: {(inv.IsUsed ? "Yes" : "No")}",
                        DetailUrl = "/Admin/Clients",
                        DetailUrlLabel = "Open Clients"
                    });
                }
            }
            catch { }

            return list.OrderByDescending(x => x.Timestamp).ToList();
        }

        // â”€â”€ Helper: Aggregate security authentication logs â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€
        private async Task<List<SecurityLogItem>> GetSecurityLogsAsync()
        {
            var list = new List<SecurityLogItem>();
            try
            {
                var secLogs = await _context.AuditLogs
                    .Where(l => l.Category == "Security")
                    .OrderByDescending(l => l.Timestamp)
                    .Take(300)
                    .ToListAsync();

                foreach (var l in secLogs)
                {
                    list.Add(ParseSecurityLog(l));
                }
            }
            catch { }

            return list;
        }

        private SecurityLogItem ParseSecurityLog(AuditLog l)
        {
            string ip = "127.0.0.1";
            string role = "User";
            string cred = l.Actor;

            if (!string.IsNullOrEmpty(l.Detail))
            {
                var mIp = System.Text.RegularExpressions.Regex.Match(l.Detail, @"IP:\s*([^\s|]+)");
                if (mIp.Success) ip = mIp.Groups[1].Value;

                var mRole = System.Text.RegularExpressions.Regex.Match(l.Detail, @"Role:\s*([^\s|]+)");
                if (mRole.Success) role = mRole.Groups[1].Value;
                else if (l.Action.Contains("Guard", StringComparison.OrdinalIgnoreCase)) role = "Guard";
                else if (l.Action.Contains("Staff", StringComparison.OrdinalIgnoreCase) || l.Action.Contains("Admin", StringComparison.OrdinalIgnoreCase)) role = "Staff / Admin";
                else if (l.Action.Contains("Super", StringComparison.OrdinalIgnoreCase)) role = "Supervisor";
                else if (l.Action.Contains("Client", StringComparison.OrdinalIgnoreCase)) role = "Client";

                var mCred = System.Text.RegularExpressions.Regex.Match(l.Detail, @"(?:Attempted\s+)?Credential:\s*'?(.*?)'?(?:\s*\||$)");
                if (mCred.Success && !string.IsNullOrWhiteSpace(mCred.Groups[1].Value))
                    cred = mCred.Groups[1].Value.Trim('\'', ' ');
            }

            return new SecurityLogItem
            {
                Id = l.Id,
                Timestamp = l.Timestamp,
                Credential = string.IsNullOrWhiteSpace(cred) ? l.Actor : cred,
                RoleOrType = role,
                Action = l.Action,
                IpAddress = ip,
                Status = l.Status,
                Details = l.Detail
            };
        }

        // ???????????????????????????????????????????????????????????????????????
        // DIGITAL OB TAB
        // ???????????????????????????????????????????????????????????????????????

        [HttpGet("DigitalOB")]
        public async Task<IActionResult> DigitalOB(string? guardFilter, int? siteFilter, string? priorityFilter, string? categoryFilter, string? typeFilter, string? statusFilter, string? dateFrom, string? dateTo)
        {
            // Option 3: Admin Overview OB is the Razor page; keep /Admin/DigitalOB as an alias.
            if (User.IsInRole("Admin")) return Redirect("/DigitalOBPages/Index");
            var orgId = CurrentOrgId;
            await IncidentVerification.CheckOverdueAsync(_context, _emailSender, _logger, orgId);

            // Default to Unresolved so resolved incidents stay hidden unless explicitly requested by the admin
            statusFilter = string.IsNullOrWhiteSpace(statusFilter) ? "Unresolved" : statusFilter.Trim();

            var query = _context.DigitalOB
                .Include(d => d.Site)
                .Where(d => d.Site != null && d.Site.OrganizationId == orgId)
                .AsQueryable();

            if (!string.IsNullOrWhiteSpace(guardFilter))
                query = query.Where(d => d.GuardId.ToLower().Contains(guardFilter.Trim().ToLower()));

            if (siteFilter.HasValue)
                query = query.Where(d => d.SiteId == siteFilter.Value);

            if (!string.IsNullOrWhiteSpace(priorityFilter))
                query = query.Where(d => d.Priority == priorityFilter);

            if (!string.IsNullOrWhiteSpace(categoryFilter))
                query = query.Where(d => d.IncidentType == categoryFilter);

            if (!string.IsNullOrWhiteSpace(typeFilter))
                query = query.Where(d => d.EntryType == typeFilter);

            if (string.Equals(statusFilter, "Unresolved", StringComparison.OrdinalIgnoreCase))
            {
                // Resolved-but-unverified incidents stay visible (own "Awaiting verification" section).
                query = query.Where(d => d.Status != "Resolved" || d.VerificationStatus == IncidentVerification.Pending);
            }
            else if (string.Equals(statusFilter, "Resolved", StringComparison.OrdinalIgnoreCase))
            {
                query = query.Where(d => d.Status == "Resolved");
            }
            else if (!string.Equals(statusFilter, "All", StringComparison.OrdinalIgnoreCase))
            {
                query = query.Where(d => d.Status == statusFilter);
            }

            if (!string.IsNullOrWhiteSpace(dateFrom) && DateTime.TryParse(dateFrom, out var from))
                query = query.Where(d => d.Timestamp >= from);

            if (!string.IsNullOrWhiteSpace(dateTo) && DateTime.TryParse(dateTo, out var to))
                query = query.Where(d => d.Timestamp < to.AddDays(1));

            var entries = await query
                .OrderByDescending(d => d.Timestamp)
                .Take(200)
                .ToListAsync();

            // Stats for summary cards and tabs
            var allOrgEntries = _context.DigitalOB.Include(d => d.Site).Where(d => d.Site != null && d.Site.OrganizationId == orgId);
            ViewBag.TotalEntries = await allOrgEntries.CountAsync();
            ViewBag.UnresolvedCount = await allOrgEntries.CountAsync(d => d.Status != "Resolved");
            ViewBag.ResolvedCount = await allOrgEntries.CountAsync(d => d.Status == "Resolved");
            ViewBag.CriticalCount = await allOrgEntries.CountAsync(d => d.Priority == "Critical" && d.Status != "Resolved");
            ViewBag.HighCount = await allOrgEntries.CountAsync(d => d.Priority == "High" && d.Status != "Resolved");
            ViewBag.TodayCount = await allOrgEntries.CountAsync(d => d.Timestamp >= DateTime.UtcNow.Date);

            // Org-scoped staff for the assign dropdowns (mirrors the supervisor/guard OB page)
            var staff = await _context.Users
                .Where(u => u.Email != null && u.OrganizationId == orgId)
                .Select(u => new { u.Email, u.Role })
                .ToListAsync();
            ViewBag.SupervisorOptions = staff.Where(u => u.Role == "Supervisor").Select(u => u.Email!).Distinct().ToList();

            ViewBag.ActiveTab = "DigitalOB";
            ViewBag.Sites = await _context.Site.Where(s => s.OrganizationId == orgId).ToListAsync();
            ViewBag.GuardFilter = guardFilter ?? "";
            ViewBag.SiteFilter = siteFilter;
            ViewBag.PriorityFilter = priorityFilter ?? "";
            ViewBag.CategoryFilter = categoryFilter ?? "";
            ViewBag.TypeFilter = typeFilter ?? "";
            ViewBag.StatusFilter = statusFilter;
            ViewBag.DateFrom = dateFrom ?? "";
            ViewBag.DateTo = dateTo ?? "";

            return View(entries);
        }

        private async Task<DigitalOB?> FindOrgObEntryAsync(int id)
        {
            var orgId = CurrentOrgId;
            return await _context.DigitalOB
                .Include(d => d.Site)
                .FirstOrDefaultAsync(d => d.Id == id && d.Site != null && d.Site.OrganizationId == orgId);
        }

        [HttpPost("AssignOB")]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> AssignOB(int id, string? assignedSupervisor)
        {
            var entry = await FindOrgObEntryAsync(id);
            if (entry == null) return NotFound();

            if (string.Equals(entry.Status, "Resolved", StringComparison.OrdinalIgnoreCase))
            {
                TempData["OBStatus"] = $"Incident #{id} is already resolved. Reopen it before changing assignment.";
                return Redirect("/Admin/Incidents");
            }

            entry.AssignedSupervisor = string.IsNullOrWhiteSpace(assignedSupervisor) ? null : assignedSupervisor.Trim();
            // Admin-to-admin assignment was removed; incidents are assigned to a supervisor (who can hand simple ones to a guard).
            entry.Status = (entry.AssignedSupervisor != null || (entry.AssignedGuardId != null && entry.GuardStatus != "Resolved")) ? "Assigned" : "Open";
            entry.LastAdminActionAt = DateTime.UtcNow;
            await CriticalIncidents.AddTimelineAsync(_context, entry, User.Identity?.Name ?? "Admin", "Admin", "Update",
                entry.AssignedSupervisor != null ? $"Assigned to supervisor {entry.AssignedSupervisor}." : "Supervisor assignment cleared.");
            await _context.SaveChangesAsync();

            TempData["OBStatus"] = entry.Status == "Assigned"
                ? $"Incident #{id} assigned."
                : $"Assignment cleared for #{id} (status back to Open).";
            return Redirect("/Admin/Incidents");
        }

        [HttpPost("ResolveOB")]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> ResolveOB(int id, string? resolutionNotes, IFormFile? resolutionPhoto, string? returnUrl)
        {
            var entry = await FindOrgObEntryAsync(id);
            if (entry == null) return NotFound();

            if (string.Equals(entry.Status, "Resolved", StringComparison.OrdinalIgnoreCase))
            {
                TempData["OBStatus"] = $"Incident #{id} was already resolved{(entry.ResolvedAt.HasValue ? " at " + entry.ResolvedAt.Value.ToLocalTime().ToString("dd MMM yyyy HH:mm") : "")}.";
                return ObBack(returnUrl);
            }

            if (!CriticalIncidents.CanResolve(User, entry))
            {
                TempData["OBStatus"] = CriticalIncidents.OnlyAdminResolves;
                return ObBack(returnUrl);
            }
            var notes = string.IsNullOrWhiteSpace(resolutionNotes) ? entry.ResolutionNotes : resolutionNotes.Trim();
            if (string.IsNullOrWhiteSpace(notes))
            {
                TempData["OBStatus"] = $"Add a resolution note to resolve incident #{id}.";
                return ObBack(returnUrl);
            }
            var (photo, photoErr) = await IncidentVerification.SavePhotoAsync(HttpContext.RequestServices.GetRequiredService<IUploadStorage>(), resolutionPhoto);
            if (photoErr != null)
            {
                TempData["OBStatus"] = photoErr;
                return ObBack(returnUrl);
            }
            var now = DateTime.UtcNow;
            var by = EmergencyExitService.Trunc(User.Identity?.Name ?? "Admin", 120);
            var due = now.Add(IncidentVerification.FollowUpWindow);
            var rows = await _context.DigitalOB
                .Where(d => d.Id == entry.Id && d.Status != "Resolved")
                .ExecuteUpdateAsync(s => s
                    .SetProperty(d => d.ResolutionNotes, notes)
                    .SetProperty(d => d.ResolvedAt, now)
                    .SetProperty(d => d.Status, "Resolved")
                    .SetProperty(d => d.VerificationStatus, IncidentVerification.Pending)
                    .SetProperty(d => d.ResolvedBy, by)
                    .SetProperty(d => d.FollowUpDueAt, due)
                    .SetProperty(d => d.VerifiedBy, (string?)null)
                    .SetProperty(d => d.VerifiedAt, (DateTime?)null)
                    .SetProperty(d => d.VerificationNote, (string?)null)
                    .SetProperty(d => d.OverdueNotifiedAt, (DateTime?)null)
                    .SetProperty(d => d.ResolutionPhotoPath, d => photo ?? d.ResolutionPhotoPath));

            if (rows == 0)
            {
                TempData["OBStatus"] = $"Incident #{id} was resolved by someone else just now.";
                return ObBack(returnUrl);
            }

            entry.ResolutionNotes = notes; entry.Status = "Resolved"; entry.ResolvedAt = now;
            IncidentVerification.MarkResolved(entry, by, now, photo);
            entry.LastAdminActionAt = now;
            IncidentVerification.Audit(_context, by, "Resolve OB entry", $"OB #{entry.Id} resolved (pending verification){(photo != null ? ", proof photo attached" : "")}: {notes}");
            await CriticalIncidents.AddTimelineAsync(_context, entry, by, "Admin", "Resolved", notes, photo);
            await _context.SaveChangesAsync();
            await IncidentVerification.OnResolvedAsync(_context, _emailSender, _logger, entry, by);
            TempData["OBStatus"] = $"Incident #{id} marked resolved - pending verification by a supervisor (or another admin).";
            return ObBack(returnUrl);
        }

        private IActionResult ObBack(string? returnUrl) =>
            !string.IsNullOrEmpty(returnUrl) && Url.IsLocalUrl(returnUrl) ? LocalRedirect(returnUrl) : Redirect("/Admin/Incidents");

        [HttpPost("ReopenOB")]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> ReopenOB(int id)
        {
            var entry = await FindOrgObEntryAsync(id);
            if (entry == null) return NotFound();

            entry.Status = (entry.AssignedSupervisor != null || (entry.AssignedGuardId != null && entry.GuardStatus != "Resolved")) ? "Assigned" : "Open";
            entry.ResolvedAt = null;
            entry.ResolutionNotes = null;
            if (entry.VerificationStatus == IncidentVerification.Pending) entry.VerificationStatus = null;
            entry.LastAdminActionAt = DateTime.UtcNow;
            await CriticalIncidents.AddTimelineAsync(_context, entry, User.Identity?.Name ?? "Admin", "Admin", "Reopened", "Reopened by admin.");
            await _context.SaveChangesAsync();

            TempData["OBStatus"] = $"Incident #{id} reopened.";
            return Redirect("/Admin/Incidents");
        }
        // â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€
        //  LIVE GPS BEACON  â€” called by the guard's browser every 30 s
        // â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€

        /// <summary>
        /// Guard browser posts {lat, lng} every 30 s.
        /// Stored in memory â€” no DB write, no migration.
        /// </summary>
        [HttpPost("UpdateGuardLocation")]
        [Authorize(Roles = "Guard,Admin")]
        public IActionResult UpdateGuardLocation([FromBody] GuardLocationPayload payload)
        {
            if (payload == null || payload.Lat == 0 && payload.Lng == 0)
                return BadRequest(new { ok = false });

            var guardId = User.FindFirst(System.Security.Claims.ClaimTypes.Name)?.Value
                       ?? User.FindFirst(System.Security.Claims.ClaimTypes.Email)?.Value;

            if (string.IsNullOrEmpty(guardId))
                return Unauthorized(new { ok = false });

            LiveGpsStore[guardId] = new LiveGpsEntry(payload.Lat, payload.Lng, DateTime.UtcNow);
            return Ok(new { ok = true, guardId });
        }

        public class GuardLocationPayload
        {
            public double Lat { get; set; }
            public double Lng { get; set; }
        }

        /// <summary>
        /// Admin dashboard polls this per-guard to refresh the live dot.
        /// Returns the most recent live beacon or falls back to last check-in.
        /// </summary>
        [HttpGet("GuardLocation/{guardId}")]
        public async Task<IActionResult> GetGuardLiveLocation(string guardId)
        {
            // Check live store first
            if (LiveGpsStore.TryGetValue(guardId, out var live)
                && (DateTime.UtcNow - live.UpdatedAt).TotalMinutes < 5) // stale after 5 min
            {
                return Ok(new
                {
                    isLive = true,
                    lat = live.Lat,
                    lng = live.Lng,
                    updatedAt = live.UpdatedAt,
                    mapsUrl = $"https://www.google.com/maps?q={live.Lat},{live.Lng}"
                });
            }

            // Fallback: latest check-in from DB
            var orgId = CurrentOrgId;
            var att = await _context.Attendance
                .Where(a => a.GuardId.ToLower() == guardId.ToLower())
                .OrderByDescending(a => a.Timestamp)
                .FirstOrDefaultAsync();

            if (att != null && att.Latitude != 0)
            {
                return Ok(new
                {
                    isLive = false,
                    lat = att.Latitude,
                    lng = att.Longitude,
                    updatedAt = att.Timestamp,
                    mapsUrl = $"https://www.google.com/maps?q={att.Latitude},{att.Longitude}"
                });
            }

            return Ok(new { isLive = false, lat = (double?)null, lng = (double?)null, updatedAt = (DateTime?)null, mapsUrl = (string?)null });
        }

        // -----------------------------------------------------------------------
        //  VISITORS TAB  (read-only for admins)
        //  Visitor credentials are captured by guards/supervisors on /VisitorPages.
        //  Admins only view guard/supervisor-entered records for their own org.
        // -----------------------------------------------------------------------

        /// <summary>Ids (username, email, email local-part) of the org's guards and supervisors.</summary>
        private async Task<List<string>> OrgFieldStaffIdsAsync(int orgId)
        {
            var staff = await _context.Users
                .Where(u => u.OrganizationId == orgId && (u.Role == "Guard" || u.Role == "Supervisor"))
                .Select(u => new { u.Username, u.Email }).ToListAsync();
            var ids = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var u in staff)
            {
                if (!string.IsNullOrWhiteSpace(u.Username)) ids.Add(u.Username.Trim());
                if (!string.IsNullOrWhiteSpace(u.Email))
                {
                    ids.Add(u.Email.Trim());
                    var at = u.Email.IndexOf('@'); if (at > 0) ids.Add(u.Email.Substring(0, at).Trim());
                }
            }
            return ids.ToList();
        }

        private async Task<IQueryable<Visitor>> GuardVisitorsAsync(int orgId)
        {
            var ids = await OrgFieldStaffIdsAsync(orgId);
            return _context.Visitors.Include(v => v.Site)
                .Where(v => v.Site != null && v.Site.OrganizationId == orgId && ids.Contains(v.GuardId));
        }

        [HttpGet("Visitors")]
        public async Task<IActionResult> Visitors(int? siteFilter, string? dateFilter, string? search)
        {
            var orgId = CurrentOrgId;
            var sites = await _context.Site.Where(s => s.OrganizationId == orgId).OrderBy(s => s.Name).ToListAsync();
            var baseQ = await GuardVisitorsAsync(orgId);
            var q = baseQ;
            if (siteFilter.HasValue) q = q.Where(v => v.SiteId == siteFilter.Value);
            if (!string.IsNullOrWhiteSpace(dateFilter) && DateTime.TryParse(dateFilter, out var d))
            {
                var from = d.Date; var to = from.AddDays(1);
                q = q.Where(v => v.TimeIn >= from && v.TimeIn < to);
            }
            if (!string.IsNullOrWhiteSpace(search))
            {
                var s = search.Trim().ToLower();
                q = q.Where(v => v.VisitorName.ToLower().Contains(s) || v.IdNumber.ToLower().Contains(s)
                               || (v.Phone != null && v.Phone.Contains(s)));
            }
            var list = await q.OrderByDescending(v => v.TimeIn).Take(300).ToListAsync();

            var loggerIds = list.Select(v => v.GuardId).Where(x => !string.IsNullOrEmpty(x)).Distinct().ToList();
            var staff = await _context.Users.Where(u => u.OrganizationId == orgId && (u.Role == "Guard" || u.Role == "Supervisor"))
                .Select(u => new { u.Email, u.Username, u.Role }).ToListAsync();
            var loggedBy = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var id in loggerIds)
            {
                var u = staff.FirstOrDefault(x => string.Equals(x.Username, id, StringComparison.OrdinalIgnoreCase)
                    || string.Equals(x.Email, id, StringComparison.OrdinalIgnoreCase)
                    || (x.Email != null && x.Email.Split('@')[0].Equals(id, StringComparison.OrdinalIgnoreCase)));
                loggedBy[id] = u != null ? $"{id} ({u.Role})" : id;
            }

            var today = KenyaTime.Today();
            ViewBag.Sites = sites;
            ViewBag.SiteFilter = siteFilter;
            ViewBag.DateFilter = dateFilter ?? "";
            ViewBag.Search = search ?? "";
            ViewBag.LoggedBy = loggedBy;
            ViewBag.TodayCount = await baseQ.CountAsync(v => v.TimeIn >= today && v.TimeIn < today.AddDays(1));
            ViewBag.OnSiteCount = await baseQ.CountAsync(v => v.TimeOut == null && v.TimeIn >= today.AddDays(-1));
            ViewBag.ActiveTab = "Visitors";
            return View("Visitors", list);
        }

        // -----------------------------------------------------------------------
        //  STAFF DIRECTORY (visitor hosts; per org, admin-managed)
        // -----------------------------------------------------------------------

        public class StaffInput
        {
            public int Id { get; set; }
            public string? Name { get; set; }
            public string? Position { get; set; }
            public string? OfficeLocation { get; set; }
            public string? Email { get; set; }
            public string? Phone { get; set; }
            public int? SiteId { get; set; }
            /// <summary>Null = any/org-wide, 0 = "Standalone / no zone", otherwise a zone id.</summary>
            public int? ZoneId { get; set; }
            public bool IsActive { get; set; } = true;
        }

        private static string? Clean(string? s, int max) =>
            string.IsNullOrWhiteSpace(s) ? null : (s.Trim().Length > max ? s.Trim()[..max] : s.Trim());

        /// <summary>Validates and normalises staff input. Returns an error message or null.</summary>
        private async Task<string?> ValidateStaffAsync(StaffInput input)
        {
            input.Name = Clean(input.Name, 120);
            input.Position = Clean(input.Position, 100);
            input.OfficeLocation = Clean(input.OfficeLocation, 200);
            input.Email = Clean(input.Email, 256)?.ToLowerInvariant();
            input.Phone = Clean(input.Phone, 30);
            if (input.Name == null) return "Name is required.";
            if (input.Position == null) return "Position is required.";
            if (input.Email != null && !new System.ComponentModel.DataAnnotations.EmailAddressAttribute().IsValid(input.Email))
                return $"'{input.Email}' is not a valid email address.";
            if (input.Phone != null && !System.Text.RegularExpressions.Regex.IsMatch(input.Phone, @"^\+?[0-9 ()\-]{7,30}$"))
                return $"'{input.Phone}' is not a valid phone number.";
            var orgId = CurrentOrgId;
            Zone? zone = null;
            if (input.ZoneId > 0)
            {
                zone = await _context.Zones.FirstOrDefaultAsync(z => z.Id == input.ZoneId.Value && z.OrganizationId == orgId);
                if (zone == null) return "Selected zone does not belong to your company.";
            }
            if (input.SiteId.HasValue)
            {
                var site = await _context.Site.FirstOrDefaultAsync(s => s.Id == input.SiteId.Value && s.OrganizationId == orgId);
                if (site == null) return "Selected site does not belong to your company.";
                if (zone != null && site.ZoneId != zone.Id) return $"Site '{site.Name}' is not in zone '{zone.Name}'.";
                if (input.ZoneId == 0 && site.ZoneId != null) return $"Site '{site.Name}' belongs to a zone; it is not a standalone site.";
                input.ZoneId = site.ZoneId; // a site belongs to at most one zone
            }
            else if (input.ZoneId == 0) input.ZoneId = null; // standalone with no site = org-wide
            return null;
        }

        [HttpGet("Staff")]
        public async Task<IActionResult> Staff(string? search, int? siteFilter, int? zoneFilter, bool showInactive = false)
        {
            var orgId = CurrentOrgId;
            var q = _context.StaffMembers.Include(s => s.Site).ThenInclude(s => s!.Zone).Include(s => s.Zone).Where(s => s.OrganizationId == orgId);
            if (!showInactive) q = q.Where(s => s.IsActive);
            if (siteFilter.HasValue) q = q.Where(s => s.SiteId == siteFilter.Value || s.SiteId == null);
            if (zoneFilter == 0) q = q.Where(s => s.SiteId != null ? s.Site!.ZoneId == null : s.ZoneId == null);
            else if (zoneFilter > 0) q = q.Where(s => s.SiteId != null ? s.Site!.ZoneId == zoneFilter : s.ZoneId == zoneFilter);
            if (!string.IsNullOrWhiteSpace(search))
            {
                var t = search.Trim().ToLower();
                q = q.Where(s => s.Name.ToLower().Contains(t) || s.Position.ToLower().Contains(t)
                    || (s.OfficeLocation != null && s.OfficeLocation.ToLower().Contains(t)) || (s.Email != null && s.Email.ToLower().Contains(t)));
            }
            ViewBag.Sites = await _context.Site.Where(s => s.OrganizationId == orgId).OrderBy(s => s.Name).ToListAsync();
            ViewBag.Search = search ?? "";
            ViewBag.SiteFilter = siteFilter;
            ViewBag.ZoneFilter = zoneFilter;
            ViewBag.Zones = await _context.Zones.Where(z => z.OrganizationId == orgId).OrderBy(z => z.Name).ToListAsync();
            ViewBag.ShowInactive = showInactive;
            ViewBag.ActiveTab = "Staff";
            var list = await q.OrderBy(s => s.Name).ThenBy(s => s.Position).ToListAsync();
            return View("Staff", list);
        }

        [HttpPost("CreateStaff")]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> CreateStaff(StaffInput input)
        {
            var err = await ValidateStaffAsync(input);
            if (err != null) { TempData["Error"] = err; return RedirectToAction(nameof(Staff)); }
            var s = new StaffMember
            {
                OrganizationId = CurrentOrgId, SiteId = input.SiteId, ZoneId = input.ZoneId, Name = input.Name!, Position = input.Position!,
                OfficeLocation = input.OfficeLocation, Email = input.Email, Phone = input.Phone, IsActive = true,
                CreatedAt = DateTime.UtcNow, UpdatedBy = User.FindFirstValue(ClaimTypes.Name)
            };
            _context.StaffMembers.Add(s);
            await _context.SaveChangesAsync();
            await LogAuditAsync("Staff Directory", "Staff Added", $"Staff added: {s.Name} ({s.Position})");
            TempData["Success"] = $"Added {s.Name} ({s.Position}) to the staff directory.";
            return RedirectToAction(nameof(Staff));
        }

        [HttpPost("EditStaff")]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> EditStaff(StaffInput input)
        {
            var s = await _context.StaffMembers.FirstOrDefaultAsync(x => x.Id == input.Id);
            if (!_context.IsInCurrentTenant(s) || s!.OrganizationId != CurrentOrgId) { TempData["Error"] = "Staff member not found."; return RedirectToAction(nameof(Staff)); }
            var err = await ValidateStaffAsync(input);
            if (err != null) { TempData["Error"] = err; return RedirectToAction(nameof(Staff)); }
            s.Name = input.Name!; s.Position = input.Position!; s.OfficeLocation = input.OfficeLocation;
            s.Email = input.Email; s.Phone = input.Phone; s.SiteId = input.SiteId; s.ZoneId = input.ZoneId; s.IsActive = input.IsActive;
            s.UpdatedAt = DateTime.UtcNow; s.UpdatedBy = User.FindFirstValue(ClaimTypes.Name);
            await _context.SaveChangesAsync();
            await LogAuditAsync("Staff Directory", "Staff Updated", $"Staff updated: {s.Name} (ID {s.Id})");
            TempData["Success"] = $"Updated {s.Name}.";
            return RedirectToAction(nameof(Staff));
        }

        [HttpPost("ToggleStaffActive")]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> ToggleStaffActive(int id)
        {
            var s = await _context.StaffMembers.FirstOrDefaultAsync(x => x.Id == id);
            if (!_context.IsInCurrentTenant(s) || s!.OrganizationId != CurrentOrgId) { TempData["Error"] = "Staff member not found."; return RedirectToAction(nameof(Staff)); }
            s.IsActive = !s.IsActive; s.UpdatedAt = DateTime.UtcNow; s.UpdatedBy = User.FindFirstValue(ClaimTypes.Name);
            await _context.SaveChangesAsync();
            await LogAuditAsync("Staff Directory", s.IsActive ? "Staff Activated" : "Staff Deactivated", $"{s.Name} (ID {s.Id})");
            TempData["Success"] = $"{s.Name} is now {(s.IsActive ? "active" : "inactive")}.";
            return RedirectToAction(nameof(Staff), new { showInactive = true });
        }

        [HttpPost("DeleteStaff")]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> DeleteStaff(int id)
        {
            var s = await _context.StaffMembers.FirstOrDefaultAsync(x => x.Id == id);
            if (!_context.IsInCurrentTenant(s) || s!.OrganizationId != CurrentOrgId) { TempData["Error"] = "Staff member not found."; return RedirectToAction(nameof(Staff)); }
            // Visits keep their host snapshot (name/position/office); only the link is cleared.
            await _context.Visitors.IgnoreQueryFilters().Where(v => v.HostStaffId == id)
                .ExecuteUpdateAsync(u => u.SetProperty(v => v.HostStaffId, (int?)null));
            var name = s.Name;
            _context.StaffMembers.Remove(s);
            await _context.SaveChangesAsync();
            await LogAuditAsync("Staff Directory", "Staff Deleted", $"Staff deleted: {name} (ID {id})", "Warning");
            TempData["Success"] = $"Deleted {name}. Past visits keep the host details recorded at the time.";
            return RedirectToAction(nameof(Staff));
        }

        /// <summary>CSV import. Header row required: Name,Position,OfficeLocation,Email,Phone,Zone,Site (Zone/Site = names, optional).
        /// Rows matching an existing Name+Position are updated; others are added.</summary>
        [HttpPost("ImportStaffCsv")]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> ImportStaffCsv(IFormFile? file)
        {
            if (file == null || file.Length == 0) { TempData["Error"] = "Choose a CSV file to import."; return RedirectToAction(nameof(Staff)); }
            if (file.Length > 2 * 1024 * 1024) { TempData["Error"] = "CSV must be 2 MB or smaller."; return RedirectToAction(nameof(Staff)); }
            var orgId = CurrentOrgId;
            var sites = await _context.Site.Where(s => s.OrganizationId == orgId).ToListAsync();
            var zones = await _context.Zones.Where(z => z.OrganizationId == orgId).ToListAsync();
            var existing = await _context.StaffMembers.Where(s => s.OrganizationId == orgId).ToListAsync();
            var lines = new List<string>();
            using (var reader = new System.IO.StreamReader(file.OpenReadStream()))
            {
                string? line;
                while ((line = await reader.ReadLineAsync()) != null) if (!string.IsNullOrWhiteSpace(line)) lines.Add(line);
            }
            if (lines.Count < 2) { TempData["Error"] = "CSV has no data rows."; return RedirectToAction(nameof(Staff)); }
            if (lines.Count > 2001) { TempData["Error"] = "CSV is limited to 2,000 rows."; return RedirectToAction(nameof(Staff)); }
            var header = ParseCsvLine(lines[0]).Select(h => h.Trim().ToLowerInvariant().Replace(" ", "")).ToList();
            int Col(params string[] names) => header.FindIndex(h => names.Contains(h));
            int cName = Col("name", "fullname"), cPos = Col("position", "title"), cOff = Col("officelocation", "office", "location"),
                cMail = Col("email"), cPhone = Col("phone"), cSite = Col("site", "sitename"), cZone = Col("zone", "zonename");
            if (cName < 0 || cPos < 0) { TempData["Error"] = "CSV header must include Name and Position columns."; return RedirectToAction(nameof(Staff)); }
            int added = 0, updated = 0; var skipped = new List<string>();
            for (int i = 1; i < lines.Count; i++)
            {
                var c = ParseCsvLine(lines[i]);
                string? Get(int idx) => idx >= 0 && idx < c.Count ? c[idx] : null;
                var input = new StaffInput { Name = Get(cName), Position = Get(cPos), OfficeLocation = Get(cOff), Email = Get(cMail), Phone = Get(cPhone) };
                var zoneName = Get(cZone)?.Trim();
                if (!string.IsNullOrEmpty(zoneName))
                {
                    var z = zones.FirstOrDefault(x => string.Equals(x.Name, zoneName, StringComparison.OrdinalIgnoreCase));
                    if (z == null) { skipped.Add($"row {i + 1}: unknown zone '{zoneName}'"); continue; }
                    input.ZoneId = z.Id;
                }
                var siteName = Get(cSite)?.Trim();
                if (!string.IsNullOrEmpty(siteName))
                {
                    var site = sites.FirstOrDefault(s => string.Equals(s.Name, siteName, StringComparison.OrdinalIgnoreCase));
                    if (site == null) { skipped.Add($"row {i + 1}: unknown site '{siteName}'"); continue; }
                    input.SiteId = site.Id;
                }
                var err = await ValidateStaffAsync(input);
                if (err != null) { skipped.Add($"row {i + 1}: {err}"); continue; }
                var match = existing.FirstOrDefault(s => string.Equals(s.Name, input.Name, StringComparison.OrdinalIgnoreCase)
                    && string.Equals(s.Position, input.Position, StringComparison.OrdinalIgnoreCase));
                if (match != null)
                {
                    match.OfficeLocation = input.OfficeLocation ?? match.OfficeLocation; match.Email = input.Email ?? match.Email;
                    match.Phone = input.Phone ?? match.Phone; if (input.SiteId != null || input.ZoneId != null) { match.SiteId = input.SiteId; match.ZoneId = input.ZoneId; } match.IsActive = true;
                    match.UpdatedAt = DateTime.UtcNow; match.UpdatedBy = User.FindFirstValue(ClaimTypes.Name);
                    updated++;
                }
                else
                {
                    var s = new StaffMember { OrganizationId = orgId, SiteId = input.SiteId, ZoneId = input.ZoneId, Name = input.Name!, Position = input.Position!,
                        OfficeLocation = input.OfficeLocation, Email = input.Email, Phone = input.Phone, UpdatedBy = User.FindFirstValue(ClaimTypes.Name) };
                    _context.StaffMembers.Add(s); existing.Add(s); added++;
                }
            }
            await _context.SaveChangesAsync();
            await LogAuditAsync("Staff Directory", "Staff CSV Imported", $"Added {added}, updated {updated}, skipped {skipped.Count}");
            TempData["Success"] = $"Import done: {added} added, {updated} updated, {skipped.Count} skipped.";
            if (skipped.Count > 0) TempData["Error"] = "Skipped " + string.Join("; ", skipped.Take(10)) + (skipped.Count > 10 ? $" (+{skipped.Count - 10} more)" : "");
            return RedirectToAction(nameof(Staff));
        }

        /// <summary>Minimal CSV field splitter (handles quoted fields and doubled quotes).</summary>
        private static List<string> ParseCsvLine(string line)
        {
            var result = new List<string>(); var sb = new System.Text.StringBuilder(); bool quoted = false;
            for (int i = 0; i < line.Length; i++)
            {
                var ch = line[i];
                if (quoted)
                {
                    if (ch == '"') { if (i + 1 < line.Length && line[i + 1] == '"') { sb.Append('"'); i++; } else quoted = false; }
                    else sb.Append(ch);
                }
                else if (ch == '"') quoted = true;
                else if (ch == ',') { result.Add(sb.ToString()); sb.Clear(); }
                else sb.Append(ch);
            }
            result.Add(sb.ToString());
            return result;
        }

        // Admins no longer record or sign out visitors; those endpoints are disabled.
        [HttpPost("AddVisitor")]
        public IActionResult AddVisitor() => StatusCode(403);

        [HttpPost("SignOutVisitor")]
        public IActionResult SignOutVisitor() => StatusCode(403);

        // -----------------------------------------------------------------------
        //  NOTIFICATIONS (per org; raised automatically when a client or site is created)
        // -----------------------------------------------------------------------

        [HttpPost("Notifications/MarkRead")]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> MarkNotificationRead(int id, string? returnUrl = null)
        {
            var orgId = CurrentOrgId;
            var n = await _context.AdminNotifications.FirstOrDefaultAsync(x => x.Id == id && x.OrganizationId == orgId);
            if (n == null) return NotFound();
            if (n.ReadAt == null) { n.ReadAt = DateTime.UtcNow; n.ReadBy = User.Identity?.Name; await _context.SaveChangesAsync(); }
            if (IsAjax()) return Json(new { ok = true, unread = await UnreadNotificationCountAsync(orgId) });
            return !string.IsNullOrEmpty(returnUrl) && Url.IsLocalUrl(returnUrl) ? Redirect(returnUrl) : RedirectToAction(nameof(Dashboard));
        }

        [HttpPost("Notifications/MarkAllRead")]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> MarkAllNotificationsRead(string? returnUrl = null)
        {
            var orgId = CurrentOrgId;
            var now = DateTime.UtcNow; var me = User.Identity?.Name;
            await _context.AdminNotifications.Where(x => x.OrganizationId == orgId && x.ReadAt == null)
                .ExecuteUpdateAsync(s => s.SetProperty(x => x.ReadAt, now).SetProperty(x => x.ReadBy, me));
            if (IsAjax()) return Json(new { ok = true, unread = 0 });
            return !string.IsNullOrEmpty(returnUrl) && Url.IsLocalUrl(returnUrl) ? Redirect(returnUrl) : RedirectToAction(nameof(Dashboard));
        }

        private bool IsAjax() => Request.Headers["X-Requested-With"] == "XMLHttpRequest";
        private Task<int> UnreadNotificationCountAsync(int orgId) => _context.AdminNotifications.Where(Security_firm_project.Data.Security_firm_projectContext.AdminBellAllowed).CountAsync(x => x.OrganizationId == orgId && x.ReadAt == null);

        /// <summary>Open a notification: mark it read (own org only) and go to its link.</summary>
        [HttpGet("Notifications/Open/{id:int}")]
        public async Task<IActionResult> OpenNotification(int id)
        {
            var orgId = CurrentOrgId;
            var n = await _context.AdminNotifications.FirstOrDefaultAsync(x => x.Id == id && x.OrganizationId == orgId);
            if (n == null) return NotFound();
            if (n.ReadAt == null) { n.ReadAt = DateTime.UtcNow; n.ReadBy = User.Identity?.Name; await _context.SaveChangesAsync(); }
            return !string.IsNullOrEmpty(n.Link) && Url.IsLocalUrl(n.Link) ? Redirect(n.Link) : RedirectToAction(nameof(Dashboard));
        }
    }
}
