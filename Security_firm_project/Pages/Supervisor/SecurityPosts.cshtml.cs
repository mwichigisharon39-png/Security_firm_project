using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;
using Security_firm_project.Data;
using Security_firm_project.Models;
using Security_firm_project.Services;

namespace Security_firm_project.Pages.Supervisor
{
    /// <summary>Security posts on the supervisor's properties, and who is checked in there now.</summary>
    [Authorize(Roles = "Supervisor,Admin")]
    public class SecurityPostsModel : PageModel
    {
        private readonly Security_firm_projectContext _db;
        public SecurityPostsModel(Security_firm_projectContext db) => _db = db;

        public List<SecurityPost> Posts { get; set; } = new();
        public List<Property> Properties { get; set; } = new();
        public Dictionary<int, List<string>> OnDuty { get; set; } = new();
        /// <summary>propertyId to the guards tied to it (home property or rostered): the only guards that can be stationed at its posts.</summary>
        public Dictionary<int, List<User>> TiedGuards { get; set; } = new();
        /// <summary>postId to the guard ids stationed at it.</summary>
        public Dictionary<int, List<int>> PostGuards { get; set; } = new();
        /// <summary>postId to its day and night guard ids (only shifts the post covers).</summary>
        public Dictionary<int, PatrolAllocation.ShiftGuards> PostShifts { get; set; } = new();
        /// <summary>Guard id to display id, for stationed guards that are no longer tied to the property.</summary>
        public Dictionary<int, string> GuardNames { get; set; } = new();
        public Dictionary<int, string> LinkedCheckpoint { get; set; } = new();
        [BindProperty] public int PropertyId { get; set; }
        [BindProperty] public string Name { get; set; } = "";
        [BindProperty] public string? Instructions { get; set; }
        [BindProperty] public string Shift { get; set; } = "Any";
        [TempData] public string? StatusMessage { get; set; }
        [TempData] public bool IsSuccess { get; set; }

        public async Task OnGetAsync() => await LoadAsync();

        public async Task<IActionResult> OnPostAsync()
        {
            if (!User.IsInRole("Admin"))
            {
                StatusMessage = "Only a company admin can add or remove security posts.";
                IsSuccess = false;
                return RedirectToPage();
            }
            var scope = await SupervisorPortal.LoadAsync(_db, User);
            var orgId = scope.Supervisor?.OrganizationId;
            Name = (Name ?? "").Trim();
            if (orgId == null || Name.Length == 0 || !scope.PropertyIds.Contains(PropertyId))
            {
                StatusMessage = "Choose one of your properties and name the post."; IsSuccess = false; return RedirectToPage();
            }
            var shift = Shift is "Day" or "Night" ? Shift : "Any";
            var instructions = string.IsNullOrWhiteSpace(Instructions) ? null : Instructions.Trim();
            _db.SecurityPosts.Add(new SecurityPost
            {
                OrganizationId = orgId.Value,
                PropertyId = PropertyId,
                Name = Name.Length > 120 ? Name[..120] : Name,
                Instructions = instructions == null ? null : instructions[..Math.Min(instructions.Length, 1000)],
                Shift = shift
            });
            await _db.SaveChangesAsync();
            StatusMessage = "Security post saved."; IsSuccess = true;
            return RedirectToPage();
        }

        /// <summary>
        /// Assign guards to a post (several allowed), each with a shift. Admin, or a supervisor for a property they cover; tied guards only.
        /// The form posts parallel guardIds[] / shifts[] (Day, Night, Both, or empty = remove) and goes through the shift-aware
        /// PatrolAllocation.SetPostGuardsAsync. A Day-only / Night-only post keeps only its own shift. Without shifts[] (older form) the
        /// guard keeps the shifts they had, new guards take the post's shift(s).
        /// </summary>
        public async Task<IActionResult> OnPostGuardsAsync(int id, int[]? guardIds, string[]? shifts)
        {
            var scope = await SupervisorPortal.LoadAsync(_db, User);
            var post = await _db.SecurityPosts.FirstOrDefaultAsync(p => p.Id == id && p.IsActive && scope.PropertyIds.Contains(p.PropertyId));
            var property = post == null ? null : await _db.Properties.FirstOrDefaultAsync(p => p.Id == post.PropertyId);
            if (post == null || property == null || !await SupervisorScope.CanSeePropertyAsync(_db, User, property.Id))
            {
                StatusMessage = "That post is not on a property you cover."; IsSuccess = false; return RedirectToPage();
            }
            var actor = User.Identity?.Name ?? "Supervisor";
            PatrolAllocation.SetResult r;
            var skippedShift = 0;
            if (shifts != null && guardIds != null)
            {
                var day = new List<int>(); var night = new List<int>();
                for (var i = 0; i < guardIds.Length; i++)
                {
                    var gid = guardIds[i];
                    var s = i < shifts.Length ? shifts[i] : null;
                    if (gid <= 0 || s is not ("Day" or "Night" or "Both")) continue;
                    var wantDay = s is "Day" or "Both";
                    var wantNight = s is "Night" or "Both";
                    if ((wantDay && !PatrolAllocation.Covers(post.Shift, "Day")) || (wantNight && !PatrolAllocation.Covers(post.Shift, "Night"))) skippedShift++;
                    if (wantDay && PatrolAllocation.Covers(post.Shift, "Day") && !day.Contains(gid)) day.Add(gid);
                    if (wantNight && PatrolAllocation.Covers(post.Shift, "Night") && !night.Contains(gid)) night.Add(gid);
                }
                r = await PatrolAllocation.SetPostGuardsAsync(_db, post, property, day, night, actor);
            }
            else
            {
                r = await PatrolAllocation.SetPostGuardsAsync(_db, post, property, guardIds, actor);
            }
            AuditTrail.Add(_db, "Security Post", "Post guards updated", actor,
                $"{post.Name} at {property.Name}: {r.Added} added, {r.Removed} removed.", "Success", property.OrganizationId, property.Id);
            await _db.SaveChangesAsync();
            var msg = r.Rejected > 0
                ? $"Guards saved for {post.Name}. {r.Rejected} guard(s) skipped because they are not tied to {property.Name}."
                : $"Guards saved for {post.Name}.";
            if (skippedShift > 0) msg += $" {post.Name} is a {post.Shift.ToLowerInvariant()}-only post, so only the {post.Shift.ToLowerInvariant()} shift was kept.";
            StatusMessage = msg;
            IsSuccess = true;
            return RedirectToPage();
        }

