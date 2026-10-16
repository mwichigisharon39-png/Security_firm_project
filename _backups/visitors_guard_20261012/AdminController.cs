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
    [Authorize(Roles = "Admin")]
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

        // ── Live GPS beacon store (in-memory, per-guard) ──────────────────────
        public record LiveGpsEntry(double Lat, double Lng, DateTime UpdatedAt);
        public static readonly System.Collections.Concurrent.ConcurrentDictionary<string, LiveGpsEntry>
            LiveGpsStore = new(StringComparer.OrdinalIgnoreCase);

        public class GuardViewModel
        {
            public string Id { get; set; } = string.Empty;
            public string Username { get; set; } = string.Empty;
            public string PhoneNumber { get; set; } = string.Empty;
            public string Email { get; set; } = string.Empty;
            public string AssignedSite { get; set; } = string.Empty;
            public string Role { get; set; } = string.Empty;
            public string Region { get; set; } = string.Empty;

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

            // Effective coords — prefer live, fallback to check-in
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
            var openComplaints = await _context.ClientComplaints.Include(c => c.Site).CountAsync(c => c.Status == "Open" && c.Site != null && c.Site.OrganizationId == orgId);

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

            var allAudit = await GetUnifiedAuditLogsAsync();
            var recentAudit = allAudit.Take(8).ToList();

            var recentComplaints = await _context.ClientComplaints
                .Include(c => c.Site)
                .Where(c => c.Site == null || c.Site.OrganizationId == orgId)
                .OrderByDescending(c => c.CreatedAt)
                .Take(10)
                .ToListAsync();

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
                RecentActivity = recentAudit
            };

            { var vToday = DateTime.Today; ViewBag.VisitorsToday = await OrgVisitors(orgId).CountAsync(v => v.TimeIn >= vToday && v.TimeIn < vToday.AddDays(1)); }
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
                    Region = g.Region ?? ""
                };
            }

            foreach (var g in Security_firm_project.Services.AccountData.Guards.Values)
            {
                if (Security_firm_project.Controllers.AccountController.UserOrganizations.TryGetValue(g.Email, out var userOrgId) && userOrgId == orgId)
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
            ViewBag.AvailableSites = _context.Site.Where(s => s.OrganizationId == orgId).ToList();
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

        // POST: Admin/AddGuard
        [HttpPost("AddGuard")]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> AddGuard(string? username, string? phoneNumber, string? email, string? password, string? region, int? siteId)
        {
            var uName = (username ?? email?.Split('@')[0])?.Trim() ?? string.Empty;
            var phoneNorm = NormalizeGuardPhone(phoneNumber);
            var phone = phoneNorm ?? string.Empty;
            var mail = !string.IsNullOrWhiteSpace(email) ? email.Trim().ToLower() : (!string.IsNullOrWhiteSpace(uName) ? (uName.ToLower() + "@security.com") : string.Empty);
            var pwd = !string.IsNullOrWhiteSpace(password) ? password : (!string.IsNullOrWhiteSpace(phone) ? phone : "Guard@123");

            if (string.IsNullOrWhiteSpace(uName) || phoneNorm == null)
            {
                ModelState.AddModelError("", "Username and a valid phone number are required. Use digits (optional +); a leading letter O is corrected to 0.");
                ViewBag.AvailableSites = _context.Site.Where(s => s.OrganizationId == CurrentOrgId).ToList();
                return View();
            }

            var existing = await _context.Users.FirstOrDefaultAsync(u =>
                (u.Username != null && u.Username.ToLower() == uName.ToLower()) ||
                (!string.IsNullOrEmpty(mail) && u.Email.ToLower() == mail));

            if (existing != null)
            {
                ModelState.AddModelError("", "A user with this username or email already exists.");
                ViewBag.AvailableSites = _context.Site.Where(s => s.OrganizationId == CurrentOrgId).ToList();
                return View();
            }

            string assignedSite = string.Empty;
            if (siteId.HasValue)
            {
                var site = await _context.Site.FirstOrDefaultAsync(s => s.Id == siteId.Value);
                if (_context.IsInCurrentTenant(site)) assignedSite = site!.Name;
            }

            var newUser = new User
            {
                Username = uName,
                PhoneNumber = phone,
                Email = mail,
                PasswordHash = pwd,
                Role = "Guard",
                AssignedSite = assignedSite,
                Region = region ?? string.Empty,
                OrganizationId = CurrentOrgId
            };
            _context.Users.Add(newUser);
            await _context.SaveChangesAsync();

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
                Email = mail,
                AssignedSite = assignedSite,
                Region = region ?? string.Empty
            };

            TempData["Success"] = "Guard '" + uName + "' created successfully. Login: Username '" + uName + "' and Phone '" + phone + "'.";
            return RedirectToAction(nameof(Index));
        }


        // GET: Admin/AddSupervisor
        [HttpGet("AddSupervisor")]
        public IActionResult AddSupervisor()
        {
            var orgId = CurrentOrgId;
            ViewBag.AvailableSites = _context.Site.Where(s => s.OrganizationId == orgId).ToList();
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

            var newUser = new User
            {
                Email = email.Trim().ToLower(),
                PasswordHash = password,
                Role = "Supervisor",
                AssignedSite = assignedSite,
                Region = region ?? string.Empty,
                OrganizationId = CurrentOrgId
            };
            _context.Users.Add(newUser);
            await _context.SaveChangesAsync();

            AccountController.Users[email.Trim().ToLower()] = (password, "Supervisor", assignedSite, region ?? string.Empty);
            AccountController.UserOrganizations[email.Trim().ToLower()] = CurrentOrgId;

            return RedirectToAction(nameof(Supervisors));
        }


        [HttpGet("Supervisors")]
        public async Task<IActionResult> Supervisors()
        {
            var orgId = CurrentOrgId; var sites = await _context.Site.Where(s => s.OrganizationId == orgId).ToListAsync();
            ViewBag.AvailableSites = sites;

            // Load company supervisors from DB (same tenant scoping as Guards Index).
            var supervisorMap = new Dictionary<string, GuardViewModel>(StringComparer.OrdinalIgnoreCase);
            var dbSupervisors = await _context.Users
                .Where(u => u.Role == "Supervisor" && u.OrganizationId == orgId)
                .ToListAsync();
            foreach (var s in dbSupervisors)
            {
                var id = !string.IsNullOrEmpty(s.Email) ? s.Email : (s.Username ?? $"supervisor-{s.Id}");
                supervisorMap[id] = new GuardViewModel
                {
                    Id = id,
                    Username = s.Username ?? "",
                    PhoneNumber = s.PhoneNumber ?? "",
                    Email = s.Email ?? "",
                    AssignedSite = s.AssignedSite ?? "",
                    Role = s.Role,
                    Region = s.Region ?? ""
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
                    Region = u.Value.Region
                };
            }
            var supervisors = supervisorMap.Values.OrderBy(g => g.Id).ToList();

            ViewBag.ActiveTab = "Supervisors";
            ViewBag.CurrentOrgId = orgId;
            return View(supervisors);
        }

        [HttpPost("AssignSite")]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> AssignSite(string guardId, int siteId, string? returnUrl = null)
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

            // Persist assignment
            user.AssignedSite = site!.Name;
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

        // ???????????????????????????????????????????????????????????????????????
        //  SITES TAB
        // ???????????????????????????????????????????????????????????????????????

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

        [HttpGet("Sites")]
        public async Task<IActionResult> Sites()
        {
            var orgId = CurrentOrgId; var sites = await _context.Site.Include(s => s.Organization).Where(s => s.OrganizationId == orgId).ToListAsync();
            ViewBag.ActiveTab = "Sites";
            return View(sites);
        }

        [HttpPost("AddSite")]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> AddSite(string name, string address, double latitude, double longitude, double geofenceRadius, double bufferMargin)
        {
            if (!string.IsNullOrWhiteSpace(name))
            {
                var site = new Site
                {
                    Name = name.Trim(),
                    Address = address?.Trim() ?? "",
                    Latitude = latitude,
                    Longitude = longitude,
                    GeofenceRadiusMeters = geofenceRadius <= 0 ? 100 : geofenceRadius,
                    GeofenceBufferMeters = bufferMargin < 0 ? 0 : bufferMargin,
                    ClientUserId = 0, OrganizationId = CurrentOrgId
                };
                _context.Site.Add(site);
                await _context.SaveChangesAsync();
                await LogAuditAsync("Site", "Site Created", $"New site created: {site.Name} ({site.Address}) ? base {site.GeofenceRadiusMeters} m, buffer +{site.GeofenceBufferMeters} m");
            }
            return RedirectToAction(nameof(Sites));
        }

        [HttpPost("EditSite")]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> EditSite(int siteId, string name, string address, double latitude, double longitude, double geofenceRadius, double bufferMargin, int clientUserId)
        {
            var site = await _context.Site.FirstOrDefaultAsync(s => s.Id == siteId);
            if (!_context.IsInCurrentTenant(site))
            {
                TempData["Error"] = "That site does not belong to your company.";
                return RedirectToAction(nameof(Sites));
            }

            site!.Name = (name ?? site.Name).Trim();
            site.Address = address?.Trim() ?? site.Address;
            site.Latitude = latitude;
            site.Longitude = longitude;
            site.GeofenceRadiusMeters = geofenceRadius <= 0 ? site.GeofenceRadiusMeters : geofenceRadius;
            site.GeofenceBufferMeters = bufferMargin < 0 ? 0 : bufferMargin;
            site.ClientUserId = clientUserId;

            await _context.SaveChangesAsync();
            await LogAuditAsync("Site", "Site Updated", $"Site updated: {site.Name} — base {site.GeofenceRadiusMeters} m, buffer +{site.GeofenceBufferMeters} m");
            TempData["Success"] = $"Updated site '{site.Name}' (buffer {site.GeofenceBufferMeters} m).";
            return RedirectToAction(nameof(Sites));
        }

        [HttpPost("DeleteSite")]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> DeleteSite(int siteId)
        {
            var site = await _context.Site.FirstOrDefaultAsync(s => s.Id == siteId);
            if (!_context.IsInCurrentTenant(site))
            {
                TempData["Error"] = "That site does not belong to your company.";
                return RedirectToAction(nameof(Sites));
            }

            var siteName = site!.Name;

            // A site referenced by attendance history can't be removed — the FK rejects the
            // delete and it surfaces as a crash page. Tell the admin why instead.
            if (await _context.Attendance.AnyAsync(a => a.SiteId == siteId))
            {
                TempData["Error"] = $"'{siteName}' has attendance records and can't be deleted.";
                return RedirectToAction(nameof(Sites));
            }

            _context.Site.Remove(site);
            try
            {
                await _context.SaveChangesAsync();
            }
            catch (DbUpdateException)
            {
                // Some other dependent record (incidents, visits, complaints) still references it.
                TempData["Error"] = $"'{siteName}' is referenced by other records and can't be deleted.";
                return RedirectToAction(nameof(Sites));
            }

            await LogAuditAsync("Site", "Site Deleted", $"Site deleted: {siteName} (ID {siteId})", "Warning");
            TempData["Success"] = $"Deleted site '{siteName}'.";
            return RedirectToAction(nameof(Sites));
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

            // ── Guard check-ins ────────────────────────────────────────────────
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

            // ── Supervisor visits (attendance) ─────────────────────────────────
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
                var orgId = CurrentOrgId; var orgAdmins = Security_firm_project.Controllers.AccountController.UserOrganizations.Where(kvp => kvp.Value == orgId).Select(kvp => kvp.Key.ToLower()).ToList(); pending = await _context.ClientInvitations.Where(i => !i.IsUsed && i.ExpiresAt > DateTime.UtcNow && orgAdmins.Contains(i.SentByEmail.ToLower())).OrderByDescending(i => i.CreatedAt).ToListAsync();
            }
            catch { }

            ViewBag.ActiveTab = "AddClient";
            ViewBag.PendingInvitations = pending;
            ViewBag.EmailConfigured = _emailSender.IsConfigured;
            ViewBag.AvailableSites = await _context.Site.Where(s => s.OrganizationId == CurrentOrgId).ToListAsync();
            return View();
        }

        [HttpPost("AddClientManually")]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> AddClientManually(string clientEmail, string password, string assignedSite)
        {
            if (!string.IsNullOrWhiteSpace(clientEmail) && !string.IsNullOrWhiteSpace(password))
            {
                var email = clientEmail.Trim().ToLower();
                if (!Security_firm_project.Controllers.AccountController.Users.ContainsKey(email))
                {
                    // Persist user to DB
                    var hasher = new Microsoft.AspNetCore.Identity.PasswordHasher<User>();
                    var user = new User
                    {
                        Email = email,
                        PasswordHash = hasher.HashPassword(null!, password),
                        Role = "Client",
                        AssignedSite = assignedSite ?? string.Empty,
                        OrganizationId = CurrentOrgId
                    };
                    _context.Users.Add(user);
                    await _context.SaveChangesAsync();

                    // Update in?memory static dictionaries
                    Security_firm_project.Controllers.AccountController.Users[email] = (password, "Client", assignedSite ?? "", "");
                    Security_firm_project.Controllers.AccountController.UserOrganizations[email] = CurrentOrgId;

                    await LogAuditAsync("Client", "Client Created Manually", $"Client account {email} created manually by admin");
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

            if (!string.IsNullOrWhiteSpace(newPassword) && newPassword.Length < 6)
            {
                TempData["ResetGuardError"] = "New password must be at least 6 characters long.";
                return RedirectToAction(nameof(AddGuard));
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
                TempData["ResetGuardError"] = "Nothing to update — enter a new username, phone number or password.";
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
        public async Task<IActionResult> AddClient(string clientEmail)
        {
            if (string.IsNullOrWhiteSpace(clientEmail))
            {
                ModelState.AddModelError("", "Client e-mail is required.");
                ViewBag.ActiveTab = "AddClient";
                ViewBag.PendingInvitations = new List<ClientInvitation>();
                ViewBag.EmailConfigured = _emailSender.IsConfigured;
                return View();
            }

            var token = Convert.ToBase64String(Guid.NewGuid().ToByteArray())
                              .Replace("+", "-").Replace("/", "_").Replace("=", "");

            var senderEmail = User.FindFirstValue(ClaimTypes.Name) ?? User.Identity?.Name ?? "admin@security.com";

            var link = Url.Action("Register", "Client",
                new { token = token }, Request.Scheme)!;

            var invitation = new ClientInvitation
            {
                Token        = token,
                InvitedEmail = clientEmail.Trim().ToLower(),
                SentByEmail  = senderEmail,
                CreatedAt    = DateTime.UtcNow,
                ExpiresAt    = DateTime.UtcNow.AddDays(7),
                IsUsed       = false
            };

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

            // Deliver the invite by e-mail when SMTP/pickup is configured; otherwise fall back to
            // showing the link to the admin so they can share it manually. A send failure must not
            // discard the already-saved invitation, so it is handled separately.
            var emailed = false;
            string? emailError = null;
            if (_emailSender.IsConfigured)
            {
                try
                {
                    var body =
                        "<div style=\"font-family:Arial,Helvetica,sans-serif;max-width:520px;color:#222\">" +
                        "<h2 style=\"margin:0 0 16px\">You're invited</h2>" +
                        "<p>Hello,</p>" +
                        "<p>You have been invited to register as a client. Click the button below to set up your account:</p>" +
                        "<p style=\"margin:28px 0\">" +
                        $"<a href=\"{link}\" style=\"background:#0d6efd;color:#ffffff;padding:12px 28px;border-radius:6px;text-decoration:none;display:inline-block\">Complete your registration</a>" +
                        "</p>" +
                        $"<p style=\"color:#666;font-size:13px\">This link expires on <strong>{invitation.ExpiresAt:dd MMM yyyy}</strong> and can only be used once. " +
                        "If you were not expecting this invitation, you can safely ignore this e-mail.</p>" +
                        "<p style=\"color:#666;font-size:13px\">If the button does not work, copy and paste this link into your browser:<br/>" +
                        $"<a href=\"{link}\">{link}</a></p>" +
                        "</div>";
                    await _emailSender.SendAsync(invitation.InvitedEmail, "Your registration invitation", body);
                    emailed = true;
                }
                catch (Exception ex)
                {
                    emailError = ex.Message;
                    _logger.LogWarning(ex, "Failed to email client invitation to {Recipient}", invitation.InvitedEmail);
                }
            }

            await LogAuditAsync(
                "Client",
                emailed ? "Client Invitation Emailed" : "Client Registration Link Generated",
                emailed
                    ? $"Invitation emailed to {invitation.InvitedEmail} by {senderEmail}"
                    : $"Registration link generated for {invitation.InvitedEmail} by {senderEmail} (email not sent){(emailError is null ? string.Empty : ": " + emailError)}",
                emailError is null ? "Success" : "Warning");

            TempData["InviteLink"]       = link;
            TempData["InviteEmail"]      = clientEmail.Trim();
            TempData["InviteEmailed"]    = emailed;
            TempData["InviteEmailError"] = emailError;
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
                        Status = a.IsWithinGeofence ? "Success" : "Warning"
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
                        Status = (inc.Priority == "Critical" || inc.Priority == "High") ? "Warning" : "Success"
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
                        Status = v.IsSiteSatisfactory ? "Success" : "Warning"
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
                        Status = c.Status == "Resolved" ? "Success" : "Warning"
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
                        Status = "Success"
                    });
                }
            }
            catch { }

            return list.OrderByDescending(x => x.Timestamp).ToList();
        }

        // ── Helper: Aggregate security authentication logs ─────────────────────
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
            var orgId = CurrentOrgId;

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

            if (!string.IsNullOrWhiteSpace(statusFilter))
                query = query.Where(d => d.Status == statusFilter);

            if (!string.IsNullOrWhiteSpace(dateFrom) && DateTime.TryParse(dateFrom, out var from))
                query = query.Where(d => d.Timestamp >= from);

            if (!string.IsNullOrWhiteSpace(dateTo) && DateTime.TryParse(dateTo, out var to))
                query = query.Where(d => d.Timestamp < to.AddDays(1));

            var entries = await query
                .OrderByDescending(d => d.Timestamp)
                .Take(200)
                .ToListAsync();

            // Stats for summary cards
            var allOrgEntries = _context.DigitalOB.Include(d => d.Site).Where(d => d.Site != null && d.Site.OrganizationId == orgId);
            ViewBag.TotalEntries = await allOrgEntries.CountAsync();
            ViewBag.CriticalCount = await allOrgEntries.CountAsync(d => d.Priority == "Critical");
            ViewBag.HighCount = await allOrgEntries.CountAsync(d => d.Priority == "High");
            ViewBag.TodayCount = await allOrgEntries.CountAsync(d => d.Timestamp >= DateTime.UtcNow.Date);

            // Org-scoped staff for the assign dropdowns (mirrors the supervisor/guard OB page)
            var staff = await _context.Users
                .Where(u => u.Email != null && u.OrganizationId == orgId)
                .Select(u => new { u.Email, u.Role })
                .ToListAsync();
            ViewBag.SupervisorOptions = staff.Where(u => u.Role == "Supervisor").Select(u => u.Email!).Distinct().ToList();
            ViewBag.AdminOptions = staff.Where(u => u.Role == "Admin").Select(u => u.Email!).Distinct().ToList();

            ViewBag.ActiveTab = "DigitalOB";
            ViewBag.Sites = await _context.Site.Where(s => s.OrganizationId == orgId).ToListAsync();
            ViewBag.GuardFilter = guardFilter ?? "";
            ViewBag.SiteFilter = siteFilter;
            ViewBag.PriorityFilter = priorityFilter ?? "";
            ViewBag.CategoryFilter = categoryFilter ?? "";
            ViewBag.TypeFilter = typeFilter ?? "";
            ViewBag.StatusFilter = statusFilter ?? "";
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
        public async Task<IActionResult> AssignOB(int id, string? assignedSupervisor, string? assignedAdmin)
        {
            var entry = await FindOrgObEntryAsync(id);
            if (entry == null) return NotFound();

            entry.AssignedSupervisor = string.IsNullOrWhiteSpace(assignedSupervisor) ? null : assignedSupervisor.Trim();
            entry.AssignedAdmin = string.IsNullOrWhiteSpace(assignedAdmin) ? null : assignedAdmin.Trim();
            entry.Status = (entry.AssignedSupervisor != null || entry.AssignedAdmin != null) ? "Assigned" : "Open";
            await _context.SaveChangesAsync();

            TempData["OBStatus"] = entry.Status == "Assigned"
                ? $"Incident #{id} assigned."
                : $"Assignment cleared for #{id} (status back to Open).";
            return RedirectToAction("DigitalOB");
        }

        [HttpPost("ResolveOB")]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> ResolveOB(int id, string? resolutionNotes)
        {
            var entry = await FindOrgObEntryAsync(id);
            if (entry == null) return NotFound();

            entry.ResolutionNotes = string.IsNullOrWhiteSpace(resolutionNotes) ? null : resolutionNotes.Trim();
            entry.ResolvedAt = DateTime.UtcNow;
            entry.Status = "Resolved";
            await _context.SaveChangesAsync();

            TempData["OBStatus"] = $"Incident #{id} marked resolved.";
            return RedirectToAction("DigitalOB");
        }

        [HttpPost("ReopenOB")]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> ReopenOB(int id)
        {
            var entry = await FindOrgObEntryAsync(id);
            if (entry == null) return NotFound();

            entry.Status = (entry.AssignedSupervisor != null || entry.AssignedAdmin != null) ? "Assigned" : "Open";
            entry.ResolvedAt = null;
            entry.ResolutionNotes = null;
            await _context.SaveChangesAsync();

            TempData["OBStatus"] = $"Incident #{id} reopened.";
            return RedirectToAction("DigitalOB");
        }
        // ────────────────────────────────────────────────────────────────
        //  LIVE GPS BEACON  — called by the guard's browser every 30 s
        // ────────────────────────────────────────────────────────────────

        /// <summary>
        /// Guard browser posts {lat, lng} every 30 s.
        /// Stored in memory — no DB write, no migration.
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
        //  VISITORS TAB  (shares the Visitors table with the guard Visitors page)
        // -----------------------------------------------------------------------

        public class AdminVisitorInput
        {
            [System.ComponentModel.DataAnnotations.Required(ErrorMessage = "Full name is required.")]
            [System.ComponentModel.DataAnnotations.StringLength(120, MinimumLength = 2, ErrorMessage = "Full name must be 2-120 characters.")]
            public string VisitorName { get; set; } = string.Empty;

            [System.ComponentModel.DataAnnotations.Required(ErrorMessage = "ID / passport number is required.")]
            [System.ComponentModel.DataAnnotations.StringLength(60, MinimumLength = 3, ErrorMessage = "ID / passport number must be 3-60 characters.")]
            public string IdNumber { get; set; } = string.Empty;

            [System.ComponentModel.DataAnnotations.Required(ErrorMessage = "Phone is required.")]
            [System.ComponentModel.DataAnnotations.StringLength(30, ErrorMessage = "Phone must be at most 30 characters.")]
            [System.ComponentModel.DataAnnotations.RegularExpression(@"^\+?[0-9 ()\-]{7,30}$", ErrorMessage = "Enter a valid phone number.")]
            public string Phone { get; set; } = string.Empty;

            [System.ComponentModel.DataAnnotations.StringLength(120, ErrorMessage = "Company must be at most 120 characters.")]
            public string? Company { get; set; }

            [System.ComponentModel.DataAnnotations.Required(ErrorMessage = "Purpose of visit is required.")]
            [System.ComponentModel.DataAnnotations.StringLength(300, ErrorMessage = "Purpose must be at most 300 characters.")]
            public string Purpose { get; set; } = string.Empty;

            [System.ComponentModel.DataAnnotations.Required(ErrorMessage = "Host / person visited is required.")]
            [System.ComponentModel.DataAnnotations.StringLength(120, ErrorMessage = "Host must be at most 120 characters.")]
            public string HostName { get; set; } = string.Empty;

            [System.ComponentModel.DataAnnotations.Required(ErrorMessage = "Site is required.")]
            [System.ComponentModel.DataAnnotations.Range(1, int.MaxValue, ErrorMessage = "Select a site.")]
            public int? SiteId { get; set; }

            [System.ComponentModel.DataAnnotations.StringLength(20, ErrorMessage = "Vehicle reg must be at most 20 characters.")]
            public string? VehicleReg { get; set; }

            public DateTime? TimeIn { get; set; }

            [System.ComponentModel.DataAnnotations.StringLength(500, ErrorMessage = "Notes must be at most 500 characters.")]
            public string? Notes { get; set; }
        }

        private IQueryable<Visitor> OrgVisitors(int orgId) =>
            _context.Visitors.Include(v => v.Site).Where(v => v.Site != null && v.Site.OrganizationId == orgId);

        private async Task<IActionResult> VisitorsPage(AdminVisitorInput? input, int? siteFilter, string? dateFilter, string? search)
        {
            var orgId = CurrentOrgId;
            var sites = await _context.Site.Where(s => s.OrganizationId == orgId).OrderBy(s => s.Name).ToListAsync();
            var q = OrgVisitors(orgId);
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

            // Show who logged each record (guard username / admin email).
            var loggerIds = list.Select(v => v.GuardId).Where(x => !string.IsNullOrEmpty(x)).Distinct().ToList();
            var loggers = await _context.Users.Where(u => loggerIds.Contains(u.Email) || loggerIds.Contains(u.Username))
                .Select(u => new { u.Email, u.Username, u.Role }).ToListAsync();
            var loggedBy = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var id in loggerIds)
            {
                var u = loggers.FirstOrDefault(x => string.Equals(x.Email, id, StringComparison.OrdinalIgnoreCase) || string.Equals(x.Username, id, StringComparison.OrdinalIgnoreCase));
                loggedBy[id] = u != null ? $"{id} ({u.Role})" : id;
            }

            var today = DateTime.Today;
            ViewBag.Sites = sites;
            ViewBag.SiteFilter = siteFilter;
            ViewBag.DateFilter = dateFilter ?? "";
            ViewBag.Search = search ?? "";
            ViewBag.LoggedBy = loggedBy;
            ViewBag.TodayCount = await OrgVisitors(orgId).CountAsync(v => v.TimeIn >= today && v.TimeIn < today.AddDays(1));
            ViewBag.OnSiteCount = await OrgVisitors(orgId).CountAsync(v => v.TimeOut == null && v.TimeIn >= today.AddDays(-1));
            ViewBag.Input = input ?? new AdminVisitorInput { TimeIn = new DateTime(DateTime.Now.Year, DateTime.Now.Month, DateTime.Now.Day, DateTime.Now.Hour, DateTime.Now.Minute, 0) };
            ViewBag.ActiveTab = "Visitors";
            return View("Visitors", list);
        }

        [HttpGet("Visitors")]
        public Task<IActionResult> Visitors(int? siteFilter, string? dateFilter, string? search)
            => VisitorsPage(null, siteFilter, dateFilter, search);

        [HttpPost("AddVisitor")]
        [ValidateAntiForgeryToken]
        [RequestSizeLimit(6 * 1024 * 1024)]
        public async Task<IActionResult> AddVisitor(AdminVisitorInput input, IFormFile? photo)
        {
            var orgId = CurrentOrgId;
            if (input.SiteId.HasValue && !await _context.Site.AnyAsync(s => s.Id == input.SiteId.Value && s.OrganizationId == orgId))
                ModelState.AddModelError(nameof(input.SiteId), "Select one of your organisation's sites.");

            var timeIn = input.TimeIn ?? DateTime.Now;
            if (timeIn > DateTime.Now.AddMinutes(5))
                ModelState.AddModelError(nameof(input.TimeIn), "Time in cannot be in the future.");
            if (timeIn < DateTime.Now.AddDays(-7))
                ModelState.AddModelError(nameof(input.TimeIn), "Time in cannot be more than 7 days ago.");

            string? ext = null;
            if (photo != null && photo.Length > 0)
            {
                ext = Path.GetExtension(photo.FileName).ToLowerInvariant();
                if (ext != ".jpg" && ext != ".jpeg" && ext != ".png" && ext != ".webp")
                    ModelState.AddModelError("photo", "Photo must be a JPG, PNG or WEBP image.");
                if (photo.Length > 5 * 1024 * 1024)
                    ModelState.AddModelError("photo", "Photo must be 5 MB or smaller.");
            }

            if (!ModelState.IsValid)
            {
                TempData["VisitorError"] = "Please fix the highlighted fields.";
                Response.StatusCode = 400;
                return await VisitorsPage(input, null, null, null);
            }

            string? photoPath = null;
            if (photo != null && photo.Length > 0 && ext != null)
            {
                var storage = HttpContext.RequestServices.GetRequiredService<IUploadStorage>();
                var dir = storage.GetSubdirectory("visitors");
                var name = $"visitor_{DateTime.Now:yyyyMMddHHmmss}_{Guid.NewGuid():N}{ext}";
                await using (var fs = System.IO.File.Create(Path.Combine(dir, name)))
                    await photo.CopyToAsync(fs);
                photoPath = "/uploads/visitors/" + name;
            }

            var v = new Visitor
            {
                GuardId = User.Identity?.Name ?? string.Empty,
                SiteId = input.SiteId!.Value,
                VisitorName = input.VisitorName.Trim(),
                IdNumber = input.IdNumber.Trim(),
                Phone = input.Phone.Trim(),
                Company = string.IsNullOrWhiteSpace(input.Company) ? null : input.Company.Trim(),
                Purpose = input.Purpose.Trim(),
                HostName = input.HostName.Trim(),
                VehicleReg = string.IsNullOrWhiteSpace(input.VehicleReg) ? null : input.VehicleReg.Trim().ToUpperInvariant(),
                Notes = string.IsNullOrWhiteSpace(input.Notes) ? null : input.Notes.Trim(),
                TimeIn = timeIn,
                PhotoPath = photoPath,
                LoggedAt = DateTime.UtcNow
            };
            _context.Visitors.Add(v);
            await _context.SaveChangesAsync();
            TempData["VisitorStatus"] = $"Visitor {v.VisitorName} recorded.";
            return RedirectToAction(nameof(Visitors));
        }

        [HttpPost("SignOutVisitor")]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> SignOutVisitor(int id, string? timeOut)
        {
            var orgId = CurrentOrgId;
            var v = await OrgVisitors(orgId).FirstOrDefaultAsync(x => x.Id == id);
            if (v == null) { TempData["VisitorError"] = "Visitor record not found."; return RedirectToAction(nameof(Visitors)); }
            if (v.TimeOut.HasValue) { TempData["VisitorError"] = $"{v.VisitorName} is already signed out ({v.TimeOut:dd MMM HH:mm})."; return RedirectToAction(nameof(Visitors)); }

            var outAt = DateTime.Now;
            if (!string.IsNullOrWhiteSpace(timeOut))
            {
                if (!DateTime.TryParse(timeOut, out outAt)) { TempData["VisitorError"] = "Invalid time out."; return RedirectToAction(nameof(Visitors)); }
            }
            if (outAt > DateTime.Now.AddMinutes(1)) { TempData["VisitorError"] = "Time out cannot be in the future."; return RedirectToAction(nameof(Visitors)); }
            if (outAt < v.TimeIn) { TempData["VisitorError"] = $"Time out cannot be before time in ({v.TimeIn:dd MMM HH:mm})."; return RedirectToAction(nameof(Visitors)); }

            v.TimeOut = outAt;
            v.SignedOutBy = User.Identity?.Name;
            await _context.SaveChangesAsync();
            TempData["VisitorStatus"] = $"{v.VisitorName} signed out at {outAt:HH:mm}.";
            return RedirectToAction(nameof(Visitors));
        }
    }
}