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
    /// Guards allocated to the supervisor's properties, with masked next-of-kin (pop-up per guard, reveal reuses
    /// Guard Details' RevealNok), a Day/Night badge (today's roster first, then post stationing) and a
    /// Day | Night | Both toggle per stationed post that writes SecurityPostGuard.Shift.
    /// </summary>
    [Authorize(Roles = "Supervisor,Admin")]
    public class GuardsModel : PageModel
    {
        private readonly Security_firm_projectContext _db;
        public GuardsModel(Security_firm_projectContext db) => _db = db;

        public List<Row> Rows { get; set; } = new();
        [TempData] public string? StatusMessage { get; set; }
        [TempData] public bool IsSuccess { get; set; }

        public sealed class Row
        {
            public User Guard { get; set; } = null!;
            public string? PropertyName { get; set; }
            public bool OnDuty { get; set; }
            public GuardNextOfKin? Kin { get; set; }
            public string Key { get; set; } = "";
            /// <summary>Posts on the supervisor's properties this guard is stationed at, with the shifts held there.</summary>
            public List<PostShift> Posts { get; set; } = new();
            /// <summary>"Day", "Night", "Both" or null (unassigned).</summary>
            public string? Shift { get; set; }
            /// <summary>"roster" when the badge comes from today's roster, "post" when from stationing.</summary>
            public string? ShiftSource { get; set; }
            public string? ShiftDetail { get; set; }
        }

        public sealed class PostShift
        {
            public int PostId { get; set; }
            public string PostName { get; set; } = "";
            /// <summary>The post's own shift: Any, Day or Night.</summary>
            public string PostCovers { get; set; } = "Any";
            public bool Day { get; set; }
            public bool Night { get; set; }
            public string Current => Day && Night ? "Both" : Day ? "Day" : Night ? "Night" : "";
        }

        public async Task OnGetAsync()
        {
            var scope = await SupervisorPortal.LoadAsync(_db, User);
            if (scope.PropertyIds.Count == 0) return;
            var ids = scope.PropertyIds;
            var guards = await _db.Users.AsNoTracking()
                .Where(u => u.Role == "Guard" && u.AssignedPropertyId != null && ids.Contains(u.AssignedPropertyId.Value))
                .OrderBy(u => u.Username).ThenBy(u => u.Email).ToListAsync();
            var org = scope.Supervisor?.OrganizationId;
            if (org != null) guards = guards.Where(g => g.OrganizationId == org).ToList();
            var gids = guards.Select(g => g.Id).ToList();
            var kin = await _db.GuardNextOfKin.AsNoTracking().Where(k => gids.Contains(k.UserId)).ToListAsync();
            var open = await _db.Attendance.AsNoTracking()
                .Where(a => a.CheckOutTimestamp == null && a.Timestamp >= OnDuty.HardCutUtc() && (a.ExtendedUntilUtc ?? a.PlannedEndUtc ?? a.Timestamp.AddHours(OnDuty.FallbackShiftHours)) >= OnDuty.GraceCutUtc() && a.PropertyId != null && ids.Contains(a.PropertyId.Value))
                .Select(a => a.GuardId).ToListAsync();
            var names = scope.Properties.ToDictionary(p => p.Id, p => p.Name);

            // Post stationing on the supervisor's properties (same shift rules as PatrolAllocation.PostGuardShiftMapAsync).
            var posts = await _db.SecurityPosts.AsNoTracking()
                .Where(p => p.IsActive && ids.Contains(p.PropertyId)).ToListAsync();
            var shiftMap = await PatrolAllocation.PostGuardShiftMapAsync(_db, posts);

            // Today's roster (EAT) at the supervisor's properties.
            var today = KenyaTime.Today();
            var roster = await _db.ShiftAssignments.AsNoTracking()
                .Where(a => gids.Contains(a.GuardUserId) && a.Date == today && ids.Contains(a.PropertyId)).ToListAsync();

            Rows = guards.Select(g =>
            {
                var row = new Row
                {
                    Guard = g,
                    PropertyName = g.AssignedPropertyId is int pid && names.TryGetValue(pid, out var n) ? n : null,
                    OnDuty = open.Any(id => SupervisorPortal.MatchesGuard(g, id)),
                    Kin = kin.FirstOrDefault(k => k.UserId == g.Id),
                    Key = g.Username ?? g.Email ?? g.Id.ToString()
                };
                foreach (var p in posts.OrderBy(p => p.SortOrder).ThenBy(p => p.Name))
                {
                    var sg = shiftMap.GetValueOrDefault(p.Id);
                    if (sg == null) continue;
                    var d = sg.Day.Contains(g.Id); var nt = sg.Night.Contains(g.Id);
                    if (!d && !nt) continue;
                    var pName = names.TryGetValue(p.PropertyId, out var pn) && p.PropertyId != g.AssignedPropertyId ? $"{p.Name} ({pn})" : p.Name;
                    row.Posts.Add(new PostShift { PostId = p.Id, PostName = pName, PostCovers = p.Shift is "Day" or "Night" ? p.Shift : "Any", Day = d, Night = nt });
                }

                var mine = roster.Where(a => a.GuardUserId == g.Id).ToList();
                if (mine.Count > 0)
                {
                    var kinds = mine.Select(a => KindOf(a.ShiftName, a.StartTime, a.EndTime)).Distinct().ToList();
                    row.Shift = kinds.Count > 1 ? "Both" : kinds[0];
                    row.ShiftSource = "roster";
                    row.ShiftDetail = "Rostered today: " + string.Join(", ", mine.Select(a => $"{a.ShiftName} {a.StartTime:hh\\:mm}–{a.EndTime:hh\\:mm}"));
                }
                else if (row.Posts.Count > 0)
                {
                    var d = row.Posts.Any(p => p.Day); var nt = row.Posts.Any(p => p.Night);
                    row.Shift = d && nt ? "Both" : d ? "Day" : "Night";
                    row.ShiftSource = "post";
                    row.ShiftDetail = "Regular shift at " + string.Join(", ", row.Posts.Select(p => p.PostName));
                }
                return row;
            }).ToList();
        }

        /// <summary>Day/Night for a roster row: the name when it says so, else the start time (04:00–16:00 = Day).</summary>
        private static string KindOf(string? name, TimeSpan start, TimeSpan end)
        {
            var byName = ShiftKind.FromName(name);
            if (byName != null) return byName;
            return start >= TimeSpan.FromHours(4) && start < TimeSpan.FromHours(16) ? ShiftKind.Day : ShiftKind.Night;
        }

        /// <summary>
        /// POST ?handler=Shift: set one guard's regular shift (Day, Night or Both) at one post they are stationed at.
        /// Writes SecurityPostGuard rows through PatrolAllocation.SetPostGuardsAsync (notifies the guard); audited.
        /// A Day-only or Night-only post only takes its own shift.
        /// </summary>
        public async Task<IActionResult> OnPostShiftAsync(int postId, int guardId, string? shift)
        {
            if (shift is not ("Day" or "Night" or "Both"))
            {
                StatusMessage = "Choose Day, Night or Both."; IsSuccess = false; return RedirectToPage();
            }
            var scope = await SupervisorPortal.LoadAsync(_db, User);
            var post = await _db.SecurityPosts.FirstOrDefaultAsync(p => p.Id == postId && p.IsActive && scope.PropertyIds.Contains(p.PropertyId));
            var property = post == null ? null : await _db.Properties.FirstOrDefaultAsync(p => p.Id == post.PropertyId);
            if (post == null || property == null || !await SupervisorScope.CanSeePropertyAsync(_db, User, property.Id))
            {
                StatusMessage = "That post is not on a property you cover."; IsSuccess = false; return RedirectToPage();
            }
            var guard = await _db.Users.AsNoTracking().FirstOrDefaultAsync(u => u.Id == guardId && u.Role == "Guard");
            if (guard == null || (scope.Supervisor?.OrganizationId is int org && guard.OrganizationId != org))
            {
                StatusMessage = "Guard not found."; IsSuccess = false; return RedirectToPage();
            }
            var wantDay = shift is "Day" or "Both";
            var wantNight = shift is "Night" or "Both";
            if ((wantDay && !PatrolAllocation.Covers(post.Shift, "Day")) || (wantNight && !PatrolAllocation.Covers(post.Shift, "Night")))
            {
                StatusMessage = $"{post.Name} is a {post.Shift.ToLowerInvariant()}-only post, so {SupervisorPortal.GuardLabel(guard)} can only take the {post.Shift.ToLowerInvariant()} shift there.";
                IsSuccess = false; return RedirectToPage();
            }

            var current = (await PatrolAllocation.PostGuardShiftMapAsync(_db, new[] { post })).GetValueOrDefault(post.Id)
                          ?? new PatrolAllocation.ShiftGuards(new List<int>(), new List<int>());
            if (!current.Day.Contains(guardId) && !current.Night.Contains(guardId))
            {
                StatusMessage = $"{SupervisorPortal.GuardLabel(guard)} is not stationed at {post.Name}. Station them on Security posts first."; IsSuccess = false; return RedirectToPage();
            }
            var day = current.Day.Where(i => i != guardId).ToList();
            var night = current.Night.Where(i => i != guardId).ToList();
            if (wantDay) day.Add(guardId);
            if (wantNight) night.Add(guardId);

            var actor = User.Identity?.Name ?? "Supervisor";
            var r = await PatrolAllocation.SetPostGuardsAsync(_db, post, property, day, night, actor);
            AuditTrail.Add(_db, "Security Post", "Guard shift updated", actor,
                $"{SupervisorPortal.GuardLabel(guard)} at {post.Name} ({property.Name}) set to {(shift == "Both" ? "day and night shifts" : shift.ToLowerInvariant() + " shift")}: {r.Added} added, {r.Removed} removed.",
                "Success", property.OrganizationId, property.Id);
            await _db.SaveChangesAsync();
            StatusMessage = r.Added + r.Removed == 0
                ? $"{SupervisorPortal.GuardLabel(guard)} was already on that shift at {post.Name}."
                : $"{SupervisorPortal.GuardLabel(guard)} is now on the {(shift == "Both" ? "day and night shifts" : shift.ToLowerInvariant() + " shift")} at {post.Name}.";
            IsSuccess = true;
            return RedirectToPage();
        }
    }
}
