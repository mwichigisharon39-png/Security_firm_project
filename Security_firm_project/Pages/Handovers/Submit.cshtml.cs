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
        public List<ShiftAssignment> Incoming { get; set; } = new();
        public List<HandoverTask> Tasks { get; set; } = new();
        public List<HandoverIncidentAck> IncidentAcks { get; set; } = new();
        public ShiftHandoverService.Settings Set => ShiftHandoverService.Load(_config);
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
            foreach (var relief in Incoming.Where(a => a.GuardUserId != Cx.Guard.Id).Select(a => a.GuardUserId).Distinct())
            {
                await ShiftHandoverService.NotifyGuardAsync(_db, relief, handover,
                    $"Shift handover from {handover.OutgoingGuardId} at {Cx.Open.Property?.Name} is ready. You are on the next shift.",
                    $"/Handovers/TakeOver?id={handover.Id}");
            }
            await _db.SaveChangesAsync();
            StatusMessage = msg; IsSuccess = true;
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
            var endEat = PatrolService.ToEat(Cx.Window.EndUtc).Date;
            Incoming = await _db.ShiftAssignments.AsNoTracking().Include(a => a.GuardUser)
                .Where(a => a.PropertyId == propertyId && a.Date >= endEat && a.Date <= endEat.AddDays(1) && a.GuardUserId != Cx.Guard.Id)
                .OrderBy(a => a.Date).ThenBy(a => a.StartTime).Take(8).ToListAsync();
            if (Cx.Mine != null)
            {
                Tasks = await _db.HandoverTasks.AsNoTracking().Where(t => t.ShiftHandoverId == Cx.Mine.Id).OrderBy(t => t.SortOrder).ToListAsync();
                IncidentAcks = await _db.HandoverIncidentAcks.AsNoTracking().Include(a => a.DigitalOB)
                    .Where(a => a.ShiftHandoverId == Cx.Mine.Id).ToListAsync();
            }
        }
    }
}
