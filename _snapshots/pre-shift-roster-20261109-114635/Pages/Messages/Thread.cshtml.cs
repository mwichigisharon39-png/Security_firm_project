using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;
using Security_firm_project.Data;
using Security_firm_project.Models;
using Security_firm_project.Services;

namespace Security_firm_project.Pages.Messages
{
    /// <summary>One guard message + thread. Admin (org), the guard, or a CC'd supervisor. Opening marks it read for the guard / that supervisor.</summary>
    [Authorize(Roles = "Admin,Supervisor,Guard")]
    public class ThreadModel : PageModel
    {
        private readonly Security_firm_projectContext _db;
        private readonly ILogger<ThreadModel> _logger;
        public ThreadModel(Security_firm_projectContext db, ILogger<ThreadModel> logger) { _db = db; _logger = logger; }

        public GuardMessage Msg { get; set; } = default!;
        public List<GuardMessageReply> Replies { get; set; } = new();
        public List<GuardMessageCopy> Copies { get; set; } = new();
        public string Role { get; set; } = "";
        [TempData] public string StatusMessage { get; set; } = string.Empty;
        [TempData] public bool IsSuccess { get; set; }

        private async Task<(GuardMessage? M, string Role, User? Me)> LoadAsync(int id)
        {
            var m = await _db.GuardMessages.FirstOrDefaultAsync(x => x.Id == id);
            if (m == null) return (null, "", null);
            var (ok, role, me) = await GuardMessaging.AccessAsync(_db, User, m);
            return ok ? (m, role, me) : (null, "", me);
        }

        public async Task<IActionResult> OnGetAsync(int id)
        {
            var (m, role, me) = await LoadAsync(id);
            if (m == null) return NotFound();
            var now = DateTime.UtcNow;
            if (GuardMessaging.IsRecipient(role) && m.ReadAt == null)
            {
                await _db.GuardMessages.Where(x => x.Id == m.Id && x.ReadAt == null).ExecuteUpdateAsync(s => s.SetProperty(x => x.ReadAt, now));
                m.ReadAt = now;
            }
            if (role == "Supervisor" && me != null)
                await _db.GuardMessageCopies.Where(c => c.GuardMessageId == m.Id && c.SupervisorUserId == me.Id && c.ReadAt == null).ExecuteUpdateAsync(s => s.SetProperty(c => c.ReadAt, now));
            if (me != null) await GuardMessaging.MarkThreadNotificationsReadAsync(_db, me, m.Id);
            Msg = m; Role = role;
            Replies = await _db.GuardMessageReplies.Where(r => r.GuardMessageId == m.Id).OrderBy(r => r.CreatedAt).ThenBy(r => r.Id).ToListAsync();
            Copies = await _db.GuardMessageCopies.Where(c => c.GuardMessageId == m.Id).OrderBy(c => c.SupervisorName).ToListAsync();
            return Page();
        }

        private IActionResult Done(int id, bool ok, string msg) { IsSuccess = ok; StatusMessage = msg; return RedirectToPage(new { id }); }

        public async Task<IActionResult> OnPostAcknowledgeAsync(int id)
        {
            var (m, role, me) = await LoadAsync(id);
            if (m == null) return NotFound();
            if (!GuardMessaging.IsRecipient(role) || me == null) return Done(id, false, "Only the recipient can acknowledge.");
            var err = await GuardMessaging.AcknowledgeAsync(_db, _logger, me, m);
            return Done(id, err == null, err ?? "Acknowledged. Thank you.");
        }

        public async Task<IActionResult> OnPostReplyAsync(int id, string? body, bool appeal)
        {
            var (m, role, me) = await LoadAsync(id);
            if (m == null) return NotFound();
            var name = GuardMessaging.IsRecipient(role) ? m.GuardName : CriticalIncidents.NameOf(User);
            var err = await GuardMessaging.ReplyAsync(_db, _logger, me, name, role, m, body, appeal);
            return Done(id, err == null, err ?? (appeal ? "Appeal sent to the admin." : "Reply posted."));
        }
    }
}
