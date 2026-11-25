using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Security_firm_project.Data;
using Security_firm_project.Services;

namespace Security_firm_project.Pages.Supervisor
{
    [Authorize(Roles = "Supervisor")]
    public class ActivityLogModel : PageModel
    {
        private readonly Security_firm_projectContext _db;
        public ActivityLogModel(Security_firm_projectContext db) => _db = db;

        public LogListVm Log { get; set; } = new();

        public async Task OnGetAsync(DateTime? from, DateTime? to, string? q, int page = 1)
        {
            var sup = await SupervisorScope.FindAsync(_db, User.Identity?.Name);
            var ids = sup == null
                ? new List<int>()
                : SupervisorView.Apply(await SupervisorScope.PropertiesAsync(_db, sup), User.Identity?.Name).Select(p => p.Id).ToList();   // NAN-27: chosen property only
            var orgId = sup?.OrganizationId ?? -1;
            Log = await AuditTrail.LoadAsync(_db, false, orgId, ids, "Activity log", "/Supervisor/ActivityLog", from, to, q, page);
        }
    }
}
