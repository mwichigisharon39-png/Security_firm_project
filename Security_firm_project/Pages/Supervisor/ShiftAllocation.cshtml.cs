using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;
using Security_firm_project.Data;
using Security_firm_project.Models;
using Security_firm_project.Services;

namespace Security_firm_project.Pages.Supervisor
{
    /// <summary>
    /// NAN-15 "Shift allocation": every guard allocated to the supervisor's properties with their post(s) and Day | Night | Both shift.
    /// Guards received from a guard request and not yet at a post are listed first ("New, assign shift"). All writes go through
    /// PatrolAllocation.SetPostGuardsAsync, which also raises the required headcount for received PERMANENT guards (once per guard).
    /// </summary>
    [Authorize(Roles = "Supervisor,Admin")]
    [HasPermission(PermissionKeys.RosterAssign)]
    public class ShiftAllocationModel : PageModel
    {
        private readonly Security_firm_projectContext _db;
        public ShiftAllocationModel(Security_firm_projectContext db) => _db = db;

        [BindProperty(SupportsGet = true)] public int? PropertyId { get; set; }
        public List<Property> Properties { get; set; } = new();
        public List<Row> Rows { get; set; } = new();
        public Dictionary<int, List<SecurityPost>> PostsByProperty { get; set; } = new();
        [TempData] public string? StatusMessage { get; set; }
        [TempData] public bool IsSuccess { get; set; }

        public sealed class Row
        {
            public User Guard { get; set; } = null!;
            public Property Property { get; set; } = null!;
            /// <summary>Received from a guard request and not at a post yet.</summary>
            public bool IsNew { get; set; }
            public string? NewPeriod { get; set; }
            public List<GuardsModel.PostShift> Posts { get; set; } = new();
        }

        private string Me => User.FindFirstValue(ClaimTypes.Name) ?? User.Identity?.Name ?? "Supervisor";

        public async Task OnGetAsync()
        {
            var scope = await SupervisorPortal.LoadAsync(_db, User);
            Properties = scope.Properties.OrderBy(p => p.Name).ToList();
            var props = PropertyId is int only ? Properties.Where(p => p.Id == only).ToList() : Properties;
            if (props.Count == 0) return;
            var ids = props.Select(p => p.Id).ToList();
            var org = scope.Supervisor?.OrganizationId;
            var guards = await _db.Users.AsNoTracking()
                .Where(u => u.Role == "Guard" && u.AssignedPropertyId != null && ids.Contains(u.AssignedPropertyId.Value) && (org == null || u.OrganizationId == org))
                .OrderBy(u => u.Username).ThenBy(u => u.Email).ToListAsync();
            var posts = await _db.SecurityPosts.AsNoTracking().Where(p => p.IsActive && ids.Contains(p.PropertyId)).OrderBy(p => p.SortOrder).ThenBy(p => p.Name).ToListAsync();
            PostsByProperty = posts.GroupBy(p => p.PropertyId).ToDictionary(g => g.Key, g => g.ToList());
            var map = await PatrolAllocation.PostGuardShiftMapAsync(_db, posts);
            var received = new Dictionary<int, GuardAllocationService.ReceivedGuard>();
            foreach (var p in props) foreach (var g in await GuardAllocationService.ReceivedAsync(_db, p)) received.TryAdd(g.UserId, g);
            var byId = props.ToDictionary(p => p.Id);

            Rows = guards.Select(g =>
            {
                var row = new Row { Guard = g, Property = byId[g.AssignedPropertyId!.Value] };
                foreach (var p in posts.Where(p => p.PropertyId == g.AssignedPropertyId))
                {
                    var sg = map.GetValueOrDefault(p.Id);
                    if (sg == null) continue;
                    var d = sg.Day.Contains(g.Id); var n = sg.Night.Contains(g.Id);
                    if (d || n) row.Posts.Add(new GuardsModel.PostShift { PostId = p.Id, PostName = p.Name, PostCovers = p.Shift is "Day" or "Night" ? p.Shift : "Any", Day = d, Night = n });
                }
                if (received.TryGetValue(g.Id, out var rg) && row.Posts.Count == 0) { row.IsNew = true; row.NewPeriod = rg.Period; }
                return row;
            }).OrderByDescending(r => r.IsNew).ThenBy(r => r.Property.Name).ThenBy(r => SupervisorPortal.GuardLabel(r.Guard)).ToList();
        }

