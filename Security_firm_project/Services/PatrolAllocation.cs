using Microsoft.EntityFrameworkCore;
using Security_firm_project.Data;
using Security_firm_project.Models;

namespace Security_firm_project.Services
{
    /// <summary>
    /// Guards allocated to patrol routes (PatrolRouteGuards, several per route) and stationed at security posts (SecurityPostGuards).
    /// Routes with no guard are runnable by any guard on duty at the property. PatrolRoute.AssignedGuardUserId is kept as a mirror of the
    /// first guard for one release. Nothing here saves: callers SaveChanges once.
    /// </summary>
    public static class PatrolAllocation
    {
        public const string NotifType = "PatrolAssigned";
        public const string RoutesLink = "/Guard/PatrolRoutes";
        public const string PostsLink = "/Guard/SecurityPosts";

        public record SetResult(int Added, int Removed, int Rejected);

        /// <summary>Guards tied to the property: allocated to it (User.AssignedPropertyId) or rostered on it.</summary>
        public static async Task<List<User>> TiedGuardsAsync(Security_firm_projectContext db, int orgId, int propertyId)
        {
            var rostered = await db.ShiftAssignments.AsNoTracking().Where(a => a.PropertyId == propertyId && a.OrganizationId == orgId)
                .Select(a => a.GuardUserId).Distinct().ToListAsync();
            return await db.Users.AsNoTracking()
                .Where(u => u.Role == "Guard" && u.OrganizationId == orgId && (u.AssignedPropertyId == propertyId || rostered.Contains(u.Id)))
                .OrderBy(u => u.Username).ToListAsync();
        }

        // ------------------------------------------------------------------ routes
        /// <summary>Allocated guard ids of a route (table plus the legacy mirror column).</summary>
        public static async Task<List<int>> RouteGuardIdsAsync(Security_firm_projectContext db, int routeId, int? mirror = null)
        {
            var ids = await db.PatrolRouteGuards.IgnoreQueryFilters().AsNoTracking().Where(g => g.PatrolRouteId == routeId)
                .OrderBy(g => g.Id).Select(g => g.GuardUserId).ToListAsync();
            if (mirror is int m && !ids.Contains(m)) ids.Insert(0, m);
            return ids;
        }

        /// <summary>routeId to allocated guard ids, for lists.</summary>
        public static async Task<Dictionary<int, List<int>>> RouteGuardMapAsync(Security_firm_projectContext db, IEnumerable<PatrolRoute> routes)
        {
            var list = routes.ToList();
            var ids = list.Select(r => r.Id).ToList();
            var rows = await db.PatrolRouteGuards.IgnoreQueryFilters().AsNoTracking().Where(g => ids.Contains(g.PatrolRouteId)).OrderBy(g => g.Id).ToListAsync();
            var map = list.ToDictionary(r => r.Id, r => rows.Where(g => g.PatrolRouteId == r.Id).Select(g => g.GuardUserId).ToList());
            foreach (var r in list)
                if (r.AssignedGuardUserId is int m && !map[r.Id].Contains(m)) map[r.Id].Insert(0, m);
            return map;
        }

        /// <summary>Routes this guard is allocated to.</summary>
        public static IQueryable<PatrolRoute> AssignedTo(Security_firm_projectContext db, IQueryable<PatrolRoute> q, int guardId) =>
            q.Where(r => r.AssignedGuardUserId == guardId || db.PatrolRouteGuards.Any(g => g.PatrolRouteId == r.Id && g.GuardUserId == guardId));

        /// <summary>Routes nobody is allocated to (any guard on duty at the property may run them).</summary>
        public static IQueryable<PatrolRoute> Unassigned(Security_firm_projectContext db, IQueryable<PatrolRoute> q) =>
            q.Where(r => r.AssignedGuardUserId == null && !db.PatrolRouteGuards.Any(g => g.PatrolRouteId == r.Id));

        /// <summary>Routes the guard may run: allocated to them anywhere, or unallocated at the given property.</summary>
        public static IQueryable<PatrolRoute> RunnableBy(Security_firm_projectContext db, IQueryable<PatrolRoute> q, int guardId, int? propertyId) =>
            q.Where(r => r.AssignedGuardUserId == guardId || db.PatrolRouteGuards.Any(g => g.PatrolRouteId == r.Id && g.GuardUserId == guardId)
                || (propertyId != null && r.PropertyId == propertyId && r.AssignedGuardUserId == null && !db.PatrolRouteGuards.Any(g => g.PatrolRouteId == r.Id)));

