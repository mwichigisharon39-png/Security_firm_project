using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;
using Security_firm_project.Data;
using Security_firm_project.Models;
using Security_firm_project.Services;

namespace Security_firm_project.Pages.Supervisor
{
    /// <summary>Supervisor: messages & warnings an admin sent to me (not CC copies).</summary>
    [Authorize(Roles = "Supervisor")]
    public class MyMessagesModel : PageModel
    {
        private readonly Security_firm_projectContext _db;
        public MyMessagesModel(Security_firm_projectContext db) { _db = db; }
        public List<GuardMessage> Items { get; set; } = new();

        public async Task OnGetAsync()
        {
            var me = await GuardMessaging.CurrentUserAsync(_db, User);
            if (me == null) return;
            Items = await _db.GuardMessages.Where(m => m.GuardUserId == me.Id && m.RecipientRole == GuardMessaging.ToSupervisor && m.OrganizationId == me.OrganizationId)
                .OrderByDescending(m => m.SentAt).Take(200).ToListAsync();
        }

        /// <summary>Light poll for the supervisor pop-up (every 60s). GET /Supervisor/MyMessages?handler=Unread.</summary>
        public async Task<IActionResult> OnGetUnreadAsync()
        {
            Response.Headers.CacheControl = "no-store";
            var me = await GuardMessaging.CurrentUserAsync(_db, User);
            return new JsonResult(await GuardMessaging.UnreadPayloadAsync(_db, me, GuardMessaging.ToSupervisor, "/Supervisor/MyMessages"));
        }
    }
}
