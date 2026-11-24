using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;
using Security_firm_project.Data;
using Security_firm_project.Models;
using Security_firm_project.Services;
using System.Security.Claims;

namespace Security_firm_project.Pages.Guard
{
    [Authorize(Roles = "Guard,Supervisor,Admin,OpsAdmin,Office")]
    public class AnnouncementsModel : PageModel
    {
        private readonly Security_firm_projectContext _db;
        public AnnouncementsModel(Security_firm_projectContext db) => _db = db;

        public List<Row> Rows { get; set; } = new();
        public List<Property> Properties { get; set; } = new();
        public bool CanManage { get; set; }
        [BindProperty] public string Title { get; set; } = "";
        [BindProperty] public string Body { get; set; } = "";
        [BindProperty] public int? PropertyId { get; set; }
        [TempData] public string? StatusMessage { get; set; }
        [TempData] public bool IsSuccess { get; set; }

        public sealed class Row
        {
            public Announcement Item { get; set; } = null!;
            public bool Read { get; set; }
        }

        public async Task OnGetAsync() => await LoadAsync(markRead: true);

        public async Task<IActionResult> OnPostAsync()
        {
            if (!IsManager()) return Forbid();
            var me = await MeAsync();
            Title = (Title ?? "").Trim();
            Body = (Body ?? "").Trim();
            if (me?.OrganizationId == null || Title.Length == 0 || Body.Length == 0)
            {
                StatusMessage = "A title and a message are required."; IsSuccess = false; return RedirectToPage();
            }
            int? propertyId = null;
            if (PropertyId is int pid && pid > 0)
            {
                var ok = await _db.Properties.AnyAsync(p => p.Id == pid && p.OrganizationId == me.OrganizationId);
                if (!ok) { StatusMessage = "That property is not in your organisation."; IsSuccess = false; return RedirectToPage(); }
                propertyId = pid;
            }
            _db.Announcements.Add(new Announcement
            {
                OrganizationId = me.OrganizationId.Value,
                PropertyId = propertyId,
                Title = Title.Length > 160 ? Title[..160] : Title,
                Body = Body.Length > 2000 ? Body[..2000] : Body,
                CreatedBy = me.Email ?? me.Username
            });
            AuditTrail.Add(_db, "Announcement", "Announcement posted", me.Email ?? me.Username, Title, "Success", me.OrganizationId, propertyId);
            await _db.SaveChangesAsync();
            StatusMessage = "Announcement posted.";
            IsSuccess = true;
            return RedirectToPage();
        }

        private async Task LoadAsync(bool markRead)
        {
            CanManage = IsManager();
            var me = await MeAsync();
            if (me?.OrganizationId == null) return;
            if (CanManage) Properties = await _db.Properties.AsNoTracking().Where(p => p.OrganizationId == me.OrganizationId).OrderBy(p => p.Name).ToListAsync();
            var now = DateTime.UtcNow;
            var property = me.Role == "Guard" ? await PatrolService.GuardPropertyAsync(_db, me) : null;
            var q = _db.Announcements.AsNoTracking().Include(a => a.Property)
                .Where(a => a.OrganizationId == me.OrganizationId && (a.ExpiresAt == null || a.ExpiresAt > now));
            if (me.Role == "Guard")
            {
                var pid = property?.Id;
                q = q.Where(a => a.PropertyId == null || a.PropertyId == pid);
            }
            var items = await q.OrderByDescending(a => a.CreatedAt).Take(40).ToListAsync();
            var ids = items.Select(a => a.Id).ToList();
            var read = await _db.AnnouncementReads.AsNoTracking()
                .Where(r => r.UserId == me.Id && ids.Contains(r.AnnouncementId))
                .Select(r => r.AnnouncementId).ToListAsync();
            Rows = items.Select(a => new Row { Item = a, Read = read.Contains(a.Id) }).ToList();
            if (markRead && me.Role == "Guard")
            {
                foreach (var id in ids.Where(id => !read.Contains(id)))
                    _db.AnnouncementReads.Add(new AnnouncementRead { AnnouncementId = id, UserId = me.Id });
                if (ids.Any(id => !read.Contains(id))) await _db.SaveChangesAsync();
            }
        }

        private bool IsManager() =>
            User.IsInRole("OpsAdmin") || User.IsInRole("Admin") || User.IsInRole("Supervisor") || User.IsInRole("Office");

        private async Task<User?> MeAsync()
        {
            if (!int.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var id)) return null;
            return await _db.Users.AsNoTracking().FirstOrDefaultAsync(u => u.Id == id);
        }
    }
}
