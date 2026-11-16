using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;
using Security_firm_project.Data;
using Security_firm_project.Models;
using Security_firm_project.Services;

namespace Security_firm_project.Pages.Supervisor
{
    /// <summary>Supervisor: read-only list of guard messages I was copied on.</summary>
    [Authorize(Roles = "Supervisor")]
    public class GuardMessagesModel : PageModel
    {
        private readonly Security_firm_projectContext _db;
        public GuardMessagesModel(Security_firm_projectContext db) { _db = db; }
        public List<(GuardMessage M, GuardMessageCopy C)> Items { get; set; } = new();

        public async Task OnGetAsync()
        {
            var me = await GuardMessaging.CurrentUserAsync(_db, User);
            if (me == null) return;
            var rows = await _db.GuardMessageCopies.Include(c => c.GuardMessage)
                .Where(c => c.SupervisorUserId == me.Id && c.GuardMessage != null && c.GuardMessage.OrganizationId == me.OrganizationId)
                .OrderByDescending(c => c.GuardMessage!.SentAt).Take(300).ToListAsync();
            Items = rows.Select(c => (c.GuardMessage!, c)).ToList();
        }
    }
}
