using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;
using Security_firm_project.Data;
using Security_firm_project.Models;
using Security_firm_project.Services;

namespace Security_firm_project.Pages.Supervisor
{
    /// <summary>The supervisor's own UserNotifications, plus announcements for their organisation and properties.</summary>
    [Authorize(Roles = "Supervisor,Admin")]
    public class NotificationsModel : PageModel
    {
        private readonly Security_firm_projectContext _db;
        public NotificationsModel(Security_firm_projectContext db) => _db = db;

        public List<UserNotification> Items { get; set; } = new();
        public List<Announcement> Announcements { get; set; } = new();
        public List<Property> Properties { get; set; } = new();
        [BindProperty] public string Title { get; set; } = "";
        [BindProperty] public string Body { get; set; } = "";
        [BindProperty] public int PropertyId { get; set; }
        [TempData] public string? StatusMessage { get; set; }
        [TempData] public bool IsSuccess { get; set; }

        public async Task OnGetAsync() => await LoadAsync();

        public async Task<IActionResult> OnGetUnreadAsync()
        {
            var me = await MeAsync();
            if (me == null) return new JsonResult(new { bell = new { count = 0, items = Array.Empty<object>() } });
            // NAN-27: only notifications for the property chosen in the "Viewing" switcher (text match; see SupervisorView.HiddenByView).
            var view = await SupervisorView.ForRequestAsync(_db, HttpContext);
            var unread = SupervisorView.FilterByView(await _db.UserNotifications.AsNoTracking()
                .Where(n => n.UserId == me.Id && n.ReadAt == null)
                .OrderByDescending(n => n.CreatedAt).ToListAsync(), n => n.Message, view);
            var rows = unread.Take(10).ToList();
            var count = unread.Count;
            return new JsonResult(new
            {
                bell = new
                {
                    count,
                    items = rows.Select(n => new
                    {
                        id = n.Id,
                        icon = GuardNotifications.Icon(n.Type),
                        text = RefLabels.NoIds(n.Message),
                        at = EmergencyExitService.Eat(n.CreatedAt),
                        urgent = n.IsUrgent
                    })
                }
            });
        }

        public async Task<IActionResult> OnPostOpenAsync(int id)
        {
            var me = await MeAsync();
            if (me == null) return Forbid();
            var n = await _db.UserNotifications.FirstOrDefaultAsync(x => x.Id == id && x.UserId == me.Id);
            if (n == null) return RedirectToPage();
            if (n.ReadAt == null) { n.ReadAt = DateTime.UtcNow; await _db.SaveChangesAsync(); }
            return !string.IsNullOrEmpty(n.Link) && Url.IsLocalUrl(n.Link) ? LocalRedirect(n.Link) : RedirectToPage();
        }

        public async Task<IActionResult> OnPostReadAllAsync(string? returnUrl)
        {
            var me = await MeAsync();
            if (me == null) return Forbid();
            var now = DateTime.UtcNow;
            // NAN-27: "mark all read" only marks what this view shows.
            var view = await SupervisorView.ForRequestAsync(_db, HttpContext);
            foreach (var n in SupervisorView.FilterByView(await _db.UserNotifications.Where(x => x.UserId == me.Id && x.ReadAt == null).ToListAsync(), x => x.Message, view)) n.ReadAt = now;
            await _db.SaveChangesAsync();
            return !string.IsNullOrEmpty(returnUrl) && Url.IsLocalUrl(returnUrl) ? LocalRedirect(returnUrl) : RedirectToPage();
        }

        public async Task<IActionResult> OnPostAnnounceAsync()
        {
            var scope = await SupervisorPortal.LoadAsync(_db, User);
            var me = scope.Supervisor;
            Title = (Title ?? "").Trim();
            Body = (Body ?? "").Trim();
            if (me?.OrganizationId == null || !scope.PropertyIds.Contains(PropertyId) || Title.Length == 0 || Body.Length == 0)
            {
                StatusMessage = "Choose one of your properties and write a title and message."; IsSuccess = false;
                return RedirectToPage();
            }
            _db.Announcements.Add(new Announcement
            {
                OrganizationId = me.OrganizationId.Value,
                PropertyId = PropertyId,
                Title = Title.Length > 160 ? Title[..160] : Title,
                Body = Body.Length > 2000 ? Body[..2000] : Body,
                CreatedBy = me.Email ?? me.Username
            });
            AuditTrail.Add(_db, "Announcement", "Announcement posted", me.Email ?? me.Username, Title, "Success", me.OrganizationId, PropertyId);
            await _db.SaveChangesAsync();
            StatusMessage = "Announcement posted."; IsSuccess = true;
            return RedirectToPage();
        }

        private async Task LoadAsync()
        {
            var scope = await SupervisorPortal.LoadAsync(_db, User);
            Properties = scope.Properties;
            var me = scope.Supervisor ?? await MeAsync();
            if (me != null)
                Items = SupervisorView.FilterByView(await _db.UserNotifications.AsNoTracking().Where(n => n.UserId == me.Id)
                    .OrderByDescending(n => n.CreatedAt).Take(200).ToListAsync(), n => n.Message, await SupervisorView.ForRequestAsync(_db, HttpContext));   // NAN-27
            if (me?.OrganizationId == null) return;
            var now = DateTime.UtcNow;
            var ids = scope.PropertyIds;
            Announcements = await _db.Announcements.AsNoTracking().Include(a => a.Property)
                .Where(a => a.OrganizationId == me.OrganizationId && (a.ExpiresAt == null || a.ExpiresAt > now)
                    && (a.PropertyId == null || ids.Contains(a.PropertyId.Value)))
                .OrderByDescending(a => a.CreatedAt).Take(40).ToListAsync();
        }

        private Task<User?> MeAsync() => SupervisorScope.FindAsync(_db, User.Identity?.Name);
    }
}
