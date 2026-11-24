using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.EntityFrameworkCore;
using Security_firm_project.Data;
using Security_firm_project.Models;
using Security_firm_project.Services;

namespace Security_firm_project.Controllers
{
    public class OpsInspectionsVm
    {
        public List<SupervisorVisit> Visits { get; set; } = new();
        public OpsScopeLookups Lookups { get; set; } = new();
        public List<string> Supervisors { get; set; } = new();
        public string? Supervisor { get; set; }
        public int? PropertyId { get; set; }
        public int? RegionId { get; set; }
        public int? ZoneId { get; set; }
        public DateTime? From { get; set; }
        public DateTime? To { get; set; }
        /// <summary>"yes", "no" or empty.</summary>
        public string? Satisfactory { get; set; }
        public int Days { get; set; } = 7;
        public int VisitsThisWeek { get; set; }
        public int UnsatisfactoryThisWeek { get; set; }
        public List<OpsInspectionsController.PropertyLastVisit> NotInspected { get; set; } = new();
    }

    public class OpsInspectionDetailVm
    {
        public SupervisorVisit Visit { get; set; } = null!;
        public User? SupervisorUser { get; set; }
        public List<SupervisorVisit> PropertyHistory { get; set; } = new();
    }

    /// <summary>
    /// Ops portal property inspections: read-only monitoring of supervisor property visits (SupervisorVisit rows,
    /// logged by supervisors from their dashboard / SupervisorVisitPages). SupervisorId is the supervisor's
    /// login name (username, or email when there is no username). Scoped to the caller's organisation via the visit's property.
    /// </summary>
    [Authorize(Roles = "OpsAdmin,PropertyAdmin")]
    [Route("Ops")]
    public class OpsInspectionsController : Controller
    {
        public record PropertyLastVisit(Property Property, DateTime? LastVisitUtc);

        private readonly Security_firm_projectContext _db;
        public OpsInspectionsController(Security_firm_projectContext db) { _db = db; }

        private int OrgId => OpsAccess.OrgId(User);

        public override void OnActionExecuting(ActionExecutingContext context)
        {
            if (!OpsAccess.IsOpsAdmin(User))
            {
                context.Result = Redirect("/Ops/Properties");
                return;
            }
            ViewBag.OpsOrgName = OpsAccess.OrgName(User);
            ViewBag.OpsUserName = OpsAccess.Actor(User);
            ViewBag.OpsRole = "Operations Admin";
            ViewBag.OpsNav = "inspections";
            base.OnActionExecuting(context);
        }

        private IQueryable<SupervisorVisit> OrgVisits(int orgId) =>
            _db.Supervisorvisits.Include(v => v.Property).ThenInclude(s => s!.Zone).ThenInclude(z => z!.Region)
                .Where(v => v.Property != null && v.Property.OrganizationId == orgId);

        /// <summary>Unsatisfactory visits since Monday (EAT) of this week.</summary>
        public static Task<int> UnsatisfactoryThisWeekAsync(Security_firm_projectContext db, int orgId)
        {
            var weekUtc = PatrolService.FromEat(OpsScopeLookups.WeekStartEat());
            return db.Supervisorvisits.AsNoTracking()
                .CountAsync(v => v.Property != null && v.Property.OrganizationId == orgId && v.VisitTime >= weekUtc && !v.IsPropertySatisfactory);
        }

        /// <summary>Org properties with no supervisor visit in the last <paramref name="days"/> days, oldest first.</summary>
        public static async Task<List<PropertyLastVisit>> PropertiesNotInspectedAsync(Security_firm_projectContext db, int orgId, int days)
        {
            var sinceUtc = DateTime.UtcNow.AddDays(-days);
            var properties = await db.Properties.AsNoTracking().Include(s => s.Zone).ThenInclude(z => z!.Region)
                .Where(s => s.OrganizationId == orgId).OrderBy(s => s.Name).ToListAsync();
            var last = await db.Supervisorvisits.AsNoTracking()
                .Where(v => v.PropertyId != null && v.Property != null && v.Property.OrganizationId == orgId)
                .GroupBy(v => v.PropertyId!.Value)
                .Select(g => new { PropertyId = g.Key, Last = g.Max(v => v.VisitTime) })
                .ToDictionaryAsync(x => x.PropertyId, x => x.Last);
            return properties
                .Select(s => new PropertyLastVisit(s, last.TryGetValue(s.Id, out var t) ? t : null))
                .Where(x => x.LastVisitUtc == null || x.LastVisitUtc < sinceUtc)
                .OrderBy(x => x.LastVisitUtc ?? DateTime.MinValue).ThenBy(x => x.Property.Name)
                .ToList();
        }

