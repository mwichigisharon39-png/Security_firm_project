using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;
using Security_firm_project.Data;
using Security_firm_project.Models;
using Security_firm_project.Services;

namespace Security_firm_project.Pages.Guard
{
    /// <summary>Guard: my messages & warnings.</summary>
    [Authorize(Roles = "Guard")]
    public class MessagesModel : PageModel
    {
        private readonly Security_firm_projectContext _db;
        public MessagesModel(Security_firm_projectContext db) { _db = db; }
        public List<GuardMessage> Items { get; set; } = new();

        public async Task OnGetAsync()
        {
            var me = await GuardMessaging.CurrentUserAsync(_db, User);
            if (me == null) return;
            Items = await _db.GuardMessages.Where(m => m.GuardUserId == me.Id && m.RecipientRole == GuardMessaging.ToGuard && m.OrganizationId == me.OrganizationId)
                .OrderByDescending(m => m.SentAt).Take(200).ToListAsync();
        }

        /// <summary>
        /// Light poll for the guard pop-up (every 60s): unread messages + unread "new reply" notifications.
        /// GET /Guard/Messages?handler=Unread (guard-only via the page's [Authorize]).
        /// </summary>
        public async Task<IActionResult> OnGetUnreadAsync()
        {
            Response.Headers.CacheControl = "no-store";
            var me = await GuardMessaging.CurrentUserAsync(_db, User);
            // Same payload as before (messages pop-up) + "bell" for the guard notification bell.
            var web = new System.Text.Json.JsonSerializerOptions(System.Text.Json.JsonSerializerDefaults.Web);
            var node = System.Text.Json.JsonSerializer.SerializeToNode(await GuardMessaging.UnreadPayloadAsync(_db, me, GuardMessaging.ToGuard, "/Guard/Messages"), web)!.AsObject();
            node["bell"] = System.Text.Json.JsonSerializer.SerializeToNode(await GuardNotifications.BellAsync(_db, me), web);
            return Content(node.ToJsonString(), "application/json");
        }
    }
}
