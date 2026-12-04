using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;
using Security_firm_project.Data;
using Security_firm_project.Models;
using Security_firm_project.Services;

namespace Security_firm_project.Pages.Guard
{
    /// <summary>Guard: incidents a supervisor assigned to me. I can only see and update my own.</summary>
    [Authorize(Roles = "Guard")]
    public class MyIncidentsModel : PageModel
    {
        private readonly Security_firm_projectContext _db;
        private readonly IEmailSender _email;
        private readonly ILogger<MyIncidentsModel> _logger;
        private readonly IUploadStorage _uploads;
        public MyIncidentsModel(Security_firm_projectContext db, IEmailSender email, ILogger<MyIncidentsModel> logger, IUploadStorage uploads)
        { _db = db; _email = email; _logger = logger; _uploads = uploads; }

        public List<DigitalOB> Entries { get; set; } = new();
        public string MeId { get; set; } = "";
        [TempData] public string StatusMessage { get; set; } = string.Empty;
        [TempData] public bool IsSuccess { get; set; }

        private async Task<string> ResolveMeAsync() =>
            MeId = await GuardIdentity.ResolveCanonicalGuardIdAsync(_db, User.FindFirstValue(ClaimTypes.Name) ?? User.Identity?.Name);

        public async Task OnGetAsync()
        {
            var me = await ResolveMeAsync();
            Entries = await ObPropertyLocation.WithPlace(_db.DigitalOB)
                .Where(o => o.AssignedGuardId == me)
                .OrderBy(o => o.GuardStatus == "Resolved").ThenByDescending(o => o.GuardAssignedAt)
                .Take(100).ToListAsync();
        }

        private IActionResult Done(bool ok, string msg) { IsSuccess = ok; StatusMessage = msg; return RedirectToPage(); }

        public async Task<IActionResult> OnPostUpdateAsync(int id, string? status, string? note, IFormFile? resolutionPhoto)
        {
            var me = await ResolveMeAsync();
            var e = await _db.DigitalOB.Include(o => o.Property).FirstOrDefaultAsync(o => o.Id == id && o.AssignedGuardId == me);
            if (e == null)
            {
                IncidentAssignment.Audit(_db, me, "Update assigned incident", $"Denied: OB entry is not assigned to {me}", "Failed");
                await _db.SaveChangesAsync();
                return Done(false, "That incident is not assigned to you.");
            }
            if (e.GuardStatus == "Resolved") return Done(false, $"{RefLabels.Ob(e)} is already resolved.");
            note = (note ?? "").Trim();
            if (note.Length > 500) return Done(false, "Note must be at most 500 characters.");

            if (status == "InProgress")
            {
                if (e.GuardStatus == "InProgress") return Done(false, $"{RefLabels.Ob(e)} is already in progress.");
                e.GuardStatus = "InProgress";
                if (note.Length > 0) e.GuardResolutionNote = note;
                IncidentAssignment.Audit(_db, me, AuditTrail.ObAction(e.EntryType, "updated"), $"{RefLabels.Ob(e)} marked in progress", "Success", e.Property?.OrganizationId, e.PropertyId);
                await CriticalIncidents.AddTimelineAsync(_db, e, me, "Guard", "Update", note.Length > 0 ? $"In progress: {note}" : "Marked in progress.");
                await _db.SaveChangesAsync();
                return Done(true, $"{RefLabels.Ob(e)} marked in progress.");
            }
            if (status == "Resolved")
            {
                if (!CriticalIncidents.CanResolve(User, e))
                {
                    IncidentAssignment.Audit(_db, me, "Resolve assigned incident", $"Denied: {RefLabels.Ob(e)} is Critical (admin-only resolve)", "Failed");
                    await _db.SaveChangesAsync();
                    return Done(false, CriticalIncidents.OnlyAdminResolves);
                }
                if (note.Length < 5) return Done(false, "Add a short resolution note (at least 5 characters).");
                var now = DateTime.UtcNow;
                var (photo, photoErr) = await IncidentVerification.SavePhotoAsync(_uploads, resolutionPhoto, now, "Resolved by " + CheckInPhoto.Pretty(CriticalIncidents.NameOf(User)));
                if (photoErr != null) return Done(false, photoErr);
                e.GuardStatus = "Resolved";
                e.GuardResolutionNote = note;
                e.GuardResolvedAt = now;
                e.Status = "Resolved";
                e.ResolvedAt = now;
                e.ResolutionNotes = $"Resolved by guard {me}: {note}";
                IncidentVerification.MarkResolved(e, me, now, photo);
                await CriticalIncidents.AddTimelineAsync(_db, e, me, "Guard", "Resolved", note, photo);
                IncidentAssignment.Audit(_db, me, AuditTrail.ObAction(e.EntryType, "resolved"), $"{RefLabels.Ob(e)} resolved: {note}", "Success", e.Property?.OrganizationId, e.PropertyId);
                await _db.SaveChangesAsync();
                await IncidentVerification.OnResolvedAsync(_db, _email, _logger, e, me);
                return Done(true, $"{RefLabels.Ob(e)} resolved - pending verification by a supervisor.");
            }
            return Done(false, "Choose In progress or Resolved.");
        }
    }
}