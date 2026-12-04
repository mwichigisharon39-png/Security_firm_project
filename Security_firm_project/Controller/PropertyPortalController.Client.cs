using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Security_firm_project.Models;
using Security_firm_project.Pages.Admin;
using Security_firm_project.Services;

namespace Security_firm_project.Controllers
{
    // ---- NAN-40: the simple client (property owner) portal -------------------------------
    // Dashboard, Digital OB (complaints + incidents), Guards, Reports, Contact. Every query is limited to ClientCtx.Ids:
    // the properties this client owns. A property address, property id or complaint id outside that set is a 404.

    public class ClientDashVm
    {
        public ClientCtx C { get; set; } = null!;
        public int Assigned { get; set; }
        public int CheckedInToday { get; set; }
        public int OnSiteNow { get; set; }
        public int Required { get; set; }
        public bool DayShift { get; set; }
        public int IncidentsOpen { get; set; }
        public int Incidents30 { get; set; }
        public List<DigitalOB> RecentIncidents { get; set; } = new();
        public int ComplaintsOpen { get; set; }
        public List<ClientComplaints> RecentComplaints { get; set; } = new();
        public List<ClientPropRow> Rows { get; set; } = new();
        public string? Success { get; set; }
    }

    public class ClientPropRow
    {
        public Property Property { get; set; } = null!;
        public int Assigned { get; set; }
        public int CheckedIn { get; set; }
        public int OnSite { get; set; }
        public int IncidentsOpen { get; set; }
        public int ComplaintsOpen { get; set; }
        public int Required { get; set; }
        public string LastPatrol { get; set; } = "None yet";
        public bool LastPatrolWarn { get; set; }
        public string Color { get; set; } = "";
    }

    public class ClientObVm
    {
        public ClientCtx C { get; set; } = null!;
        public string Tab { get; set; } = "complaints";
        public int? PropertyId { get; set; }
        public string Status { get; set; } = "";
        public DateTime From { get; set; }
        public DateTime To { get; set; }
        public List<ClientComplaints> Complaints { get; set; } = new();
        public ClientComplaints? Open { get; set; }
        public List<ClientTimelineItem> Timeline { get; set; } = new();
        public List<DigitalOB> Incidents { get; set; } = new();
        public int ComplaintsOpen { get; set; }
        public string Company { get; set; } = "";
        public string? Success { get; set; }
        public string? Error { get; set; }
    }

    public class ClientGuardRow
    {
        public string Name { get; set; } = "";
        public string WorkId { get; set; } = "";
        public string Post { get; set; } = "";
        public string Property { get; set; } = "";
        public string Shift { get; set; } = "";
        public string Window { get; set; } = "";
        /// <summary>Where the shift comes from when it is not on today's roster, e.g. "last rostered 24 Nov".</summary>
        public string ShiftNote { get; set; } = "";
        public string Status { get; set; } = "";
        public string Tone { get; set; } = "x";
        public int Order { get; set; }
        /// <summary>Guard photos: user id for "Compare photos", and whether a registered photo is on file.</summary>
        public int UserId { get; set; }
        public bool HasPhoto { get; set; }
    }

    public class ClientGuardsVm
    {
        public ClientCtx C { get; set; } = null!;
        public List<ClientGuardRow> Rows { get; set; } = new();
        public List<string> Shifts { get; set; } = new();
        public string ShiftFilter { get; set; } = "";
        public int OnSite { get; set; }
        public int NotYetIn { get; set; }
        public int Required { get; set; }
        public bool DayShift { get; set; }
        public bool RosterToday { get; set; }
        /// <summary>Guard photos: past days of check-in photos the company lets the client see (0 = today only).</summary>
        public int HistoryDays { get; set; }
        /// <summary>Reopen the Compare photos pop-up for this guard/day after a report.</summary>
        public int? CompareUserId { get; set; }
        public string? CompareDate { get; set; }
        public string? Success { get; set; }
        public string? Error { get; set; }
    }

    public class ClientReportsVm
    {
        public ClientCtx C { get; set; } = null!;
        public string Report { get; set; } = "attendance";
        public int? PropertyId { get; set; }
        public DateTime From { get; set; }
        public DateTime To { get; set; }
        public OpsReportRunner.Result? Result { get; set; }
        public bool Ran { get; set; }
        public string Qs { get; set; } = "";
    }

