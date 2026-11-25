using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;
using Security_firm_project.Data;
using Security_firm_project.Models;
using Security_firm_project.Services;

namespace Security_firm_project.Pages.Incidents
{
    /// <summary>Follow-up list: resolved incidents awaiting verification (admin = org, supervisor = covered properties), confirm / reopen, proof photo.</summary>
    [Authorize]
    public class VerifyModel : PageModel
    {
        private readonly Security_firm_projectContext _db;
        private readonly IEmailSender _email;
        private readonly ILogger<VerifyModel> _logger;
        private readonly IUploadStorage _uploads;
        public VerifyModel(Security_firm_projectContext db, IEmailSender email, ILogger<VerifyModel> logger, IUploadStorage uploads)
        { _db = db; _email = email; _logger = logger; _uploads = uploads; }

        public List<DigitalOB> Awaiting { get; set; } = new();
        public List<DigitalOB> Recent { get; set; } = new();
        [TempData] public string StatusMessage { get; set; } = string.Empty;
        [TempData] public bool IsSuccess { get; set; }

        private bool IsStaff => User.IsInRole("Admin") || User.IsInRole("Supervisor");

        public async Task<IActionResult> OnGetAsync()
        {
            if (!IsStaff) return Forbid();
            // Admins use Verify under Digital OB (no redirect to Incidents awaiting tab).
            var v = IncidentVerification.GetViewer(_db, User, HttpContext);
            await IncidentVerification.CheckOverdueAsync(_db, _email, _logger, v.OrgId);
            Awaiting = await IncidentVerification.AwaitingAsync(_db, v);
            var since = DateTime.UtcNow.AddDays(-7);
            Recent = (await ObPropertyLocation.WithPlace(_db.DigitalOB)
                    .Where(o => o.Property != null && o.Property.OrganizationId == v.OrgId && o.VerifiedAt != null && o.VerifiedAt >= since
                             && (o.VerificationStatus == IncidentVerification.Verified || o.VerificationStatus == IncidentVerification.Reopened)
                             && o.IncidentType != "Incident Reopened")
                    .OrderByDescending(o => o.VerifiedAt).Take(200).ToListAsync())
                .Where(o => IncidentVerification.InScope(v, o)).ToList();
            return Page();
        }

        private async Task<DigitalOB?> FindAsync(int id) => await ObPropertyLocation.WithPlace(_db.DigitalOB).FirstOrDefaultAsync(o => o.Id == id);

        private IActionResult Back(string? returnUrl, bool ok, string msg)
        {
            IsSuccess = ok; StatusMessage = msg;
            TempData["OBStatus"] = msg;
            return !string.IsNullOrEmpty(returnUrl) && Url.IsLocalUrl(returnUrl) ? LocalRedirect(returnUrl) : RedirectToPage();
        }

        public async Task<IActionResult> OnPostConfirmAsync(int id, string? note, string? returnUrl)
        {
            if (!IsStaff) return Forbid();
            var e = await FindAsync(id);
            if (e == null) return Back(returnUrl, false, "Incident not found.");
            var err = await IncidentVerification.ConfirmAsync(_db, IncidentVerification.GetViewer(_db, User, HttpContext), e, note);
            return Back(returnUrl, err == null, err ?? $"{RefLabels.Ob(e)} verified as resolved.");
        }

        public async Task<IActionResult> OnPostReopenAsync(int id, string? note, string? returnUrl)
        {
            if (!IsStaff) return Forbid();
            var e = await FindAsync(id);
            if (e == null) return Back(returnUrl, false, "Incident not found.");
            var err = await IncidentVerification.ReopenAsync(_db, _email, _logger, IncidentVerification.GetViewer(_db, User, HttpContext), e, note);
            return Back(returnUrl, err == null, err ?? $"{RefLabels.Ob(e)} reopened and the assignee notified.");
        }

        /// <summary>Proof photo, only for users who can see the incident.</summary>
        public async Task<IActionResult> OnGetPhotoAsync(int id)
        {
            var e = await FindAsync(id);
            if (e == null) return NotFound();
            if (!IncidentVerification.CanSeeIncident(IncidentVerification.GetViewer(_db, User, HttpContext), e)) return NotFound();
            var file = IncidentVerification.PhotoFile(_uploads, e.ResolutionPhotoPath);
            if (file == null) return NotFound();
            var mime = Path.GetExtension(file).ToLower() switch { ".png" => "image/png", ".webp" => "image/webp", _ => "image/jpeg" };
            Response.Headers.CacheControl = "private, max-age=3600";
            return PhysicalFile(file, mime);
        }
    }
}
