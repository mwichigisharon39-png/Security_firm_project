using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Security_firm_project.Data;
using Security_firm_project.Models;
using Security_firm_project.Services;

namespace Security_firm_project.Pages.Supervisor
{
    /// <summary>Read-only list of properties in the supervisor's scope. The existing property record page remains available.</summary>
    [Authorize(Roles = "Supervisor,Admin")]
    public class PropertiesModel : PageModel
    {
        private readonly Security_firm_projectContext _db;
        public PropertiesModel(Security_firm_projectContext db) => _db = db;
        public List<Property> Properties { get; set; } = new();

        public async Task OnGetAsync()
        {
            Properties = (await SupervisorPortal.LoadAsync(_db, User)).Properties;
        }
    }
}