    public class ClientContactVm
    {
        public ClientCtx C { get; set; } = null!;
        public Organization? Org { get; set; }
        /// <summary>One row per property and supervisor (several rows for a property with several supervisors).</summary>
        public List<(Property Property, User? Supervisor)> Supervisors { get; set; } = new();
    }

    public partial class PropertyPortalController
    {
        private async Task<(Session? S, ClientCtx? C, IActionResult? Fail)> ClientAsync(string slug, string? view, string page, string nav)
        {
            var (s, fail) = await SessionAsync(slug);
            if (s == null) return (null, null, fail);
            if (s.Role != PropertyPortal.RoleClient) return (null, null, NotAvailable());
            var c = await ClientPortal.ResolveAsync(_db, s.Property, s.User, view);
            if (c == null) return (null, null, NotAvailable());
            Brand(c.Current);
            ViewData["PortalNav"] = nav;
            ViewData["Cli"] = c;
            ViewData["CliPage"] = page;
            ViewData["CliQs"] = c.Qs;
            return (s, c, null);
        }

        private static string ClientUrl(ClientCtx c, string page, string? extra = null)
        {
            var qs = c.Qs;
            if (!string.IsNullOrEmpty(extra)) qs = string.IsNullOrEmpty(qs) ? "?" + extra : qs + "&" + extra;
            return c.Base + "/" + page + qs;
        }

        // ---- dashboard -----------------------------------------------------------------

        private async Task<IActionResult> ClientDashboardAsync(string slug, string? view)
        {
            var (s, c, fail) = await ClientAsync(slug, view, "dashboard", "dashboard");
            if (c == null) return fail!;
            var ids = c.Ids;
            var orgId = c.Current.OrganizationId;
            var fromUtc = OpsSupport.TodayUtcStartEat();
            var toUtc = OpsSupport.TodayUtcEndEat();
            var since = DateTime.UtcNow.AddDays(-30);

            var guards = await _db.Users.AsNoTracking()
                .Where(u => u.Role == "Guard" && u.OrganizationId == orgId && !u.IsDisabled && u.AssignedPropertyId != null && ids.Contains(u.AssignedPropertyId.Value))
                .Select(u => new { u.Id, u.AssignedPropertyId }).ToListAsync();
            var today = await _db.Attendance.AsNoTracking()
                .Where(a => a.PropertyId != null && ids.Contains(a.PropertyId.Value) && a.Timestamp >= fromUtc && a.Timestamp < toUtc)
                .Select(a => new { a.GuardId, a.PropertyId }).ToListAsync();
            var open = await _db.Attendance.AsNoTracking()
                .Where(a => a.PropertyId != null && ids.Contains(a.PropertyId.Value) && a.CheckOutTimestamp == null && a.Timestamp >= OnDuty.HardCutUtc() && (a.ExtendedUntilUtc ?? a.PlannedEndUtc ?? a.Timestamp.AddHours(OnDuty.FallbackShiftHours)) >= OnDuty.GraceCutUtc())
                .Select(a => new { a.GuardId, a.PropertyId }).ToListAsync();
            var inc = await ClientPortal.ClientIncidents(_db.DigitalOB.AsNoTracking()
                .Where(d => ids.Contains(d.PropertyId) && d.Timestamp >= since))
                .OrderByDescending(d => d.Timestamp).ToListAsync();
            var comp = await _db.ClientComplaints.AsNoTracking()
                .Where(x => x.PropertyId != null && ids.Contains(x.PropertyId.Value))
                .OrderByDescending(x => x.CreatedAt).Take(200).ToListAsync();

            var day = PropertyPortal.IsDayNow();
            var vm = new ClientDashVm
            {
                C = c,
                Assigned = guards.Count,
                CheckedInToday = today.Select(a => a.GuardId.ToLowerInvariant()).Distinct().Count(),
                OnSiteNow = open.Select(a => a.GuardId.ToLowerInvariant()).Distinct().Count(),
                Required = c.Selected.Sum(p => day ? p.DayGuardsRequired : p.NightGuardsRequired),
                DayShift = day,
                Incidents30 = inc.Count,
                IncidentsOpen = inc.Count(d => d.Status != "Resolved"),
                RecentIncidents = inc.Take(3).ToList(),
                ComplaintsOpen = comp.Count(x => x.Status == "Open"),
                RecentComplaints = comp.Take(3).ToList(),
                Success = TempData["PortalSuccess"] as string
            };
            var patrols = await _db.PatrolRounds.AsNoTracking()
                .Where(r => ids.Contains(r.PropertyId))
                .Select(r => new { r.PropertyId, r.Status, r.FinishedAt, r.ScheduledFor })
                .ToListAsync();
            var lastByProp = patrols
                .Select(r => new { r.PropertyId, r.Status, r.FinishedAt, r.ScheduledFor, When = r.FinishedAt ?? r.ScheduledFor })
                .Where(r => r.When != null)
                .GroupBy(r => r.PropertyId)
                .ToDictionary(g => g.Key, g => g.OrderByDescending(x => x.When).First());

            vm.Rows = c.Mine.Select((p, i) =>
            {
                lastByProp.TryGetValue(p.Id, out var lp);
                var (label, warn) = lp == null
                    ? ("None yet", false)
                    : ClientPortal.LastPatrolLabel(lp.FinishedAt, lp.ScheduledFor, lp.Status);
                return new ClientPropRow
                {
                    Property = p,
                    Assigned = guards.Count(g => g.AssignedPropertyId == p.Id),
                    CheckedIn = today.Where(a => a.PropertyId == p.Id).Select(a => a.GuardId.ToLowerInvariant()).Distinct().Count(),
                    OnSite = open.Where(a => a.PropertyId == p.Id).Select(a => a.GuardId.ToLowerInvariant()).Distinct().Count(),
                    IncidentsOpen = inc.Count(d => d.PropertyId == p.Id && d.Status != "Resolved"),
                    ComplaintsOpen = comp.Count(x => x.PropertyId == p.Id && x.Status == "Open"),
                    Required = day ? p.DayGuardsRequired : p.NightGuardsRequired,
                    LastPatrol = label,
                    LastPatrolWarn = warn,
                    Color = PropertyPortal.CardColor(p, i)
                };
            }).ToList();
            return View("ClientDashboard", vm);
        }

