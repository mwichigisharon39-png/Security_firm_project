using Microsoft.EntityFrameworkCore;
using Security_firm_project.Data;
using Security_firm_project.Models;

namespace Security_firm_project.Services
{
    /// <summary>
    /// NAN-42: one place for "is this record in the signed-in user's company". EF's FindAsync skips the global query filters,
    /// so lookups by a posted id must go through these instead. SuperAdmin and background work (no tenant) stay unrestricted;
    /// a signed-in user without a usable company claim (-1) matches nothing.
    /// </summary>
    public static class OrgScope
    {
        /// <summary>True when the property exists in the caller's company. A null/unknown id is never in scope for a company user.</summary>
        public static async Task<bool> PropertyInOrgAsync(Security_firm_projectContext db, int? propertyId)
        {
            var tenant = db.TenantOrganizationId;
            if (tenant == null) return true;
            if (propertyId is not int pid || pid <= 0 || tenant <= 0) return false;
            return await db.Properties.IgnoreQueryFilters().AsNoTracking()
                .AnyAsync(p => p.Id == pid && p.OrganizationId == tenant);
        }

        /// <summary>A Digital OB entry by id, only when its property belongs to the caller's company (tracked, ready to edit).</summary>
        public static async Task<DigitalOB?> FindObAsync(Security_firm_projectContext db, int id)
        {
            var tenant = db.TenantOrganizationId;
            return await db.DigitalOB.FirstOrDefaultAsync(o => o.Id == id
                && (tenant == null || (o.PropertyId != null && db.Properties.IgnoreQueryFilters().Any(p => p.Id == o.PropertyId && p.OrganizationId == tenant))));
        }
    }
}