        /// <summary>True when this guard may run the route (allocated, or unallocated and at the guard's patrol property).</summary>
        public static async Task<bool> CanRunAsync(Security_firm_projectContext db, PatrolRoute route, User guard, Property? guardProperty)
        {
            var ids = await RouteGuardIdsAsync(db, route.Id, route.AssignedGuardUserId);
            if (ids.Count > 0) return ids.Contains(guard.Id);
            return guardProperty != null && route.PropertyId == guardProperty.Id;
        }

        /// <summary>
        /// Replaces the route's allocated guards. Only guards tied to the property (or already on the route, so they can be removed) are accepted.
        /// Keeps the AssignedGuardUserId mirror (first guard) and queues a bell notification for guards added or removed.
        /// </summary>
        public static async Task<SetResult> SetRouteGuardsAsync(Security_firm_projectContext db, PatrolRoute route, Property property, IEnumerable<int>? guardIds, string actor)
        {
            var tied = await TiedGuardsAsync(db, property.OrganizationId, property.Id);
            var rows = await db.PatrolRouteGuards.IgnoreQueryFilters().Where(g => g.PatrolRouteId == route.Id).ToListAsync();
            var allowed = tied.Select(t => t.Id).Concat(rows.Select(r => r.GuardUserId)).ToHashSet();
            var requested = (guardIds ?? Enumerable.Empty<int>()).Where(i => i > 0).Distinct().ToList();
            var wanted = requested.Where(allowed.Contains).ToList();
            var rejected = requested.Count - wanted.Count;

            var removed = rows.Where(r => !wanted.Contains(r.GuardUserId)).ToList();
            foreach (var r in removed) db.PatrolRouteGuards.Remove(r);
            var added = wanted.Where(id => rows.All(r => r.GuardUserId != id)).ToList();
            foreach (var id in added) db.PatrolRouteGuards.Add(new PatrolRouteGuard { PatrolRouteId = route.Id, GuardUserId = id });

            // mirror: keep the current first guard while still allocated, otherwise the first selected one
            var mirror = route.AssignedGuardUserId is int cur && wanted.Contains(cur) ? cur : wanted.Cast<int?>().FirstOrDefault();
            route.AssignedGuardUserId = mirror;

            var touched = added.Concat(removed.Select(r => r.GuardUserId)).Distinct().ToList();
            if (touched.Count > 0)
            {
                var users = await db.Users.IgnoreQueryFilters().Where(u => touched.Contains(u.Id)).ToListAsync();
                foreach (var u in users)
                {
                    if (added.Contains(u.Id))
                        GuardNotifications.Add(db, u, NotifType, $"You have been allocated to patrol route \"{route.Name}\" at {property.Name} by {actor}.", RoutesLink);
                    else
                        GuardNotifications.Add(db, u, NotifType, $"You are no longer allocated to patrol route \"{route.Name}\" at {property.Name} ({actor}).", RoutesLink);
                }
            }
            return new SetResult(added.Count, removed.Count, rejected);
        }

        // ------------------------------------------------------------------ posts
        public static async Task<List<int>> PostGuardIdsAsync(Security_firm_projectContext db, int postId) =>
            await db.SecurityPostGuards.IgnoreQueryFilters().AsNoTracking().Where(g => g.SecurityPostId == postId).OrderBy(g => g.Id).Select(g => g.GuardUserId).ToListAsync();

        public static async Task<Dictionary<int, List<int>>> PostGuardMapAsync(Security_firm_projectContext db, IEnumerable<SecurityPost> posts)
        {
            var ids = posts.Select(p => p.Id).ToList();
            var rows = await db.SecurityPostGuards.IgnoreQueryFilters().AsNoTracking().Where(g => ids.Contains(g.SecurityPostId)).OrderBy(g => g.Id).ToListAsync();
            return ids.ToDictionary(i => i, i => rows.Where(g => g.SecurityPostId == i).Select(g => g.GuardUserId).ToList());
        }

