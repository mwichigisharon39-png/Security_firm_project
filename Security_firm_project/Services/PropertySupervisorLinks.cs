using Microsoft.EntityFrameworkCore;
using Security_firm_project.Data;
using Security_firm_project.Models;

namespace Security_firm_project.Services
{
    /// <summary>
    /// Reads of the PropertySupervisors table (the source of truth for "who is in charge of which property").
    /// MAIN = IsMain row (mirrored to Properties.SupervisorUserId); everyone else is COVERING. The column
    /// Properties.SupervisorUserId is still honoured as a safety net for one release (it is kept in step by
    /// Security_firm_projectContext.SyncPropertySupervisorsAsync and SupervisorManagement).
    /// All reads here ignore tenant query filters; callers scope by organisation themselves.
    /// </summary>
    public static class PropertySupervisorLinks
    {
        /// <summary>Supervisor user ids (main + covering) linked to a property.</summary>
        public static async Task<List<int>> SupervisorIdsAsync(Security_firm_projectContext db, int propertyId)
        {
            var ids = await db.PropertySupervisors.IgnoreQueryFilters().AsNoTracking()
                .Where(x => x.PropertyId == propertyId).Select(x => x.SupervisorUserId).ToListAsync();
            var main = await db.Properties.IgnoreQueryFilters().AsNoTracking()
                .Where(p => p.Id == propertyId && p.SupervisorUserId != null).Select(p => p.SupervisorUserId!.Value).FirstOrDefaultAsync();
            if (main != 0 && !ids.Contains(main)) ids.Add(main);
            return ids;
        }

        /// <summary>Property ids (main + covering) a supervisor is linked to.</summary>
        public static async Task<List<int>> PropertyIdsAsync(Security_firm_projectContext db, int supervisorUserId)
        {
            var ids = await db.PropertySupervisors.IgnoreQueryFilters().AsNoTracking()
                .Where(x => x.SupervisorUserId == supervisorUserId).Select(x => x.PropertyId).ToListAsync();
            var main = await db.Properties.IgnoreQueryFilters().AsNoTracking()
                .Where(p => p.SupervisorUserId == supervisorUserId).Select(p => p.Id).ToListAsync();
            foreach (var m in main) if (!ids.Contains(m)) ids.Add(m);
            return ids;
        }

        /// <summary>Supervisor ids linked to any of the given properties.</summary>
        public static async Task<List<int>> SupervisorIdsAsync(Security_firm_projectContext db, ICollection<int> propertyIds)
        {
            if (propertyIds.Count == 0) return new();
            var ids = await db.PropertySupervisors.IgnoreQueryFilters().AsNoTracking()
                .Where(x => propertyIds.Contains(x.PropertyId)).Select(x => x.SupervisorUserId).ToListAsync();
            var main = await db.Properties.IgnoreQueryFilters().AsNoTracking()
                .Where(p => propertyIds.Contains(p.Id) && p.SupervisorUserId != null).Select(p => p.SupervisorUserId!.Value).ToListAsync();
            return ids.Concat(main).Distinct().ToList();
        }

        /// <summary>Synchronous variant of <see cref="PropertyIdsAsync"/> (a few older helpers are synchronous).</summary>
        public static List<int> PropertyIds(Security_firm_projectContext db, int supervisorUserId)
        {
            var ids = db.PropertySupervisors.IgnoreQueryFilters().AsNoTracking()
                .Where(x => x.SupervisorUserId == supervisorUserId).Select(x => x.PropertyId).ToList();
            foreach (var m in db.Properties.IgnoreQueryFilters().AsNoTracking().Where(p => p.SupervisorUserId == supervisorUserId).Select(p => p.Id).ToList())
                if (!ids.Contains(m)) ids.Add(m);
            return ids;
        }

        /// <summary>Synchronous variant of <see cref="SupervisorIdsAsync(Security_firm_projectContext,int)"/>.</summary>
        public static List<int> SupervisorIds(Security_firm_projectContext db, int propertyId)
        {
            var ids = db.PropertySupervisors.IgnoreQueryFilters().AsNoTracking()
                .Where(x => x.PropertyId == propertyId).Select(x => x.SupervisorUserId).ToList();
            var main = db.Properties.IgnoreQueryFilters().AsNoTracking()
                .Where(p => p.Id == propertyId && p.SupervisorUserId != null).Select(p => p.SupervisorUserId!.Value).FirstOrDefault();
            if (main != 0 && !ids.Contains(main)) ids.Add(main);
            return ids;
        }
    }
}