        public async Task<IActionResult> OnPostRemoveAsync(int id)
        {
            if (!User.IsInRole("Admin"))
            {
                StatusMessage = "Only a company admin can add or remove security posts.";
                IsSuccess = false;
                return RedirectToPage();
            }
            var scope = await SupervisorPortal.LoadAsync(_db, User);
            var row = await _db.SecurityPosts.FirstOrDefaultAsync(p => p.Id == id && scope.PropertyIds.Contains(p.PropertyId));
            if (row != null) { row.IsActive = false; await _db.SaveChangesAsync(); StatusMessage = "Post removed."; IsSuccess = true; }
            return RedirectToPage();
        }

        private async Task LoadAsync()
        {
            var scope = await SupervisorPortal.LoadAsync(_db, User);
            Properties = scope.Properties;
            if (scope.PropertyIds.Count == 0) return;
            var ids = scope.PropertyIds;
            Posts = await _db.SecurityPosts.AsNoTracking().Include(p => p.Property)
                .Where(p => p.IsActive && ids.Contains(p.PropertyId))
                .OrderBy(p => p.Property!.Name).ThenBy(p => p.SortOrder).ThenBy(p => p.Name).ToListAsync();
            PostGuards = await PatrolAllocation.PostGuardMapAsync(_db, Posts);
            PostShifts = await PatrolAllocation.PostGuardShiftMapAsync(_db, Posts);
            var stationedIds = PostGuards.Values.SelectMany(v => v).Distinct().ToList();
            GuardNames = stationedIds.Count == 0 ? new()
                : (await _db.Users.IgnoreQueryFilters().AsNoTracking().Where(u => stationedIds.Contains(u.Id)).ToListAsync())
                    .ToDictionary(u => u.Id, u => GuardIdentity.CanonicalId(u));
            var cpIds = Posts.Where(p => p.PatrolCheckpointId != null).Select(p => p.PatrolCheckpointId!.Value).Distinct().ToList();
            LinkedCheckpoint = cpIds.Count == 0
                ? new()
                : (await _db.PatrolCheckpoints.AsNoTracking().Where(c => cpIds.Contains(c.Id)).ToListAsync())
                    .ToDictionary(c => c.Id, c => c.Name);
            foreach (var group in Posts.GroupBy(p => p.PropertyId))
            {
                var orgId = group.First().OrganizationId;
                TiedGuards[group.Key] = await PatrolAllocation.TiedGuardsAsync(_db, orgId, group.Key);
            }
            var open = await _db.Attendance.AsNoTracking()
                .Where(a => a.CheckOutTimestamp == null && a.Timestamp >= Security_firm_project.Services.OnDuty.HardCutUtc() && (a.ExtendedUntilUtc ?? a.PlannedEndUtc ?? a.Timestamp.AddHours(Security_firm_project.Services.OnDuty.FallbackShiftHours)) >= Security_firm_project.Services.OnDuty.GraceCutUtc() && a.PropertyId != null && ids.Contains(a.PropertyId.Value))
                .OrderByDescending(a => a.Timestamp).ToListAsync();
            OnDuty = open.GroupBy(a => a.PropertyId!.Value)
                .ToDictionary(g => g.Key, g => g.Select(a => a.GuardId).Distinct(StringComparer.OrdinalIgnoreCase).ToList());
        }
    }
}
