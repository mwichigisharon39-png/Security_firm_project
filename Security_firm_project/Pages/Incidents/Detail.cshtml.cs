using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;
using Security_firm_project.Data;
using Security_firm_project.Models;
using Security_firm_project.Services;

namespace Security_firm_project.Pages.Incidents
{
    /// <summary>Incident detail + timeline. Critical controls: guard updates / ready for review, supervisor findings / recommend, admin acknowledge / priority / resolve.</summary>
    [Authorize(Roles = "Admin,Supervisor,Guard")]
    public class DetailModel : PageModel
    {
        private readonly Security_firm_projectContext _db;
        private readonly IEmailSender _email;
        private readonly ILogger<DetailModel> _logger;
        private readonly IUploadStorage _uploads;
        public DetailModel(Security_firm_projectContext db, IEmailSender email, ILogger<DetailModel> logger, IUploadStorage uploads)
        { _db = db; _email = email; _logger = logger; _uploads = uploads; }

        public DigitalOB Entry { get; set; } = default!;
        public List<IncidentUpdate> Timeline { get; set; } = new();
        public bool IsAdmin => User.IsInRole("Admin");
        public bool IsSupervisor => !IsAdmin && User.IsInRole("Supervisor");
        public bool CanPostUpdate { get; set; }
        public bool CanReadyForReview { get; set; }
        public bool CanRecommend { get; set; }
        public bool CanAcknowledge { get; set; }
        public bool CanResolve { get; set; }
        /// <summary>Admin-only: assignable supervisors in the incident's organization.</summary>
        public List<string> SupervisorOptions { get; set; } = new();
        [TempData] public string StatusMessage { get; set; } = string.Empty;
        [TempData] public bool IsSuccess { get; set; }

        private async Task<(DigitalOB? E, IncidentVerification.Viewer V)> LoadAsync(int id)
        {
            var v = IncidentVerification.GetViewer(_db, User, HttpContext);
            var e = await ObPropertyLocation.WithPlace(_db.DigitalOB).FirstOrDefaultAsync(o => o.Id == id);
            if (e == null || !IncidentVerification.CanSeeIncident(v, e)) return (null, v);
            return (e, v);
        }

        public async Task<IActionResult> OnGetAsync(int id)
        {
            var (e, v) = await LoadAsync(id);
            if (e == null) return NotFound();
            if (IsAdmin || IsSupervisor) await IncidentVerification.CheckOverdueAsync(_db, _email, _logger, v.OrgId);
            Entry = e;
            Timeline = await _db.IncidentUpdates.Where(u => u.DigitalOBId == e.Id).OrderBy(u => u.CreatedAt).ThenBy(u => u.Id).ToListAsync();
            var open = e.Status != "Resolved";
            CanPostUpdate = open && (IsAdmin || IsSupervisor ? IncidentVerification.InScope(v, e) : CriticalIncidents.IsGuardParty(v, e));
            CanReadyForReview = CanPostUpdate && !IsAdmin && !IsSupervisor && CriticalIncidents.IsCritical(e);
            CanRecommend = open && IsSupervisor && IncidentVerification.InScope(v, e);
            CanAcknowledge = open && IsAdmin && CriticalIncidents.IsCritical(e) && e.AcknowledgedAt == null;
            CanResolve = open && IsAdmin;
            if (IsAdmin)
                SupervisorOptions = await _db.Users.Where(u => u.Role == "Supervisor" && u.Email != null && u.OrganizationId == v.OrgId)
                    .Select(u => u.Email!).Distinct().OrderBy(x => x).ToListAsync();
            return Page();
        }

        private IActionResult Done(int id, bool ok, string msg, string? returnUrl = null)
        {
            IsSuccess = ok; StatusMessage = msg; TempData["OBStatus"] = msg;
            return !string.IsNullOrEmpty(returnUrl) && Url.IsLocalUrl(returnUrl) ? LocalRedirect(returnUrl) : RedirectToPage(new { id });
        }

        public async Task<IActionResult> OnPostUpdateAsync(int id, string? note, bool readyForReview, IFormFile? resolutionPhoto)
        {
            var (e, v) = await LoadAsync(id);
            if (e == null) return NotFound();
            var (photo, err) = await IncidentVerification.SavePhotoAsync(_uploads, resolutionPhoto, DateTime.UtcNow, "Update by " + CheckInPhoto.Pretty(CriticalIncidents.NameOf(User)));
            if (err != null) return Done(id, false, err);
            var msg = await CriticalIncidents.PostUpdateAsync(_db, _email, _logger, User, v, e, note, photo, readyForReview);
            return Done(id, msg == null, msg ?? (readyForReview && CriticalIncidents.IsCritical(e) && User.IsInRole("Guard") ? "Update posted and admins notified (ready for review)." : "Update posted."));
        }

        public async Task<IActionResult> OnPostRecommendAsync(int id, string? note)
        {
            var (e, v) = await LoadAsync(id);
            if (e == null) return NotFound();
            var msg = await CriticalIncidents.RecommendResolveAsync(_db, _email, _logger, User, v, e, note);
            return Done(id, msg == null, msg ?? "Recommendation sent to admins.");
        }