        // ---- Digital OB: complaints + incidents -----------------------------------------

        [HttpGet("/nanosec/{company}/{slug}/ob")]
        public async Task<IActionResult> DigitalOb(string slug, string? view, string? tab, int? id, string? status, int? propertyId, DateTime? from, DateTime? to)
        {
            var (s, c, fail) = await ClientAsync(slug, view, "ob", "ob");
            if (c == null) return fail!;
            var ids = c.Ids;
            if (propertyId is int pid && pid > 0)
            {
                if (!c.Mine.Any(x => x.Id == pid)) return NotAvailable();
                ids = new List<int> { pid };
            }
            else propertyId = null;

            var orgId = c.Current.OrganizationId;
            var today = KenyaTime.Today();
            var vm = new ClientObVm
            {
                C = c,
                Tab = string.Equals(tab, "incidents", StringComparison.OrdinalIgnoreCase) ? "incidents" : "complaints",
                PropertyId = propertyId,
                Status = status ?? "",
                From = (from ?? today.AddDays(-29)).Date,
                To = (to ?? today).Date,
                Company = c.Current.Organization?.Name ?? "Your security company",
                Success = TempData["PortalSuccess"] as string,
                Error = TempData["PortalError"] as string
            };
            if (vm.To < vm.From) (vm.From, vm.To) = (vm.To, vm.From);
            if ((vm.To - vm.From).TotalDays > 366) vm.From = vm.To.AddDays(-366);

            var allMine = c.Mine.Select(x => x.Id).ToList();
            vm.ComplaintsOpen = await _db.ClientComplaints.AsNoTracking()
                .CountAsync(x => x.PropertyId != null && ids.Contains(x.PropertyId.Value) && x.Status == "Open");

            if (vm.Tab == "complaints")
            {
                var q = _db.ClientComplaints.AsNoTracking().Include(x => x.Property)
                    .Where(x => x.PropertyId != null && ids.Contains(x.PropertyId.Value));
                if (!string.IsNullOrEmpty(vm.Status)) q = q.Where(x => x.Status == vm.Status);
                vm.Complaints = await q.OrderByDescending(x => x.CreatedAt).Take(200).ToListAsync();
                if (id is int cid)
                {
                    // Only a complaint at one of this client's own properties can be opened.
                    var one = await _db.ClientComplaints.AsNoTracking().Include(x => x.Property)
                        .FirstOrDefaultAsync(x => x.Id == cid && x.PropertyId != null && allMine.Contains(x.PropertyId.Value));
                    if (one == null) return NotAvailable();
                    vm.Open = one;
                    var tag = OpsComplaintsController.Tag(one.Id);
                    var logs = await _db.AuditLogs.AsNoTracking()
                        .Where(a => a.Category == "Complaint" && a.OrganizationId == one.Property!.OrganizationId && a.Detail.StartsWith(tag))
                        .OrderBy(a => a.Timestamp).ToListAsync();
                    vm.Timeline = ClientPortal.Timeline(one, logs, vm.Company);
                }
            }
            else
            {
                var fromUtc = KenyaTime.EatDateStartUtc(vm.From);
                var toUtc = KenyaTime.EatDateStartUtc(vm.To.AddDays(1));
                var q = ClientPortal.ClientIncidents(_db.DigitalOB.AsNoTracking().Include(d => d.Property)
                    .Where(d => ids.Contains(d.PropertyId) && d.Timestamp >= fromUtc && d.Timestamp < toUtc));
                if (vm.Status == "Open") q = q.Where(d => d.Status != "Resolved");
                else if (vm.Status == "Resolved") q = q.Where(d => d.Status == "Resolved");
                vm.Incidents = await q.OrderByDescending(d => d.Timestamp).Take(300).ToListAsync();
            }
            return View("ClientOb", vm);
        }

