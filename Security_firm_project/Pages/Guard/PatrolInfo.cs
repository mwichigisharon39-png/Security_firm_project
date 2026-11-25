using System.Security.Claims;
using Microsoft.EntityFrameworkCore;
using Security_firm_project.Data;
using Security_firm_project.Models;
using Security_firm_project.Services;

namespace Security_firm_project.Pages.Guard
{
    /// <summary>
    /// Read-only patrol data for the signed-in guard. Routes are those allocated to this guard (PatrolRouteGuards, several guards per route) plus unallocated routes at the guard's patrol property
    /// (the same rule the Patrol/Run page uses to offer routes), so checkpoints and schedules only ever come from routes assigned to the guard.
    /// </summary>
    public class GuardPatrolData
    {
        public User? Me { get; private set; }
        public List<PatrolRoute> Routes { get; private set; } = new();
        public PatrolRound? OpenRound { get; private set; }
        /// <summary>routeId: nobody is allocated, so any guard on duty at the property may run it.</summary>
        public Dictionary<int, bool> Unallocated { get; } = new();
        /// <summary>routeId: the other guards allocated to the same route.</summary>
        public Dictionary<int, List<string>> Colleagues { get; } = new();

        public static async Task<GuardPatrolData> LoadAsync(Security_firm_projectContext db, ClaimsPrincipal principal)
        {
            var d = new GuardPatrolData();
            d.Me = await GuardIdentity.FindGuardAsync(db, principal.FindFirstValue(ClaimTypes.Name));
            var me = d.Me;
            if (me == null) return d;
            var home = await PatrolService.GuardPropertyAsync(db, me);
            var q = PatrolAllocation.RunnableBy(db, db.PatrolRoutes.AsNoTracking()
                .Include(r => r.Property)
                .Include(r => r.Checkpoints).ThenInclude(c => c.PatrolCheckpoint)
                .Where(r => r.IsActive), me.Id, home?.Id);
            if (me.OrganizationId is int org) q = q.Where(r => r.OrganizationId == org);
            d.Routes = await q.OrderBy(r => r.Name).ToListAsync();
            var map = await PatrolAllocation.RouteGuardMapAsync(db, d.Routes);
            var otherIds = map.Values.SelectMany(v => v).Where(i => i != me.Id).Distinct().ToList();
            var names = otherIds.Count == 0 ? new Dictionary<int, string>() :
                await db.Users.IgnoreQueryFilters().AsNoTracking().Where(u => otherIds.Contains(u.Id)).ToDictionaryAsync(u => u.Id, u => GuardIdentity.CanonicalId(u));
            foreach (var r in d.Routes)
            {
                d.Unallocated[r.Id] = map[r.Id].Count == 0;
                d.Colleagues[r.Id] = map[r.Id].Where(i => i != me.Id).Select(i => names.GetValueOrDefault(i, "Unknown guard")).ToList();
            }
            d.OpenRound = await PatrolScanService.OpenRoundForGuardAsync(db, me);
            return d;
        }

        /// <summary>Active checkpoints on a route, in route order.</summary>
        public static List<PatrolCheckpoint> Points(PatrolRoute r) =>
            r.Checkpoints.OrderBy(c => c.Order).ThenBy(c => c.Id)
                .Where(c => c.PatrolCheckpoint != null && c.PatrolCheckpoint.IsActive)
                .Select(c => c.PatrolCheckpoint!).ToList();
    }
}