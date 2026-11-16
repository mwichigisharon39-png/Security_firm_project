using Microsoft.EntityFrameworkCore;
using Security_firm_project.Data;
using Security_firm_project.Models;

namespace Security_firm_project.Services
{
    /// <summary>
    /// Region / zone / property / site lists for Ops filter bars, always scoped to one organisation.
    /// Shared by the Ops Complaints and Inspections pages.
    /// </summary>
    public sealed class OpsScopeLookups
    {
        public List<Region> Regions { get; set; } = new();
        public List<Zone> Zones { get; set; } = new();
        public List<Property> Properties { get; set; } = new();
        public List<Site> Sites { get; set; } = new();

        public static async Task<OpsScopeLookups> LoadAsync(Security_firm_projectContext db, int orgId) => new()
        {
            Regions = await db.Regions.AsNoTracking().Where(r => r.OrganizationId == orgId).OrderBy(r => r.Name).ToListAsync(),
            Zones = await db.Zones.AsNoTracking().Where(z => z.OrganizationId == orgId).OrderBy(z => z.Name).ToListAsync(),
            Properties = await db.Properties.AsNoTracking().Where(p => p.OrganizationId == orgId).OrderBy(p => p.Name).ToListAsync(),
            Sites = await db.Site.AsNoTracking().Include(s => s.Zone).ThenInclude(z => z!.Region).Include(s => s.Property)
                .Where(s => s.OrganizationId == orgId).OrderBy(s => s.Name).ToListAsync()
        };

        /// <summary>Monday 00:00 (EAT) of the current Kenya week.</summary>
        public static DateTime WeekStartEat()
        {
            var today = KenyaTime.Today();
            return today.AddDays(-(((int)today.DayOfWeek + 6) % 7));
        }
    }
}