        /// <summary>The property owner raises a complaint at one of their own properties.</summary>
        [HttpPost("/nanosec/{company}/{slug}/complaints")]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> CreateComplaint(string slug, int? propertyId, string? subject, string? description, string? view)
        {
            var (s, c, fail) = await ClientAsync(slug, view, "ob", "ob");
            if (c == null) return fail!;
            var back = ClientUrl(c, "ob", "tab=complaints");
            subject = subject?.Trim();
            description = description?.Trim();
            if (propertyId is not int pid || pid <= 0) pid = c.Multi && c.All ? 0 : c.Current.Id;
            var target = c.Mine.FirstOrDefault(x => x.Id == pid);
            if (target == null)
            {
                TempData["PortalError"] = "Choose one of your properties.";
                return Redirect(back);
            }
            if (string.IsNullOrWhiteSpace(subject) || string.IsNullOrWhiteSpace(description))
            {
                TempData["PortalError"] = "Subject and description are required.";
                return Redirect(back);
            }
            if (subject.Length > 200) subject = subject[..200];
            if (description.Length > 4000) description = description[..4000];

            _db.ClientComplaints.Add(new ClientComplaints
            {
                PropertyId = target.Id,
                ClientUserId = User.Identity?.Name ?? DisplayName(s!.User),
                Subject = subject,
                Description = description,
                Status = "Open",
                CreatedAt = DateTime.UtcNow
            });
            AuditTrail.Add(_db, "Complaint", "Complaint logged", User.Identity?.Name, $"Subject: {subject}", "Success", target.OrganizationId, target.Id);
            await ClientComplaintAlerts.AddAsync(_db, target.Id, subject, DisplayName(s!.User));
            await _db.SaveChangesAsync();
            TempData["PortalSuccess"] = "Your complaint has been submitted. We will update it here.";
            return Redirect(back);
        }

        // ---- guards (view only) ---------------------------------------------------------