        // ------------------------------------------------------------------ post guards by shift
        /// <summary>Day and night guard ids of one post.</summary>
        public record ShiftGuards(List<int> Day, List<int> Night);

        /// <summary>Does a post with this shift (Any, Day or Night) cover the given shift (Day or Night)?</summary>
        public static bool Covers(string? postShift, string shift) => postShift is not ("Day" or "Night") || postShift == shift;

        /// <summary>Shifts a stored row stands for: its own shift, or (NULL, older rows) the post's shift, both when the post is Any.</summary>
        private static string[] RowShifts(SecurityPostGuard g, string? postShift) =>
            g.Shift is "Day" or "Night" ? new[] { g.Shift } : postShift == "Day" ? new[] { "Day" } : postShift == "Night" ? new[] { "Night" } : new[] { "Day", "Night" };

        public static string ShiftText(IEnumerable<string> shifts)
        {
            var s = shifts.Distinct().ToList();
            return s.Count >= 2 ? "day and night shifts" : s.Count == 1 ? s[0].ToLowerInvariant() + " shift" : "no shift";
        }

        /// <summary>postId to its day and night guards (only shifts the post covers).</summary>
        public static async Task<Dictionary<int, ShiftGuards>> PostGuardShiftMapAsync(Security_firm_projectContext db, IEnumerable<SecurityPost> posts)
        {
            var list = posts.ToList();
            var ids = list.Select(p => p.Id).ToList();
            var rows = await db.SecurityPostGuards.IgnoreQueryFilters().AsNoTracking().Where(g => ids.Contains(g.SecurityPostId)).OrderBy(g => g.Id).ToListAsync();
            return list.ToDictionary(p => p.Id, p =>
            {
                var mine = rows.Where(g => g.SecurityPostId == p.Id).ToList();
                List<int> For(string shift) => Covers(p.Shift, shift)
                    ? mine.Where(g => RowShifts(g, p.Shift).Contains(shift)).Select(g => g.GuardUserId).Distinct().ToList() : new List<int>();
                return new ShiftGuards(For("Day"), For("Night"));
            });
        }

        /// <summary>Replaces the guards stationed at a post, per shift (tied guards only, or guards already on it). A Day post takes only the day list, a Night post only the night list, an Any post both.</summary>
        public static async Task<SetResult> SetPostGuardsAsync(Security_firm_projectContext db, SecurityPost post, Property property, IEnumerable<int>? dayGuardIds, IEnumerable<int>? nightGuardIds, string actor)
        {
            var tied = await TiedGuardsAsync(db, property.OrganizationId, property.Id);
            var rows = await db.SecurityPostGuards.IgnoreQueryFilters().Where(g => g.SecurityPostId == post.Id).ToListAsync();
            var allowed = tied.Select(t => t.Id).Concat(rows.Select(r => r.GuardUserId)).ToHashSet();
            var reqDay = (dayGuardIds ?? Enumerable.Empty<int>()).Where(i => i > 0).Distinct().ToList();
            var reqNight = (nightGuardIds ?? Enumerable.Empty<int>()).Where(i => i > 0).Distinct().ToList();
            var rejected = reqDay.Concat(reqNight).Where(i => !allowed.Contains(i)).Distinct().Count();

            var desired = new HashSet<(int Guard, string Shift)>();
            if (Covers(post.Shift, "Day")) foreach (var id in reqDay.Where(allowed.Contains)) desired.Add((id, "Day"));
            if (Covers(post.Shift, "Night")) foreach (var id in reqNight.Where(allowed.Contains)) desired.Add((id, "Night"));

            var existing = new HashSet<(int Guard, string Shift)>();
            foreach (var r in rows) foreach (var s in RowShifts(r, post.Shift)) existing.Add((r.GuardUserId, s));

            // Explicit rows stay when still wanted; older NULL rows are replaced by explicit Day/Night rows.
            var kept = new HashSet<(int, string)>();
            foreach (var r in rows)
            {
                if (r.Shift is "Day" or "Night" && desired.Contains((r.GuardUserId, r.Shift))) kept.Add((r.GuardUserId, r.Shift));
                else db.SecurityPostGuards.Remove(r);
            }
            foreach (var d in desired.Where(d => !kept.Contains(d)))
                db.SecurityPostGuards.Add(new SecurityPostGuard { SecurityPostId = post.Id, GuardUserId = d.Guard, Shift = d.Shift });

            var addedPairs = desired.Where(d => !existing.Contains(d)).ToList();
            var removedPairs = existing.Where(e => !desired.Contains(e)).ToList();
            var touched = addedPairs.Select(x => x.Guard).Concat(removedPairs.Select(x => x.Guard)).Distinct().ToList();
            if (touched.Count > 0)
            {
                var users = await db.Users.IgnoreQueryFilters().Where(u => touched.Contains(u.Id)).ToListAsync();
                foreach (var u in users)
                {
                    var add = addedPairs.Where(x => x.Guard == u.Id).Select(x => x.Shift).ToList();
                    var rem = removedPairs.Where(x => x.Guard == u.Id).Select(x => x.Shift).ToList();
                    if (add.Count > 0)
                        GuardNotifications.Add(db, u, NotifType, $"You have been stationed at security post \"{post.Name}\" at {property.Name} for the {ShiftText(add)} by {actor}.", PostsLink);
                    if (rem.Count > 0)
                        GuardNotifications.Add(db, u, NotifType, $"You are no longer stationed at security post \"{post.Name}\" at {property.Name} for the {ShiftText(rem)} ({actor}).", PostsLink);
                }
            }
            // NAN-15: received permanent guards raise the property's required headcount the first time they get a shift here.
            if (addedPairs.Count > 0) await GuardAllocationService.CountStationedAsync(db, property, addedPairs, actor);
            return new SetResult(addedPairs.Count, removedPairs.Count, rejected);
        }

