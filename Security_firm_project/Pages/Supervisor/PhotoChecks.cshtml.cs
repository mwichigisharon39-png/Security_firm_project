using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Security_firm_project.Data;
using Security_firm_project.Services;

namespace Security_firm_project.Pages.Supervisor
{
    /// <summary>
    /// Guard photos: client "Not the right guard" reports at the supervisor's properties. Answers post to /PhotoChecks/{id}/confirm|wrong.
    /// </summary>
    [Authorize(Roles = "Supervisor,Admin")]
    public class PhotoChecksModel : PageModel
    {
        private readonly Security_firm_projectContext _db;
        public PhotoChecksModel(Security_firm_projectContext db) => _db = db;

        public List<GuardIdentityChecks.CheckRow> Rows { get; set; } = new();
        public Dictionary<int, List<GuardCoverAssignment.Candidate>> Relief { get; set; } = new();
        [TempData] public string? StatusMessage { get; set; }
        [TempData] public bool IsSuccess { get; set; }

        public async Task<IActionResult> OnGetAsync()
        {
            var orgId = OpsAccess.OrgId(User);
            if (orgId <= 0) return NotFound();
            var ids = await GuardIdentityChecks.StaffPropertyIdsAsync(_db, User);
            Rows = await GuardIdentityChecks.LoadAsync(_db, orgId, ids);
            foreach (var r in Rows.Where(r => r.Waiting))
                Relief[r.Att.Id] = await GuardIdentityChecks.ReliefCandidatesAsync(_db, User, r.Property, r.Att.GuardId);
            return Page();
        }
    }
}
