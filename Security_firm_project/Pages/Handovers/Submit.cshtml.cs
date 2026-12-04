using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;
using Security_firm_project.Data;
using Security_firm_project.Models;
using Security_firm_project.Services;

namespace Security_firm_project.Pages.Handovers
{
    /// <summary>Outgoing guard: auto shift summary + property status + note + keys/equipment checklist. Required before check-out.</summary>
    [Authorize(Roles = "Guard")]
    public class SubmitModel : PageModel
    {
        private readonly Security_firm_projectContext _db;
        private readonly IConfiguration _config;
        private readonly ILogger<SubmitModel> _logger;
        public SubmitModel(Security_firm_projectContext db, IConfiguration config, ILogger<SubmitModel> logger) { _db = db; _config = config; _logger = logger; }

        public ShiftHandoverService.GuardContext? Cx { get; set; }
        public List<string> Items { get; set; } = new();
        public ShiftHandoverService.Summary? Summary { get; set; }
        public List<ShiftHandoverService.ChecklistAnswer>? Prefill { get; set; }
        /// <summary>NAN-20: the expected relief for the next shift (roster, else post stationing), with on-duty status.</summary>
        public sealed record ReliefRow(int UserId, string Name, bool OnDuty, DateTime? CheckedInUtc, bool Linked, bool OutsideGeofence = false);
        public List<ReliefRow> Relief { get; set; } = new();
        public string? ReliefSource { get; set; }
        public string? NextShiftLabel { get; set; }
        public List<HandoverTask> Tasks { get; set; } = new();
        public List<HandoverIncidentAck> IncidentAcks { get; set; } = new();
        public ShiftHandoverService.Settings Set => ShiftHandoverService.Load(_config);
        /// <summary>NAN-21: the property's leave rule for supervisor-held handovers, and the current check-out gate.</summary>
        public string LeaveMode { get; set; } = ShiftHandoverService.LeavePermission;
        public ShiftHandoverService.Gate? Gate { get; set; }
        [BindProperty] public string? PropertyStatus { get; set; }
        [BindProperty] public string? Notes { get; set; }
        [TempData] public string? StatusMessage { get; set; }
        [TempData] public bool IsSuccess { get; set; }

        public async Task OnGetAsync() => await LoadAsync();

        /// <summary>"Relief left - ask supervisor to release": urgent alert to supervisors and admin (rate-limited).</summary>
        public async Task<IActionResult> OnPostRequestReleaseAsync()
        {
            Cx = await ShiftHandoverService.GuardContextAsync(_db, _config, User.Identity?.Name);
            if (Cx?.Open == null) { StatusMessage = "You are not checked in."; IsSuccess = false; return RedirectToPage(); }
            var (ok, msg) = await ShiftHandoverService.RequestReleaseAsync(_db, _logger, Cx.Guard, Cx.Open);
            StatusMessage = msg; IsSuccess = ok;
            return RedirectToPage();
        }

        /// <summary>NAN-21: "Send handover to supervisor" after submitting (relief has not checked in).</summary>
        public async Task<IActionResult> OnPostSendToSupervisorAsync()
        {
            Cx = await ShiftHandoverService.GuardContextAsync(_db, _config, User.Identity?.Name);
            if (Cx?.Open == null) { StatusMessage = "You are not checked in."; IsSuccess = false; return RedirectToPage(); }
            var (ok, msg) = await ShiftHandoverService.SendToSupervisorAsync(_db, _logger, Cx.Guard, Cx.Open);
            StatusMessage = msg; IsSuccess = ok;
            return RedirectToPage();
        }

        public async Task<IActionResult> OnPostAsync()
        {
            await LoadAsync();
            if (Cx?.Open == null) { StatusMessage = "You are not checked in, so there is no shift to hand over."; IsSuccess = false; return RedirectToPage(); }
            var answers = ShiftHandoverService.ParseAnswers(Request.Form, Items);
            var (ok, msg, handover) = await ShiftHandoverService.SubmitAsync(_db, _config, _logger, Cx.Guard, Cx.Open, PropertyStatus, Notes, answers);
            if (!ok || handover == null)
            {
                StatusMessage = msg; IsSuccess = false; Prefill = answers;
                return Page();
            }
            var titles = Request.Form["taskTitle"];
            var details = Request.Form["taskDetail"];
            for (var i = 0; i < titles.Count; i++)
            {
                var title = (titles[i] ?? "").Trim();
                if (title.Length == 0) continue;
                var detail = i < details.Count ? (details[i] ?? "").Trim() : "";
                _db.HandoverTasks.Add(new HandoverTask
                {
                    OrganizationId = handover.OrganizationId,
                    ShiftHandoverId = handover.Id,
                    Title = title.Length > 200 ? title[..200] : title,
                    Detail = detail.Length == 0 ? null : (detail.Length > 500 ? detail[..500] : detail),
                    SortOrder = i
                });
            }
            if (Summary != null)
            {
                foreach (var inc in Summary.OpenIncidents)
                {
                    var note = (Request.Form["incidentNote-" + inc.Id].ToString() ?? "").Trim();
                    _db.HandoverIncidentAcks.Add(new HandoverIncidentAck
                    {
                        OrganizationId = handover.OrganizationId,
                        ShiftHandoverId = handover.Id,
                        DigitalOBId = inc.Id,
                        Note = note.Length == 0 ? null : (note.Length > 500 ? note[..500] : note)
                    });
                }
            }
            // NAN-20: only the expected relief for the next shift; the one already linked got the takeover notice.
            foreach (var relief in Relief.Where(r => r.UserId != Cx.Guard.Id && r.UserId != handover.IncomingGuardUserId).Select(r => r.UserId).Distinct())
            {
                await ShiftHandoverService.NotifyGuardAsync(_db, relief, handover,
                    $"Shift handover from {handover.OutgoingGuardId} at {Cx.Open.Property?.Name} is ready. You are on the next shift: check in when you arrive and you will be asked to accept it.",
                    $"/AttendancePages/CheckIn#handover-{handover.Id}");
            }
            await _db.SaveChangesAsync();
            StatusMessage = msg; IsSuccess = true;
            // NAN-21: second button "Submit and send to supervisor" (relief not here).
            if (string.Equals(Request.Form["mode"], "supervisor", StringComparison.OrdinalIgnoreCase))
            {
                var (sok, smsg) = await ShiftHandoverService.SendToSupervisorAsync(_db, _logger, Cx.Guard, Cx.Open);
                StatusMessage = sok ? smsg : msg + " " + smsg; IsSuccess = true;
            }
            return RedirectToPage();
        }