        public async Task<IActionResult> OnPostAcknowledgeAsync(int id, string? returnUrl)
        {
            if (!IsAdmin) return Forbid();
            var (e, _) = await LoadAsync(id);
            if (e == null) return NotFound();
            var msg = await CriticalIncidents.AcknowledgeAsync(_db, User, e);
            return Done(id, msg == null, msg ?? $"{RefLabels.Ob(e)} acknowledged.", returnUrl);
        }

        public async Task<IActionResult> OnPostPriorityAsync(int id, string? priority)
        {
            var (e, _) = await LoadAsync(id);
            if (e == null) return NotFound();
            var msg = await CriticalIncidents.ChangePriorityAsync(_db, _email, _logger, User, e, priority);
            return Done(id, msg == null, msg ?? $"Priority changed to {e.Priority}.");
        }

        // ---- Admin actions (moved here from the admin Digital OB lists) ----

        /// <summary>Admin: assign / clear the supervisor (same rules as the former Admin/AssignOB).</summary>
        public async Task<IActionResult> OnPostAssignAsync(int id, string? assignedSupervisor)
        {
            if (!IsAdmin) return Forbid();
            var (e, v) = await LoadAsync(id);
            if (e == null) return NotFound();
            if (e.Status == "Resolved") return Done(id, false, "This OB entry is already resolved. Reopen it before changing assignment.");
            var sup = string.IsNullOrWhiteSpace(assignedSupervisor) ? null : assignedSupervisor.Trim();
            if (sup != null && !await _db.Users.AnyAsync(u => u.Role == "Supervisor" && u.Email == sup && u.OrganizationId == v.OrgId))
                return Done(id, false, "Choose a supervisor from your organization.");
            e.AssignedSupervisor = sup;
            e.Status = (e.AssignedSupervisor != null || (e.AssignedGuardId != null && e.GuardStatus != "Resolved")) ? "Assigned" : "Open";
            e.LastAdminActionAt = DateTime.UtcNow;
            await CriticalIncidents.AddTimelineAsync(_db, e, CriticalIncidents.NameOf(User), "Admin", "Update",
                e.AssignedSupervisor != null ? $"Assigned to supervisor {e.AssignedSupervisor}." : "Supervisor assignment cleared.");
            await _db.SaveChangesAsync();
            return Done(id, true, e.Status == "Assigned" ? "OB entry assigned." : "Assignment cleared (status back to Open).");
        }

        /// <summary>Admin: reopen a resolved incident (same rules as the former Admin/ReopenOB).</summary>
        public async Task<IActionResult> OnPostReopenAsync(int id)
        {
            if (!IsAdmin) return Forbid();
            var (e, _) = await LoadAsync(id);
            if (e == null) return NotFound();
            if (e.Status != "Resolved") return Done(id, false, "This OB entry is not resolved.");
            e.Status = (e.AssignedSupervisor != null || (e.AssignedGuardId != null && e.GuardStatus != "Resolved")) ? "Assigned" : "Open";
            e.ResolvedAt = null;
            e.ResolutionNotes = null;
            if (e.VerificationStatus == IncidentVerification.Pending) e.VerificationStatus = null;
            e.LastAdminActionAt = DateTime.UtcNow;
            await CriticalIncidents.AddTimelineAsync(_db, e, CriticalIncidents.NameOf(User), "Admin", "Reopened", "Reopened by admin.");
            await _db.SaveChangesAsync();
            return Done(id, true, "OB entry reopened.");
        }

        /// <summary>Admin: delete the entry and its voice note (same as the former Digital OB delete).</summary>
        public async Task<IActionResult> OnPostDeleteAsync(int id)
        {
            if (!IsAdmin) return Forbid();
            var (e, _) = await LoadAsync(id);
            if (e == null) return NotFound();
            if (!string.IsNullOrEmpty(e.VoiceNotePath))
            {
                var filePath = Path.Combine(_uploads.UploadsRoot, e.VoiceNotePath.Replace("uploads/", "", StringComparison.OrdinalIgnoreCase).TrimStart('/').Replace('/', Path.DirectorySeparatorChar));
                if (System.IO.File.Exists(filePath)) System.IO.File.Delete(filePath);
            }
            await PhotoLibrary.DeleteForObAsync(_db, _uploads, e, PhotoLibrary.ActorOf(User));
            _db.DigitalOB.Remove(e);
            CriticalIncidents.Audit(_db, CriticalIncidents.NameOf(User), "Delete OB entry", $"{RefLabels.Ob(e)} deleted", "Warning");
            await _db.SaveChangesAsync();
            TempData["OBStatus"] = $"{RefLabels.Ob(e)} deleted.";
            return Redirect("/Admin/Incidents");
        }

        /// <summary>Timeline photo, only for users who can see the incident.</summary>
        public async Task<IActionResult> OnGetPhotoAsync(int uid)
        {
            var u = await _db.IncidentUpdates.FirstOrDefaultAsync(x => x.Id == uid);
            if (u == null) return NotFound();
            var (e, _) = await LoadAsync(u.DigitalOBId);
            if (e == null) return NotFound();
            var file = IncidentVerification.PhotoFile(_uploads, u.PhotoPath);
            if (file == null) return NotFound();
            var mime = Path.GetExtension(file).ToLower() switch { ".png" => "image/png", ".webp" => "image/webp", _ => "image/jpeg" };
            Response.Headers.CacheControl = "private, max-age=3600";
            return PhysicalFile(file, mime);
        }
    }
}