        /// <summary>Single guard list (older callers): ticked guards keep the shift(s) they already have at this post, new ones go on every shift the post covers; unticked guards are removed.</summary>
        public static async Task<SetResult> SetPostGuardsAsync(Security_firm_projectContext db, SecurityPost post, Property property, IEnumerable<int>? guardIds, string actor)
        {
            var rows = await db.SecurityPostGuards.IgnoreQueryFilters().AsNoTracking().Where(g => g.SecurityPostId == post.Id).ToListAsync();
            var day = new List<int>(); var night = new List<int>();
            foreach (var id in (guardIds ?? Enumerable.Empty<int>()).Where(i => i > 0).Distinct())
            {
                var had = rows.Where(r => r.GuardUserId == id).SelectMany(r => RowShifts(r, post.Shift)).Where(s => Covers(post.Shift, s)).ToHashSet();
                if (had.Count == 0) { had.Add("Day"); had.Add("Night"); }
                if (had.Contains("Day")) day.Add(id);
                if (had.Contains("Night")) night.Add(id);
            }
            return await SetPostGuardsAsync(db, post, property, day, night, actor);
        }

        /// <summary>postId to "Day shift" / "Night shift" / "Day and night shifts", for the posts a guard is stationed at.</summary>
        public static async Task<Dictionary<int, string>> PostShiftLabelsForGuardAsync(Security_firm_projectContext db, User guard)
        {
            var rows = await db.SecurityPostGuards.IgnoreQueryFilters().AsNoTracking().Include(g => g.SecurityPost).Where(g => g.GuardUserId == guard.Id).ToListAsync();
            return rows.GroupBy(g => g.SecurityPostId).ToDictionary(g => g.Key, g =>
            {
                var postShift = g.First().SecurityPost?.Shift;
                var shifts = g.SelectMany(r => RowShifts(r, postShift)).Where(s => Covers(postShift, s)).Distinct().OrderBy(s => s == "Day" ? 0 : 1).ToList();
                var t = ShiftText(shifts);
                return char.ToUpperInvariant(t[0]) + t[1..];
            });
        }
        /// <summary>Active posts the guard is stationed at.</summary>
        public static async Task<List<SecurityPost>> PostsForGuardAsync(Security_firm_projectContext db, User guard) =>
            await db.SecurityPosts.AsNoTracking().Include(p => p.Property)
                .Where(p => p.IsActive && db.SecurityPostGuards.Any(g => g.SecurityPostId == p.Id && g.GuardUserId == guard.Id))
                .OrderBy(p => p.Property!.Name).ThenBy(p => p.SortOrder).ThenBy(p => p.Name).ToListAsync();
    }
}