        private async Task LoadAsync()
        {
            Cx = await ShiftHandoverService.GuardContextAsync(_db, _config, User.Identity?.Name);
            if (Cx?.Open?.PropertyId is not int propertyId || Cx.Window == null) return;
            var orgId = Cx.Open.Property?.OrganizationId ?? Cx.Guard.OrganizationId ?? 0;
            var myPosts = await ShiftHandoverService.PostIdsForGuardAsync(_db, propertyId, Cx.Guard.Id, Cx.Open.Shift, Cx.Open.Timestamp);
            Items = await ShiftHandoverService.ItemsForPropertyAsync(_db, orgId, propertyId, Cx.Mine?.SecurityPostId ?? (myPosts.Count > 0 ? myPosts[0] : (int?)null));
            Summary = Cx.Mine?.SubmittedAt != null
                ? ShiftHandoverService.SummaryOf(Cx.Mine.SummaryJson)
                : await ShiftHandoverService.BuildSummaryAsync(_db, propertyId, Cx.Window.StartUtc, DateTime.UtcNow);
            var spec = Cx.Mine != null ? ShiftHandoverService.SpecOf(Cx.Mine)
                : new ShiftHandoverService.ReliefSpec(orgId, propertyId, myPosts.Count > 0 ? myPosts[0] : (int?)null, Cx.Window.StartUtc, Cx.Window.EndUtc, Cx.Window.Name, Cx.Guard.Id, Cx.Open.Id);
            var exp = await ShiftHandoverService.ExpectedReliefAsync(_db, spec);
            ReliefSource = exp.Source;
            NextShiftLabel = $"{exp.NextShift} {exp.NextDate:ddd dd MMM}";
            var ids = exp.GuardIds.ToList();
            if (Cx.Mine?.IncomingGuardUserId is int linked && !ids.Contains(linked)) ids.Insert(0, linked);
            var users = await _db.Users.AsNoTracking().Where(u => ids.Contains(u.Id)).ToListAsync();
            var since = DateTime.UtcNow.AddHours(-30);
            var open = await _db.Attendance.AsNoTracking()
                .Where(a => a.PropertyId == propertyId && a.CheckOutTimestamp == null && a.Timestamp >= OnDuty.HardCutUtc() && (a.ExtendedUntilUtc ?? a.PlannedEndUtc ?? a.Timestamp.AddHours(OnDuty.FallbackShiftHours)) >= OnDuty.GraceCutUtc()).ToListAsync();
            foreach (var id in ids)
            {
                var u = users.FirstOrDefault(x => x.Id == id);
                if (u == null) continue;
                var canon = GuardIdentity.CanonicalId(u);
                var att = open.FirstOrDefault(a => string.Equals(a.GuardId, canon, StringComparison.OrdinalIgnoreCase));
                // NAN-20: a check-in outside the geofence is not "on site" (it cannot count as relief).
                Relief.Add(new ReliefRow(u.Id, u.WorkId != null ? $"{canon} ({u.WorkId})" : canon, att != null && att.IsWithinGeofence, att?.Timestamp, Cx.Mine?.IncomingGuardUserId == u.Id, att != null && !att.IsWithinGeofence));
            }
            LeaveMode = ShiftHandoverService.NormalizeLeaveMode(Cx.Open.Property?.LeaveMode
                ?? await _db.Properties.AsNoTracking().Where(p => p.Id == propertyId).Select(p => p.LeaveMode).FirstOrDefaultAsync());
            Gate = await ShiftHandoverService.CheckOutGateAsync(_db, _config, Cx.Open);
            if (Cx.Mine != null)
            {
                Tasks = await _db.HandoverTasks.AsNoTracking().Where(t => t.ShiftHandoverId == Cx.Mine.Id).OrderBy(t => t.SortOrder).ToListAsync();
                IncidentAcks = await _db.HandoverIncidentAcks.AsNoTracking().Include(a => a.DigitalOB)
                    .Where(a => a.ShiftHandoverId == Cx.Mine.Id).ToListAsync();
            }
        }
    }
}