        [HttpGet("/nanosec/{company}/{slug}/guards")]
        public async Task<IActionResult> Guards(string slug, string? view, string? shift, int? compare, string? date)
        {
            var (s, c, fail) = await ClientAsync(slug, view, "guards", "guards");
            if (c == null) return fail!;
            var ids = c.Ids;
            var orgId = c.Current.OrganizationId;
            var today = KenyaTime.Today();
            var nowEat = KenyaTime.Now().TimeOfDay;
            var fromUtc = OpsSupport.TodayUtcStartEat();
            var toUtc = OpsSupport.TodayUtcEndEat();

            var roster = await _db.ShiftAssignments.AsNoTracking()
                .Where(a => a.OrganizationId == orgId && a.Date == today && ids.Contains(a.PropertyId)).ToListAsync();
            var rosterIds = roster.Select(a => a.GuardUserId).Distinct().ToList();
            var att = await _db.Attendance.AsNoTracking()
                .Where(a => a.PropertyId != null && ids.Contains(a.PropertyId.Value) && ((a.Timestamp >= fromUtc && a.Timestamp < toUtc) || (a.CheckOutTimestamp == null && a.Timestamp >= OnDuty.HardCutUtc() && (a.ExtendedUntilUtc ?? a.PlannedEndUtc ?? a.Timestamp.AddHours(OnDuty.FallbackShiftHours)) >= OnDuty.GraceCutUtc())))
                .OrderByDescending(a => a.Timestamp).ToListAsync();
            // A guard who is checked in at the property today is listed even if allocated elsewhere (cover), so this list matches the on-site count.
            var attNames = att.Select(a => a.GuardId.ToLower()).Distinct().ToList();
            var users = await _db.Users.AsNoTracking()
                .Where(u => u.Role == "Guard" && u.OrganizationId == orgId && !u.IsDisabled
                    && ((u.AssignedPropertyId != null && ids.Contains(u.AssignedPropertyId.Value)) || rosterIds.Contains(u.Id)
                        || (u.Username != null && attNames.Contains(u.Username.ToLower()))))
                .Select(u => new { u.Id, u.Username, u.Email, u.WorkId, u.AssignedPropertyId, u.ProfilePhotoPath, u.WeeklyOffDays }).ToListAsync();
            // NAN-43: leave / time off today (cancelled rows ignored), for "On leave" / "Off today".
            var guardIdsToday = users.Select(u => u.Id).ToList();
            var leaveToday = await _db.GuardTimeOffs.AsNoTracking()
                .Where(t => t.OrganizationId == orgId && t.CancelledAt == null && t.StartDate <= today && t.EndDate >= today && guardIdsToday.Contains(t.GuardUserId)).ToListAsync();
            var dayName = GuardAvailability.Day(today);
            var posts = await _db.SecurityPostGuards.AsNoTracking()
                .Where(g => g.SecurityPost.IsActive && ids.Contains(g.SecurityPost.PropertyId))
                .Select(g => new { g.GuardUserId, g.SecurityPost.Name }).ToListAsync();
            var names = c.Mine.ToDictionary(p => p.Id, p => p.Name);

            // Shift for a guard with no roster today: the shift they were last rostered on (30 days), else the shift they last
            // checked in on (attendance, 30 days). Read-only; nothing is written.
            var userIds = users.Select(u => u.Id).ToList();
            var recent = await _db.ShiftAssignments.AsNoTracking()
                .Where(a => a.OrganizationId == orgId && a.Date < today && a.Date >= today.AddDays(-30) && ids.Contains(a.PropertyId) && userIds.Contains(a.GuardUserId))
                .ToListAsync();
            var usual = recent.GroupBy(a => a.GuardUserId)
                .ToDictionary(g => g.Key, g => g.Where(a => a.Date == g.Max(x => x.Date)).OrderBy(a => a.StartTime).ToList());
            var since30 = DateTime.UtcNow.AddDays(-30);
            var attHist = await _db.Attendance.AsNoTracking()
                .Where(a => a.PropertyId != null && ids.Contains(a.PropertyId.Value) && a.Timestamp >= since30 && a.Shift != null && a.Shift != "")
                .Select(a => new { a.GuardId, a.Shift, a.Timestamp, a.PropertyId }).ToListAsync();
            var attShift = attHist.GroupBy(a => a.GuardId.ToLowerInvariant())
                .ToDictionary(g => g.Key, g => g.OrderByDescending(x => x.Timestamp).First());
            var defs = await _db.ShiftDefinitions.AsNoTracking()
                .Where(d => d.OrganizationId == orgId && d.DayOfWeek == null && d.HolidayId == null && d.PropertyId != null && ids.Contains(d.PropertyId.Value))
                .ToListAsync();
            var rosterToday = roster.Count > 0;

            var rows = new List<ClientGuardRow>();
            foreach (var u in users)
            {
                var todays = roster.Where(a => a.GuardUserId == u.Id).OrderBy(a => a.StartTime).ToList();
                var lastIn = att.FirstOrDefault(a => string.Equals(a.GuardId, u.Username, StringComparison.OrdinalIgnoreCase)
                                                     && (a.CheckOutTimestamp == null || a.Timestamp >= fromUtc));
                var row = new ClientGuardRow
                {
                    Name = ClientPortal.GuardName(u.Username ?? u.Email),
                    UserId = u.Id,
                    HasPhoto = !string.IsNullOrEmpty(u.ProfilePhotoPath),
                    WorkId = u.WorkId ?? "",
                    Post = string.Join(", ", posts.Where(p => p.GuardUserId == u.Id).Select(p => p.Name).Distinct().OrderBy(x => x))
                };
                int? propId = u.AssignedPropertyId is int ap && names.ContainsKey(ap) ? ap : null;
                if (todays.Count > 0)
                {
                    propId ??= todays[0].PropertyId;
                    row.Shift = string.Join(" + ", todays.Select(a => a.ShiftName).Distinct());
                    row.Window = string.Join(", ", todays.Select(a => a.StartTime.ToString(@"hh\:mm") + "–" + a.EndTime.ToString(@"hh\:mm")));
                }
                else if (usual.TryGetValue(u.Id, out var us) && us.Count > 0)
                {
                    propId ??= us[0].PropertyId;
                    row.Shift = string.Join(" + ", us.Select(a => a.ShiftName).Distinct());
                    row.Window = string.Join(", ", us.Select(a => a.StartTime.ToString(@"hh\:mm") + "–" + a.EndTime.ToString(@"hh\:mm")));
                    row.ShiftNote = "last rostered " + us[0].Date.ToString("d MMM", System.Globalization.CultureInfo.InvariantCulture);
                }
                else if (u.Username != null && attShift.TryGetValue(u.Username.ToLowerInvariant(), out var ah))
                {
                    propId ??= ah.PropertyId;
                    row.Shift = ah.Shift!;
                    var def = defs.FirstOrDefault(d => d.PropertyId == ah.PropertyId && string.Equals(d.ShiftName, ah.Shift, StringComparison.OrdinalIgnoreCase));
                    if (def != null) row.Window = def.StartTime.ToString(@"hh\:mm") + "–" + def.EndTime.ToString(@"hh\:mm");
                    row.ShiftNote = "last worked " + ClientPortal.Eat(ah.Timestamp, "d MMM");
                }
                row.Property = propId is int pi && names.TryGetValue(pi, out var pn) ? pn : "";
                if (lastIn != null && lastIn.CheckOutTimestamp == null && OnDuty.IsOpen(lastIn))
                {
                    // NAN-43: a shift that started on an earlier day or was extended reads "On duty since Mon 18:00 · extended to 14:00 (relief late)".
                    var earlier = lastIn.Timestamp < fromUtc;
                    row.Status = earlier || lastIn.ExtendedUntilUtc != null
                        ? "On duty since " + ClientPortal.Eat(lastIn.Timestamp, earlier ? "ddd HH:mm" : "HH:mm")
                        : "Checked in " + ClientPortal.Eat(lastIn.Timestamp, "HH:mm");
                    if (ShiftExtension.Summary(lastIn) is string ext) row.Status += " · " + ext;
                    row.Tone = "g"; row.Order = 0;
                }
                else if (lastIn != null && lastIn.CheckOutTimestamp != null && lastIn.Timestamp >= fromUtc)
                { row.Status = "Checked out " + ClientPortal.Eat(lastIn.CheckOutTimestamp, "HH:mm"); row.Tone = "x"; row.Order = 3; }
                else if (todays.Count > 0)
                {
                    if (todays.All(a => a.StartTime > nowEat)) { row.Status = "Starts " + todays[0].StartTime.ToString(@"hh\:mm"); row.Tone = "b"; row.Order = 2; }
                    else { row.Status = "Not yet in"; row.Tone = "a"; row.Order = 1; }
                }
                else if (leaveToday.FirstOrDefault(t => t.GuardUserId == u.Id) is GuardTimeOff lv)
                { row.Status = (lv.Type == GuardTimeOff.OffDuty ? "Off today" : "On leave") + " (" + GuardTimeOff.Label(lv.Type) + ")"; row.Tone = "x"; row.Order = 4; }
                else if (GuardAvailability.OffDays(u.WeeklyOffDays).Contains(dayName))
                { row.Status = $"Off today ({dayName})"; row.Tone = "x"; row.Order = 4; }
                else { row.Status = "Not rostered today"; row.Tone = "x"; row.Order = 4; }
                rows.Add(row);
            }

            var shifts = roster.Select(a => a.ShiftName).Concat(rows.SelectMany(r => r.Shift.Split(" + ", StringSplitOptions.RemoveEmptyEntries))).Distinct().OrderBy(x => x).ToList();
            var filter = shifts.FirstOrDefault(x => string.Equals(x, shift, StringComparison.OrdinalIgnoreCase)) ?? "";
            var day = PropertyPortal.IsDayNow();
            var vm = new ClientGuardsVm
            {
                C = c,
                Shifts = shifts,
                ShiftFilter = filter,
                DayShift = day,
                RosterToday = rosterToday,
                Required = c.Selected.Sum(p => day ? p.DayGuardsRequired : p.NightGuardsRequired),
                OnSite = rows.Count(r => r.Tone == "g"),
                NotYetIn = rows.Count(r => r.Tone == "a"),
                Rows = rows.Where(r => filter == "" || r.Shift.Contains(filter)).OrderBy(r => r.Property).ThenBy(r => r.Order).ThenBy(r => r.Name).ToList(),
                HistoryDays = HistoryDays(c),
                CompareUserId = compare is int cu && rows.Any(r => r.UserId == cu) ? cu : null,
                CompareDate = date,
                Success = TempData["PortalSuccess"] as string,
                Error = TempData["PortalError"] as string
            };
            return View("ClientGuards", vm);
        }

