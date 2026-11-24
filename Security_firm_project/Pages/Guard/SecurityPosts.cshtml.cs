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
    public class SecurityPostsModel : PageModel
    {
        private readonly Security_firm_projectContext _db;
        public SecurityPostsModel(Security_firm_projectContext db) => _db = db;

        public List<SecurityPost> Posts { get; set; } = new();
        public List<Property> Properties { get; set; } = new();
        public bool CanManage { get; set; }
        /// <summary>For a guard: post id to the shift(s) they are stationed for ("Day shift", "Night shift", "Day and night shifts").</summary>
        public Dictionary<int, string> MyShift { get; set; } = new();
        /// <summary>True when a guard is looking: only the posts they are stationed at are listed.</summary>
        public bool OwnPostsOnly { get; set; }
        [BindProperty] public int PropertyId { get; set; }
        [BindProperty] public string Name { get; set; } = "";
        [BindProperty] public string? Instructions { get; set; }
        [BindProperty] public string Shift { get; set; } = "Any";
        [TempData] public string? StatusMessage { get; set; }
        [TempData] public bool IsSuccess { get; set; }

        public async Task OnGetAsync() => await LoadAsync();

        public async Task<IActionResult> OnPostAsync()
        {
            if (!IsManager()) return Forbid();
            var me = await MeAsync();
            var orgId = me?.OrganizationId;
            Name = (Name ?? "").Trim();
            if (orgId == null || Name.Length == 0) { StatusMessage = "Give the post a name."; IsSuccess = false; return RedirectToPage(); }
            var property = await _db.Properties.FirstOrDefaultAsync(p => p.Id == PropertyId && p.OrganizationId == orgId);
            if (property == null) { StatusMessage = "Choose a property in your organisation."; IsSuccess = false; return RedirectToPage(); }
            var shift = Shift is "Day" or "Night" ? Shift : "Any";
            _db.SecurityPosts.Add(new SecurityPost
            {
                OrganizationId = orgId.Value,
                PropertyId = property.Id,
                Name = Name.Length > 120 ? Name[..120] : Name,
                Instructions = string.IsNullOrWhiteSpace(Instructions) ? null : Instructions.Trim()[..Math.Min(Instructions.Trim().Length, 1000)],
                Shift = shift
            });
            await _db.SaveChangesAsync();
            StatusMessage = "Security post saved.";
            IsSuccess = true;
            return RedirectToPage();
        }

        public async Task<IActionResult> OnPostRemoveAsync(int id)
        {
            if (!IsManager()) return Forbid();
            var me = await MeAsync();
            var row = me?.OrganizationId == null ? null : await _db.SecurityPosts.FirstOrDefaultAsync(p => p.Id == id && p.OrganizationId == me.OrganizationId);
            if (row != null) { row.IsActive = false; await _db.SaveChangesAsync(); StatusMessage = "Post removed."; IsSuccess = true; }
            return RedirectToPage();
        }

        private async Task LoadAsync()
        {
            CanManage = IsManager();
            var me = await MeAsync();
            if (me?.OrganizationId == null) return;
            if (CanManage && me.Role != "Guard")
            {
                Properties = await _db.Properties.AsNoTracking().Where(p => p.OrganizationId == me.OrganizationId).OrderBy(p => p.Name).ToListAsync();
                var ids = Properties.Select(p => p.Id).ToList();
                Posts = await _db.SecurityPosts.AsNoTracking().Include(p => p.Property)
                    .Where(p => p.IsActive && ids.Contains(p.PropertyId)).OrderBy(p => p.Property!.Name).ThenBy(p => p.SortOrder).ThenBy(p => p.Name).ToListAsync();
                return;
            }
            if (me.Role == "Guard")
            {
                OwnPostsOnly = true;
                Posts = await PatrolAllocation.PostsForGuardAsync(_db, me);
                MyShift = await PatrolAllocation.PostShiftLabelsForGuardAsync(_db, me);
                return;
            }
            var property = await PatrolService.GuardPropertyAsync(_db, me);
            if (property == null) return;
            Posts = await _db.SecurityPosts.AsNoTracking().Include(p => p.Property)
                .Where(p => p.PropertyId == property.Id && p.IsActive)
                .OrderBy(p => p.SortOrder).ThenBy(p => p.Name).ToListAsync();
        }

        private bool IsManager() => User.IsInRole("Admin");

        private async Task<User?> MeAsync()
        {
            if (!int.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var id)) return null;
            return await _db.Users.AsNoTracking().FirstOrDefaultAsync(u => u.Id == id);
        }
    }
}