        /// <summary>
        /// POST ?handler=Station: put one guard on Day, Night or Both at one post of the property they are allocated to (adds the post when
        /// they are not on it yet). Day-only / Night-only posts only take their own shift. Saves, audits and notifies the guard.
        /// </summary>
        public async Task<IActionResult> OnPostStationAsync(int guardId, int postId, string? shift)
        {
            IActionResult Back(bool ok, string msg) { StatusMessage = msg; IsSuccess = ok; return RedirectToPage(new { propertyId = PropertyId }); }
            if (shift is not ("Day" or "Night" or "Both")) return Back(false, "Choose Day, Night or Both.");
            var scope = await SupervisorPortal.LoadAsync(_db, User);
            var post = await _db.SecurityPosts.FirstOrDefaultAsync(p => p.Id == postId && p.IsActive && scope.PropertyIds.Contains(p.PropertyId));
            var property = post == null ? null : await _db.Properties.FirstOrDefaultAsync(p => p.Id == post.PropertyId);
            if (post == null || property == null || !await SupervisorScope.CanSeePropertyAsync(_db, User, property.Id))
                return Back(false, "That post is not on a property you cover.");
            var guard = await _db.Users.AsNoTracking().FirstOrDefaultAsync(u => u.Id == guardId && u.Role == "Guard" && u.OrganizationId == property.OrganizationId);
            if (guard == null || guard.AssignedPropertyId != property.Id) return Back(false, "That guard is not allocated to " + property.Name + ".");
            var name = SupervisorPortal.GuardLabel(guard);
            var wantDay = shift is "Day" or "Both"; var wantNight = shift is "Night" or "Both";
            if ((wantDay && !PatrolAllocation.Covers(post.Shift, "Day")) || (wantNight && !PatrolAllocation.Covers(post.Shift, "Night")))
                return Back(false, $"{post.Name} is a {post.Shift.ToLowerInvariant()}-only post, so {name} can only take the {post.Shift.ToLowerInvariant()} shift there.");

            var cur = (await PatrolAllocation.PostGuardShiftMapAsync(_db, new[] { post })).GetValueOrDefault(post.Id) ?? new PatrolAllocation.ShiftGuards(new List<int>(), new List<int>());
            var day = cur.Day.Where(i => i != guardId).ToList(); var night = cur.Night.Where(i => i != guardId).ToList();
            if (wantDay) day.Add(guardId);
            if (wantNight) night.Add(guardId);
            var r = await PatrolAllocation.SetPostGuardsAsync(_db, post, property, day, night, Me);
            var counted = _db.ChangeTracker.Entries<GuardShiftRequestGuard>()
                .Any(e => e.State == EntityState.Modified && e.Entity.GuardUserId == guardId && GuardAllocationService.IsCounted(e.Entity.Decision));
            var shiftText = shift == "Both" ? "day and night shifts" : shift.ToLowerInvariant() + " shift";
            AuditTrail.Add(_db, "Security Post", "Guard shift allocated", Me, $"{name} at {post.Name} ({property.Name}) for the {shiftText}: {r.Added} added, {r.Removed} removed.", "Success", property.OrganizationId, property.Id);
            await _db.SaveChangesAsync();
            if (r.Added + r.Removed == 0) return Back(r.Rejected == 0, r.Rejected > 0 ? $"{name} could not be stationed at {post.Name}." : $"{name} was already on the {shiftText} at {post.Name}.");
            return Back(true, $"{name} is now on the {shiftText} at {post.Name}." + (counted ? $" {property.Name}'s required {(shift == "Both" ? "day and night" : shift.ToLowerInvariant())} headcount went up by 1." : ""));
        }
    }
}
