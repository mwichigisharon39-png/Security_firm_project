using Microsoft.EntityFrameworkCore;
using Security_firm_project.Data;
using Security_firm_project.Models;

namespace Security_firm_project.Services
{
    /// <summary>
    /// A property needs a type and sub type. Properties created outside the Ops "New property" form (the Admin
    /// Zones page, the property pages, converted legacy sites) get the organisation's "Unclassified / General"
    /// pair, which is created on first use. Ops can reclassify the property afterwards.
    /// </summary>
    public static class PropertyDefaults
    {
        public const string TypeName = "Unclassified";
        public const string SubTypeName = "General";

        public static async Task<(int TypeId, int SubTypeId)> EnsureTypeAsync(Security_firm_projectContext db, int orgId)
        {
            var type = await db.PropertyTypes.IgnoreQueryFilters()
                .FirstOrDefaultAsync(t => t.OrganizationId == orgId && t.Name == TypeName);
            if (type == null)
            {
                type = new PropertyType { OrganizationId = orgId, Name = TypeName };
                db.PropertyTypes.Add(type);
                await db.SaveChangesAsync();
            }
            var sub = await db.PropertySubTypes.IgnoreQueryFilters()
                .FirstOrDefaultAsync(s => s.OrganizationId == orgId && s.PropertyTypeId == type.Id && s.Name == SubTypeName);
            if (sub == null)
            {
                sub = new PropertySubType { OrganizationId = orgId, PropertyTypeId = type.Id, Name = SubTypeName, IsActive = true };
                db.PropertySubTypes.Add(sub);
                await db.SaveChangesAsync();
            }
            return (type.Id, sub.Id);
        }
    }
}
