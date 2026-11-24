using Microsoft.EntityFrameworkCore;
using Security_firm_project.Data;
using Security_firm_project.Models;

namespace Security_firm_project.Services
{
    /// <summary>
    /// Security posts and patrol checkpoints are created separately. The only thing left of the old "a checkpoint can also be a security post"
    /// coupling is the optional, read-only SecurityPost.PatrolCheckpointId reference ("Located at checkpoint") on rows that were linked before.
    /// No new links are made; a post can be unlinked; deleting a checkpoint clears the link (the foreign key needs it). Nothing here saves.
    /// </summary>
    public static class PatrolPostLinks
    {
        public static string NormalizeShift(string? shift) => shift is "Day" or "Night" ? shift : "Any";

        /// <summary>One route a checkpoint is on, for the route chips: stop number, shift and how many guards are allocated.</summary>
        public sealed record RouteChip(int RouteId, string Name, int Stop, string Shift, int Guards, bool Active);

        public static Task<SecurityPost?> LinkedPostAsync(Security_firm_projectContext db, int checkpointId) =>
            db.SecurityPosts.IgnoreQueryFilters().FirstOrDefaultAsync(p => p.PatrolCheckpointId == checkpointId);

        /// <summary>Checkpoint is being deleted: clear the legacy link (the foreign key must be cleared first). The post is left as it is.</summary>
        public static async Task DeletedAsync(Security_firm_projectContext db, PatrolCheckpoint cp)
        {
            var post = await LinkedPostAsync(db, cp.Id);
            if (post != null) post.PatrolCheckpointId = null;
        }

        /// <summary>Clears a post's legacy "Located at checkpoint" reference. Returns false when the post had none.</summary>
        public static bool Unlink(SecurityPost post)
        {
            if (post.PatrolCheckpointId == null) return false;
            post.PatrolCheckpointId = null;
            return true;
        }

        /// <summary>Linked post by checkpoint id (active or not), for the legacy chip and QR labels.</summary>
        public static async Task<Dictionary<int, SecurityPost>> PostsByCheckpointAsync(Security_firm_projectContext db, IEnumerable<int> checkpointIds)
        {
            var ids = checkpointIds.ToList();
            if (ids.Count == 0) return new();
            var posts = await db.SecurityPosts.IgnoreQueryFilters().AsNoTracking().Where(p => p.PatrolCheckpointId != null && ids.Contains(p.PatrolCheckpointId.Value)).ToListAsync();
            return posts.ToDictionary(p => p.PatrolCheckpointId!.Value);
        }

        /// <summary>For each checkpoint id: the routes it is on (every id has an entry; empty = not on any route).</summary>
        public static async Task<Dictionary<int, List<RouteChip>>> RouteChipsAsync(Security_firm_projectContext db, IEnumerable<int> checkpointIds)
        {
            var ids = checkpointIds.Distinct().ToList();
            var map = ids.ToDictionary(i => i, _ => new List<RouteChip>());
            if (ids.Count == 0) return map;
            var links = await db.PatrolRouteCheckpoints.AsNoTracking()
                .Where(l => ids.Contains(l.PatrolCheckpointId))
                .Select(l => new { l.PatrolCheckpointId, l.PatrolRouteId, l.Order }).ToListAsync();
            if (links.Count == 0) return map;
            var routeIds = links.Select(l => l.PatrolRouteId).Distinct().ToList();
            var routes = await db.PatrolRoutes.IgnoreQueryFilters().AsNoTracking().Where(r => routeIds.Contains(r.Id)).ToListAsync();
            var defIds = routes.Where(r => r.ShiftDefinitionId != null).Select(r => r.ShiftDefinitionId!.Value).Distinct().ToList();
            var defNames = defIds.Count == 0 ? new Dictionary<int, string>()
                : await db.ShiftDefinitions.IgnoreQueryFilters().AsNoTracking().Where(d => defIds.Contains(d.Id)).ToDictionaryAsync(d => d.Id, d => d.ShiftName);
            var guardCounts = await db.PatrolRouteGuards.IgnoreQueryFilters().AsNoTracking().Where(g => routeIds.Contains(g.PatrolRouteId))
                .GroupBy(g => g.PatrolRouteId).Select(g => new { g.Key, N = g.Count() }).ToDictionaryAsync(x => x.Key, x => x.N);
            var byId = routes.ToDictionary(r => r.Id);
            foreach (var l in links.OrderBy(l => l.Order))
            {
                if (!byId.TryGetValue(l.PatrolRouteId, out var r)) continue;
                var shift = r.ShiftDefinitionId is int d && defNames.TryGetValue(d, out var dn) ? dn : (r.Shift is "Day" or "Night" ? r.Shift : "Any shift");
                map[l.PatrolCheckpointId].Add(new RouteChip(r.Id, r.Name, l.Order, shift, guardCounts.GetValueOrDefault(r.Id), r.IsActive));
            }
            return map;
        }

        /// <summary>Optional "add to route(s)" on the checkpoint form: appends the checkpoint as the last stop of each chosen route of its property. Add only; nothing is removed here. cp.Id must be &gt; 0. Returns how many routes it was added to.</summary>
        public static async Task<int> AddToRoutesAsync(Security_firm_projectContext db, PatrolCheckpoint cp, IEnumerable<int>? routeIds)
        {
            var ids = (routeIds ?? Array.Empty<int>()).Distinct().ToList();
            if (ids.Count == 0 || cp.Id <= 0) return 0;
            var routes = await db.PatrolRoutes.Where(r => ids.Contains(r.Id) && r.PropertyId == cp.PropertyId).Select(r => r.Id).ToListAsync();
            var added = 0;
            foreach (var rid in routes)
            {
                var existing = await db.PatrolRouteCheckpoints.Where(l => l.PatrolRouteId == rid).Select(l => new { l.PatrolCheckpointId, l.Order }).ToListAsync();
                if (existing.Any(e => e.PatrolCheckpointId == cp.Id)) continue;
                db.PatrolRouteCheckpoints.Add(new PatrolRouteCheckpoint { PatrolRouteId = rid, PatrolCheckpointId = cp.Id, Order = existing.Count == 0 ? 1 : existing.Max(e => e.Order) + 1 });
                added++;
            }
            return added;
        }
    }
}