        [HttpGet("Inspections")]
        public async Task<IActionResult> Index(string? supervisor, int? propertyId, int? regionId, int? zoneId,
            DateTime? from, DateTime? to, string? satisfactory, int? days)
        {
            var orgId = OrgId;
            var n = days is int d && d >= 1 && d <= 365 ? d : 7;
            var vm = new OpsInspectionsVm
            {
                Supervisor = supervisor, PropertyId = propertyId, RegionId = regionId, ZoneId = zoneId,
                From = from, To = to, Satisfactory = satisfactory, Days = n,
                Lookups = await OpsScopeLookups.LoadAsync(_db, orgId)
            };

            var weekUtc = PatrolService.FromEat(OpsScopeLookups.WeekStartEat());
            var all = OrgVisits(orgId).AsNoTracking();
            vm.VisitsThisWeek = await all.CountAsync(v => v.VisitTime >= weekUtc);
            vm.UnsatisfactoryThisWeek = await all.CountAsync(v => v.VisitTime >= weekUtc && !v.IsPropertySatisfactory);
            vm.NotInspected = await PropertiesNotInspectedAsync(_db, orgId, n);

            // Supervisor filter: org supervisors' login names plus any names already on visits.
            var supUsers = await _db.Users.AsNoTracking()
                .Where(u => u.OrganizationId == orgId && u.Role == "Supervisor")
                .Select(u => u.Username ?? u.Email ?? "").ToListAsync();
            var visitNames = await all.Select(v => v.SupervisorId).Distinct().ToListAsync();
            vm.Supervisors = supUsers.Concat(visitNames).Where(x => !string.IsNullOrWhiteSpace(x))
                .Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(x => x).ToList();

            var q = all;
            if (!string.IsNullOrWhiteSpace(supervisor)) q = q.Where(v => v.SupervisorId == supervisor);
            if (propertyId is int s) q = q.Where(v => v.PropertyId == s);
            if (zoneId is int z) q = q.Where(v => v.Property!.ZoneId == z);
            if (regionId is int r) q = q.Where(v => v.Property!.Zone != null && v.Property.Zone.RegionId == r);
            if (from is DateTime f) { var fu = PatrolService.FromEat(f.Date); q = q.Where(v => v.VisitTime >= fu); }
            if (to is DateTime t) { var tu = PatrolService.FromEat(t.Date.AddDays(1)); q = q.Where(v => v.VisitTime < tu); }
            if (satisfactory == "yes") q = q.Where(v => v.IsPropertySatisfactory);
            else if (satisfactory == "no") q = q.Where(v => !v.IsPropertySatisfactory);

            vm.Visits = await q.OrderByDescending(v => v.VisitTime).Take(300).ToListAsync();
            return View(vm);
        }

        [HttpGet("Inspections/{id:int}")]
        public async Task<IActionResult> Detail(int id)
        {
            var orgId = OrgId;
            var v = await OrgVisits(orgId).AsNoTracking().FirstOrDefaultAsync(x => x.Id == id);
            if (v == null) return NotFound();
            var key = (v.SupervisorId ?? "").Trim().ToLower();
            var sup = string.IsNullOrEmpty(key) ? null : await _db.Users.AsNoTracking()
                .FirstOrDefaultAsync(u => u.OrganizationId == orgId && u.Role == "Supervisor"
                    && ((u.Username != null && u.Username.ToLower() == key) || (u.Email != null && u.Email.ToLower() == key)));
            var history = v.PropertyId == null ? new List<SupervisorVisit>() : await OrgVisits(orgId).AsNoTracking()
                .Where(x => x.PropertyId == v.PropertyId && x.Id != v.Id)
                .OrderByDescending(x => x.VisitTime).Take(10).ToListAsync();
            return View(new OpsInspectionDetailVm { Visit = v, SupervisorUser = sup, PropertyHistory = history });
        }
    }
}