        // ---- reports (attendance + patrols, own properties only) ------------------------

        private static readonly string[] AttendanceKeys = { "checkIn", "guard", "workId", "property", "shift", "checkOut", "hours", "late" };
        private static readonly string[] PatrolKeys = { "scheduled", "property", "route", "guard", "shift", "status", "finished", "points", "done", "pct" };

        private async Task<(ClientReportsVm? Vm, IActionResult? Fail)> BuildReportAsync(ClientCtx c, string? report, DateTime? from, DateTime? to, int? propertyId, bool run)
        {
            var type = string.Equals(report, "patrols", StringComparison.OrdinalIgnoreCase) ? "patrols" : "attendance";
            var today = KenyaTime.Today();
            var vm = new ClientReportsVm { C = c, Report = type, From = (from ?? today.AddDays(-6)).Date, To = (to ?? today).Date, Ran = run };
            if (vm.To < vm.From) (vm.From, vm.To) = (vm.To, vm.From);
            if ((vm.To - vm.From).TotalDays > 92) vm.From = vm.To.AddDays(-92);

            List<int> allowed;
            int? single = null;
            if (propertyId is int pid && pid > 0)
            {
                if (!c.Mine.Any(x => x.Id == pid)) return (null, NotAvailable());   // another client's (or unknown) property
                allowed = new List<int> { pid };
                single = pid;
                vm.PropertyId = pid;
            }
            else if (propertyId == 0) { allowed = c.Mine.Select(x => x.Id).ToList(); vm.PropertyId = 0; }
            else allowed = c.Ids;

            vm.Qs = $"report={type}&propertyId={(vm.PropertyId?.ToString() ?? "")}&from={vm.From:yyyy-MM-dd}&to={vm.To:yyyy-MM-dd}" + (c.Qs.Length > 0 ? "&" + c.Qs.TrimStart('?') : "");
            if (!run) return (vm, null);

            var r = await OpsReportRunner.RunAsync(_db, type, vm.From, vm.To, single, null, null, null, null, null, null, "all", null, allowed);
            var keys = type == "patrols" ? PatrolKeys : AttendanceKeys;
            var multi = allowed.Count > 1;
            var cols = new List<ReportsModel.Col>();
            foreach (var k in keys)
            {
                if (k == "property" && !multi) continue;
                var col = r.ShownCols.FirstOrDefault(x => x.Key == k) ?? r.Def.Cols.FirstOrDefault(x => x.Key == k);
                if (col != null) cols.Add(col);
            }
            r.ShownCols = cols;
            foreach (var row in r.Rows)
                if (row.TryGetValue("guard", out var g)) row["guard"] = string.Join(", ", g.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Select(ClientPortal.GuardName));
            vm.Result = r;
            return (vm, null);
        }

