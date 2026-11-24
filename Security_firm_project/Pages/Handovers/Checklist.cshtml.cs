using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;
using Security_firm_project.Data;
using Security_firm_project.Models;
using Security_firm_project.Services;

namespace Security_firm_project.Pages.Handovers
{
    /// <summary>Company admin: the default handover checklist and each property's own list (one item per line, e.g. "Gate keys x2").</summary>
    [Authorize(Roles = "Admin,SuperAdmin")]
    public class ChecklistModel : PageModel
    {
        private readonly Security_firm_projectContext _db;
        public ChecklistModel(Security_firm_projectContext db) { _db = db; }

        [BindProperty(SupportsGet = true)] public int? PropertyId { get; set; }
        [BindProperty(SupportsGet = true)] public int? PostId { get; set; }
        [BindProperty] public string? ItemsText { get; set; }
        public SecurityPost? Post { get; set; }
        public List<SecurityPost> Posts { get; set; } = new();
        public Dictionary<int, int> PostCounts { get; set; } = new();
        public string PostFallbackText { get; set; } = "";
        public Property? Property { get; set; }
        public List<Property> Properties { get; set; } = new();
        public string DefaultText { get; set; } = "";
        public bool UsingDefault { get; set; }
        public Dictionary<int, int> PropertyCounts { get; set; } = new();
        [TempData] public string? StatusMessage { get; set; }
        private int OrgId => ShiftResolver.OrgIdOf(User);

        public async Task<IActionResult> OnGetAsync() { await LoadAsync(); return Property == null && PropertyId != null ? NotFound() : Page(); }

        public async Task<IActionResult> OnPostAsync()
        {
            var posted = Request.Form["ItemsText"].ToString();
            await LoadAsync();
            if (PropertyId != null && Property == null) return NotFound();
            if (PostId != null && Post == null) return NotFound();
            if (Post != null)
            {
                var np = await ShiftHandoverService.SaveItemsAsync(_db, OrgId, PropertyId, posted, Post.Id);
                StatusMessage = np == 0 ? $"{Post.Name} now uses the property checklist." : $"{Post.Name} checklist saved ({np} items).";
                return RedirectToPage(new { propertyId = PropertyId, postId = PostId });
            }
            var n = await ShiftHandoverService.SaveItemsAsync(_db, OrgId, PropertyId, posted);
            StatusMessage = PropertyId == null ? $"Company default checklist saved ({n} items)."
                : n == 0 ? $"{Property!.Name} now uses the company default checklist." : $"{Property!.Name} checklist saved ({n} items).";
            return RedirectToPage(new { propertyId = PropertyId });
        }

        private async Task LoadAsync()
        {
            Properties = await _db.Properties.Where(s => s.OrganizationId == OrgId).OrderBy(s => s.Name).ToListAsync();
            PropertyCounts = await _db.PropertyHandoverItems.Where(i => i.OrganizationId == OrgId && i.PropertyId != null && i.IsActive)
                .GroupBy(i => i.PropertyId!.Value).Select(g => new { g.Key, C = g.Count() }).ToDictionaryAsync(x => x.Key, x => x.C);
            var def = await ShiftHandoverService.OrgDefaultItemsAsync(_db, OrgId);
            DefaultText = def.Count > 0 ? ShiftHandoverService.ItemsText(def) : string.Join("\n", ShiftHandoverService.BuiltInItems);
            if (PropertyId is int sid)
            {
                Property = Properties.FirstOrDefault(s => s.Id == sid);
                var own = await ShiftHandoverService.PropertyItemsAsync(_db, OrgId, sid);
                UsingDefault = own.Count == 0;
                Posts = await _db.SecurityPosts.Where(p => p.PropertyId == sid && p.IsActive).OrderBy(p => p.SortOrder).ThenBy(p => p.Name).ToListAsync();
                PostCounts = await _db.PropertyHandoverItems.Where(i => i.OrganizationId == OrgId && i.SecurityPostId != null && i.IsActive)
                    .GroupBy(i => i.SecurityPostId!.Value).Select(g => new { g.Key, C = g.Count() }).ToDictionaryAsync(x => x.Key, x => x.C);
                if (PostId is int pid)
                {
                    Post = Posts.FirstOrDefault(p => p.Id == pid);
                    if (Post != null)
                    {
                        var postItems = await ShiftHandoverService.PostItemsAsync(_db, OrgId, pid);
                        UsingDefault = postItems.Count == 0;
                        PostFallbackText = own.Count > 0 ? ShiftHandoverService.ItemsText(own) : DefaultText;
                        ItemsText ??= postItems.Count > 0 ? ShiftHandoverService.ItemsText(postItems) : "";
                        return;
                    }
                }
                ItemsText ??= own.Count > 0 ? ShiftHandoverService.ItemsText(own) : "";
            }
            else ItemsText ??= DefaultText;
        }
    }
}
