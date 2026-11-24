using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Security_firm_project.Data;

namespace Security_firm_project.Pages.Guard
{
    [Authorize(Roles = "Guard")]
    public class PatrolRoutesModel : PageModel
    {
        private readonly Security_firm_projectContext _db;
        public PatrolRoutesModel(Security_firm_projectContext db) => _db = db;

        public GuardPatrolData Data { get; set; } = new();

        public async Task OnGetAsync() => Data = await GuardPatrolData.LoadAsync(_db, User);
    }
}