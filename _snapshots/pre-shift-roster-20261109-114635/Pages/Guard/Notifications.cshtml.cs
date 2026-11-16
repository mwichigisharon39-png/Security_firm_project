using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;
using Security_firm_project.Data;
using Security_firm_project.Models;
using Security_firm_project.Services;

namespace Security_firm_project.Pages.Guard
{
    /// <summary>Guard: notification history (read + unread) and the bell's open / mark-all-read actions.</summary>
    [Authorize(Roles = "Guard")]
    public class NotificationsModel : PageModel
    {
        private readonly Security_firm_projectContext _db;
        public NotificationsModel(Security_firm_projectContext db) { _db = db; }
        public List<UserNotification> Items { get; set; } = new();

        public async Task OnGetAsync()
        {
            var me = await GuardMessaging.CurrentUserAsync(_db, User);
            if (me == null) return;
            Items = await _db.UserNotifications.Where(n => n.UserId == me.Id).OrderByDescending(n => n.CreatedAt).Take(300).ToListAsync();
        }

        /// <summary>Bell item click: mark read, then go to the related page.</summary>
        public async Task<IActionResult> OnPostOpenAsync(int id)
        {
            var me = await GuardMessaging.CurrentUserAsync(_db, User);
            if (me == null) return Forbid();
            var n = await _db.UserNotifications.FirstOrDefaultAsync(x => x.Id == id && x.UserId == me.Id);
            if (n == null) return RedirectToPage();
            if (n.ReadAt == null) { n.ReadAt = DateTime.UtcNow; await _db.SaveChangesAsync(); }
            return !string.IsNullOrEmpty(n.Link) && Url.IsLocalUrl(n.Link) ? LocalRedirect(n.Link) : RedirectToPage();
        }

        public async Task<IActionResult> OnPostReadAllAsync(string? returnUrl)
        {
            var me = await GuardMessaging.CurrentUserAsync(_db, User);
            if (me == null) return Forbid();
            var now = DateTime.UtcNow;
            foreach (var n in await _db.UserNotifications.Where(x => x.UserId == me.Id && x.ReadAt == null).ToListAsync()) n.ReadAt = now;
            await _db.SaveChangesAsync();
            return !string.IsNullOrEmpty(returnUrl) && Url.IsLocalUrl(returnUrl) ? LocalRedirect(returnUrl) : RedirectToPage();
        }
    }
}
