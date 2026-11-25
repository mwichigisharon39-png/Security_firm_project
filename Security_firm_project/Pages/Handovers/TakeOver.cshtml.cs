using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;
using Security_firm_project.Data;
using Security_firm_project.Models;
using Security_firm_project.Services;

namespace Security_firm_project.Pages.Handovers
{
    /// <summary>Incoming guard: read the outgoing handover, do the same checklist, then Accept or Accept with issues.</summary>
    [Authorize(Roles = "Guard")]
    public class TakeOverModel : PageModel
    {
        private readonly Security_firm_projectContext _db;
        private readonly IConfiguration _config;
        private readonly ILogger<TakeOverModel> _logger;
        public TakeOverModel(Security_firm_projectContext db, IConfiguration config, ILogger<TakeOverModel> logger) { _db = db; _config = config; _logger = logger; }

        public ShiftHandover? H { get; set; }
        public List<string> Items { get; set; } = new();
        public List<ShiftHandoverService.ChecklistAnswer>? Prefill { get; set; }
        public List<HandoverTask> Tasks { get; set; } = new();
        public List<HandoverIncidentAck> IncidentAcks { get; set; } = new();
        [BindProperty] public string? Description { get; set; }
        [TempData] public string? StatusMessage { get; set; }
        [TempData] public bool IsSuccess { get; set; }
        private User? _me;

        public async Task<IActionResult> OnGetAsync(int? id)
        {
            await LoadAsync(id);
            // NAN-20: a handover that is not linked to this guard does not exist for them (same as Detail).
            if (id != null && H == null) return NotFound();
            return Page();
        }

        public async Task<IActionResult> OnPostAsync(int id, string? decision)
        {
            await LoadAsync(id);
            if (H == null || _me == null) return NotFound();
            foreach (var t in Tasks)
            {
                if (!Request.Form["ackTask"].Contains(t.Id.ToString()))
                {
                    StatusMessage = "Acknowledge every pending task before you accept the handover."; IsSuccess = false; return Page();
                }
                t.Acknowledged = true;
                var note = (Request.Form["taskNote-" + t.Id].ToString() ?? "").Trim();
                t.AckNote = note.Length == 0 ? null : (note.Length > 500 ? note[..500] : note);
            }
            foreach (var a in IncidentAcks)
            {
                if (!Request.Form["ackIncident"].Contains(a.Id.ToString()))
                {
                    StatusMessage = "Acknowledge every outstanding incident before you accept the handover."; IsSuccess = false; return Page();
                }
                a.Acknowledged = true;
            }
            var answers = ShiftHandoverService.IsVia(H)
                ? ShiftHandoverService.ParseVerify(Request.Form, Items, ShiftHandoverService.Answers(H.OutgoingChecklistJson))
                : ShiftHandoverService.ParseAnswers(Request.Form, Items);
            var (ok, msg) = await ShiftHandoverService.TakeOverAsync(_db, _logger, H, _me, answers, decision == "issues", Description);
            StatusMessage = msg; IsSuccess = ok;
            if (!ok) { Prefill = answers; return Page(); }
            return RedirectToPage(new { id });
        }

        private async Task LoadAsync(int? id)
        {
            // GuardContext links a relief check-in that is not linked yet.
            var cx = await ShiftHandoverService.GuardContextAsync(_db, _config, User.Identity?.Name);
            _me = cx?.Guard;
            if (_me == null) return;
            var q = _db.ShiftHandovers.Include(h => h.Property).Include(h => h.SecurityPost).Where(h => h.IncomingGuardUserId == _me.Id);
            H = id is int x ? await q.FirstOrDefaultAsync(h => h.Id == x) : (cx?.ToTakeOver ?? await q.Where(h => h.TakenOverAt == null).OrderByDescending(h => h.ShiftEndUtc).FirstOrDefaultAsync());
            if (H == null) return;
            Tasks = await _db.HandoverTasks.Where(t => t.ShiftHandoverId == H.Id).OrderBy(t => t.SortOrder).ToListAsync();
            IncidentAcks = await _db.HandoverIncidentAcks.Include(a => a.DigitalOB).Where(a => a.ShiftHandoverId == H.Id).ToListAsync();
            var outA = ShiftHandoverService.Answers(H.OutgoingChecklistJson);
            Items = outA.Count > 0 ? outA.Select(a => a.Item).ToList() : await ShiftHandoverService.ItemsForPropertyAsync(_db, H.OrganizationId, H.PropertyId, H.SecurityPostId);
        }
    }
}