        [HttpGet("/nanosec/{company}/{slug}/reports")]
        public async Task<IActionResult> Reports(string slug, string? view, string? report, DateTime? from, DateTime? to, int? propertyId, bool run = false)
        {
            var (s, c, fail) = await ClientAsync(slug, view, "reports", "reports");
            if (c == null) return fail!;
            var (vm, bad) = await BuildReportAsync(c, report, from, to, propertyId, run);
            if (vm == null) return bad!;
            return View("ClientReports", vm);
        }

        [HttpGet("/nanosec/{company}/{slug}/reports.csv")]
        public async Task<IActionResult> ReportsCsv(string slug, string? view, string? report, DateTime? from, DateTime? to, int? propertyId)
        {
            var (s, c, fail) = await ClientAsync(slug, view, "reports", "reports");
            if (c == null) return fail!;
            var (vm, bad) = await BuildReportAsync(c, report, from, to, propertyId, true);
            if (vm?.Result == null) return bad ?? NotAvailable();
            var bytes = System.Text.Encoding.UTF8.GetPreamble().Concat(System.Text.Encoding.UTF8.GetBytes(OpsReportRunner.ToCsv(vm.Result))).ToArray();
            return File(bytes, "text/csv; charset=utf-8", $"{vm.Report}-{vm.From:yyyyMMdd}-{vm.To:yyyyMMdd}.csv");
        }

        /// <summary>NAN7: same rows and filters as reports.csv, as a PDF.</summary>
        [HttpGet("/nanosec/{company}/{slug}/reports.pdf")]
        public async Task<IActionResult> ReportsPdf(string slug, string? view, string? report, DateTime? from, DateTime? to, int? propertyId)
        {
            var (s, c, fail) = await ClientAsync(slug, view, "reports", "reports");
            if (c == null) return fail!;
            var (vm, bad) = await BuildReportAsync(c, report, from, to, propertyId, true);
            if (vm?.Result == null) return bad ?? NotAvailable();
            return ReportPdf.FromCsvText(OpsReportRunner.ToCsv(vm.Result), $"{vm.Report}-{vm.From:yyyyMMdd}-{vm.To:yyyyMMdd}.csv",
                await ReportPdf.OrgNameAsync(_db, User), vm.Result.Def.Title, ReportPdf.Range(vm.From, vm.To));
        }

        // ---- contact --------------------------------------------------------------------

        [HttpGet("/nanosec/{company}/{slug}/contact")]
        public async Task<IActionResult> Contact(string slug, string? view)
        {
            var (s, c, fail) = await ClientAsync(slug, view, "contact", "contact");
            if (c == null) return fail!;
            var vm = new ClientContactVm { C = c, Org = c.Current.Organization };
            // NAN-47: every supervisor on each property (all equal), not just the old single field. A property with none gets one empty row.
            var byProp = await ZoneCoverage.SupervisorsByPropertyAsync(_db, c.Selected.Select(p => p.Id).ToList());
            foreach (var p in c.Selected)
            {
                var list = byProp.TryGetValue(p.Id, out var l) ? l.Where(x => x.User.OrganizationId == c.Current.OrganizationId).ToList() : new();
                if (list.Count == 0) vm.Supervisors.Add((p, null));
                else foreach (var x in list) vm.Supervisors.Add((p, x.User));
            }
            return View("ClientContact", vm);
        }
    }
}
