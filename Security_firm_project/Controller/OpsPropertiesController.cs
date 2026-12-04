using System.ComponentModel.DataAnnotations;
using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.EntityFrameworkCore;
using Security_firm_project.Data;
using Security_firm_project.Models;
using Security_firm_project.Services;

namespace Security_firm_project.Controllers
{
    public class OpsPropertyInput
    {
        public int Id { get; set; }

        [Required(ErrorMessage = "Property name is required.")]
        [StringLength(150)]
        public string Name { get; set; } = string.Empty;

        [Required(ErrorMessage = "Choose a property type.")]
        [Range(1, int.MaxValue, ErrorMessage = "Choose a property type.")]
        public int? PropertyTypeId { get; set; }

        [Required(ErrorMessage = "Choose a sub type.")]
        [Range(1, int.MaxValue, ErrorMessage = "Choose a sub type.")]
        public int? PropertySubTypeId { get; set; }

        [StringLength(300)]
        public string? Address { get; set; }

        public int? ClientUserId { get; set; }

        [StringLength(150)]
        public string? ContactName { get; set; }

        [StringLength(30)]
        public string? ContactPhone { get; set; }

        [StringLength(150)]
        [EmailAddress(ErrorMessage = "Contact email is not a valid email address.")]
        public string? ContactEmail { get; set; }

        public bool IsActive { get; set; } = true;

        /// <summary>Required in the UI (the DB column is nullable for older properties).</summary>
        public int? RegionId { get; set; }

        /// <summary>An existing main zone under the region, or -1 to add a new zone named <see cref="NewZoneName"/>.</summary>
        public int? ZoneId { get; set; }

        [StringLength(150)]
        public string? NewZoneName { get; set; }

        /// <summary>An existing cluster under the zone, or -1 to add a new cluster named <see cref="NewClusterName"/>. Empty means no cluster (the property sits on the zone).</summary>
        public int? ClusterId { get; set; }

        [StringLength(150)]
        public string? NewClusterName { get; set; }

        // ---- map location + geofence (NAN-28: optional; 0/0 or blank = "not set yet", guards can't check in until it is set) ----

        [Range(-90, 90, ErrorMessage = "Latitude must be between -90 and 90.")]
        public double? Latitude { get; set; }

        [Range(-180, 180, ErrorMessage = "Longitude must be between -180 and 180.")]
        public double? Longitude { get; set; }

        [Required(ErrorMessage = "Geofence radius is required.")]
        [Range(10, 5000, ErrorMessage = "Geofence radius must be between 10 and 5000 metres.")]
        public double? GeofenceRadiusMeters { get; set; } = 100;

        [Required(ErrorMessage = "Geofence buffer is required.")]
        [Range(0, 1000, ErrorMessage = "Geofence buffer must be between 0 and 1000 metres.")]
        public double? GeofenceBufferMeters { get; set; } = 50;

        // ---- security coverage -------------------------------------------------------------------------------

        /// <summary>NAN-47: no longer posted (the old single field is kept in the database only as a read fallback).</summary>
        public int? SupervisorUserId { get; set; }

        /// <summary>NAN-47: the supervisors ticked for this property (all equal). Only applied when <see cref="SupervisorsShown"/> is true.</summary>
        public List<int>? SupervisorIds { get; set; }
        public bool SupervisorsShown { get; set; }

        [Range(0, 50, ErrorMessage = "Day guards must be between 0 and 50.")]
        public int DayGuardsRequired { get; set; } = 1;

        [Range(0, 50, ErrorMessage = "Night guards must be between 0 and 50.")]
        public int NightGuardsRequired { get; set; } = 1;

        [Range(PhotoRetention.MinDays, PhotoRetention.MaxDays, ErrorMessage = "Keep photos for between 1 and 90 days.")]
        public int PhotoRetentionDays { get; set; } = PhotoRetention.DefaultDays;
    }

    public class OpsPropertyRow
    {
        public Property Property { get; set; } = null!;
        public string TypeName { get; set; } = "";
        public string SubTypeName { get; set; } = "";
        /// <summary>Display name of the client (the property's contact person, a Client user linked through ClientUserId).</summary>
        public string? OwnerName { get; set; }
        /// <summary>NAN-28: the linked Client user, when there is one.</summary>
        public User? Client { get; set; }
        public string? RegionName { get; set; }
        /// <summary>The main zone. For a property in a cluster this is the cluster's parent zone.</summary>
        public string? ZoneName { get; set; }
        /// <summary>NAN-41: the cluster (child zone) the property is in, if any.</summary>
        public string? ClusterName { get; set; }
        /// <summary>NAN-41: open check-ins at the property (stale ones not counted).</summary>
        public int OnDuty { get; set; }
    }

    /// <summary>NAN-41: region tabs, zone chips and cluster chips on the Ops Properties list.</summary>
    public class OpsAreaFilter
    {
        public List<Region> Regions { get; set; } = new();
        public Dictionary<int, int> RegionCounts { get; set; } = new();
        public int AllCount { get; set; }
        public List<Zone> Zones { get; set; } = new();
        public Dictionary<int, int> ZoneCounts { get; set; } = new();
        public int RegionTotal { get; set; }
        public List<Zone> Clusters { get; set; } = new();
        public Dictionary<int, int> ClusterCounts { get; set; } = new();
        public int ZoneTotal { get; set; }
        public int? RegionId { get; set; }
        public string? RegionName { get; set; }
        public Zone? Zone { get; set; }
        public Zone? Cluster { get; set; }
        public int GuardsOnDuty { get; set; }
        public int GuardsRequired { get; set; }
        public bool IsDay { get; set; }
        public List<string> ZoneSupervisors { get; set; } = new();
    }

    /// <summary>One guard with an open check-in at the property being viewed.</summary>
    public class PropertyOnDutyRow
    {
        public string Name { get; set; } = "";
        public string Initials { get; set; } = "";
        public DateTime CheckInUtc { get; set; }
        /// <summary>Patrol route and shift name when those values are stored on the open round or the check-in.</summary>
        public string? Assignment { get; set; }
    }

    public class PropertyPortalVm
    {
        public Property Property { get; set; } = null!;
        public bool CanManage { get; set; }
        public List<Property> Properties { get; set; } = new();
        public List<User> Admins { get; set; } = new();
        public List<User> AvailableAdmins { get; set; } = new();
        public int TodayCheckIns { get; set; }
        public int HighPriority { get; set; }
        public int OpenComplaints { get; set; }
        public List<DigitalOB> Incidents { get; set; } = new();
        public List<Attendance> CheckIns { get; set; } = new();

        /// <summary>Open check-ins at this property (no check-out yet).</summary>
        public int GuardsOnDuty { get; set; }
        /// <summary>Roster rows for this property on today's Kenya date.</summary>
        public int ScheduledShiftsToday { get; set; }
        /// <summary>Incident entries at this property that are not resolved.</summary>
        public int OpenIncidents { get; set; }
        /// <summary>Patrol rounds marked missed whose schedule or finish falls on today's Kenya date.</summary>
        public int MissedPatrolsToday { get; set; }
        public List<PropertyOnDutyRow> OnDuty { get; set; } = new();
        /// <summary>Guards whose home property is this one (Ops admin view).</summary>
        public List<OpsPropertyGuardRow> HomeGuards { get; set; } = new();
        /// <summary>Guards of the organisation that can be added: unassigned, or at another property (flagged).</summary>
        public List<User> GuardCandidates { get; set; } = new();
    }

    public class OpsPropertyGuardRow
    {
        public User User { get; set; } = null!;
        public bool OnDuty { get; set; }
    }

    /// <summary>
    /// Ops portal: properties (with types, client = contact person), properties under a property, property admins,
    /// and property-type settings. OpsAdmin only; everything is scoped to the caller's organisation.
    /// </summary>
    [Authorize(Roles = "OpsAdmin,PropertyAdmin,Admin,Office")]
    [Route("Ops")]
    public partial class OpsPropertiesController : Controller
    {
        public static readonly string[] DefaultTypes = { "Residential", "Commercial", "Industrial", "Retail" };

        /// <summary>Sub types seeded per organisation. Every type also gets 'General'.</summary>
        public const string GeneralSubType = "General";
        public static readonly Dictionary<string, string[]> DefaultSubTypes = new(StringComparer.OrdinalIgnoreCase)
        {
            ["Residential"] = new[] { "Apartment", "Gated estate", "Standalone house" },
            ["Commercial"] = new[] { "Office block", "Mall" },
            ["Industrial"] = new[] { "Warehouse", "Factory" },
            ["Retail"] = new[] { "Shop", "Supermarket" },
        };

        private readonly Security_firm_projectContext _db;
        private readonly IUploadStorage _uploads;
        private readonly IUserProvisioningService _provisioning;
        private readonly IEmailSender _emailSender;
        private readonly ILogger<OpsPropertiesController> _logger;

        public OpsPropertiesController(Security_firm_projectContext db, IUploadStorage uploads,
            IUserProvisioningService provisioning, IEmailSender emailSender, ILogger<OpsPropertiesController> logger)
        {
            _db = db;
            _uploads = uploads;
            _provisioning = provisioning;
            _emailSender = emailSender;
            _logger = logger;
        }

        /// <summary>NAN-28: operations admins (and company admins) may create properties and set the map location / geofence.</summary>
        private bool CanMapSite => OpsAccess.IsOpsAdmin(User) || User.IsInRole("Admin");

        private int OrgId => OpsAccess.OrgId(User);
        private string Actor => OpsAccess.Actor(User);
        private int UserId => int.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var id) ? id : 0;

        public override void OnActionExecuting(ActionExecutingContext context)
        {
            var action = context.ActionDescriptor.RouteValues["action"];
            if (!OpsAccess.IsOpsAdmin(User)
                && !string.Equals(action, nameof(Index), StringComparison.OrdinalIgnoreCase)
                && !string.Equals(action, nameof(Detail), StringComparison.OrdinalIgnoreCase)
                && !string.Equals(action, nameof(SavePhotoDays), StringComparison.OrdinalIgnoreCase)
                && !string.Equals(action, nameof(DownloadPhotos), StringComparison.OrdinalIgnoreCase))
            {
                context.Result = Redirect("/Ops/Properties");
                return;
            }
            ViewBag.OpsOrgName = OpsAccess.OrgName(User);
            ViewBag.OpsUserName = Actor;
            ViewBag.OpsRole = OpsAccess.IsOpsAdmin(User) ? "Operations Admin" : "Property Admin";
            ViewBag.OpsNav = "properties";
            base.OnActionExecuting(context);
        }

        // ---- helpers -------------------------------------------------------------------

        private static string Label(User u) =>
            !string.IsNullOrWhiteSpace(u.Username) ? u.Username! : (u.Email ?? ("User " + u.Id));

        private async Task EnsureDefaultTypesAsync()
        {
            var orgId = OrgId;
            if (orgId <= 0) return;
            if (!await _db.PropertyTypes.AnyAsync(t => t.OrganizationId == orgId))
            {
                foreach (var n in DefaultTypes)
                    _db.PropertyTypes.Add(new PropertyType { OrganizationId = orgId, Name = n });
                await _db.SaveChangesAsync();
            }
            await EnsureDefaultSubTypesAsync(orgId);
        }

        /// <summary>Any type with no sub types yet gets 'General' plus the default examples for its name.</summary>
        private async Task EnsureDefaultSubTypesAsync(int orgId)
        {
            var bare = await _db.PropertyTypes
                .Where(t => t.OrganizationId == orgId && !_db.PropertySubTypes.Any(s => s.PropertyTypeId == t.Id))
                .ToListAsync();
            if (bare.Count == 0) return;
            foreach (var t in bare)
                foreach (var n in DefaultSubTypeNames(t.Name))
                    _db.PropertySubTypes.Add(new PropertySubType { OrganizationId = orgId, PropertyTypeId = t.Id, Name = n, IsActive = true });
            await _db.SaveChangesAsync();
        }

        private static IEnumerable<string> DefaultSubTypeNames(string typeName)
        {
            yield return GeneralSubType;
            if (DefaultSubTypes.TryGetValue(typeName, out var extra))
                foreach (var n in extra) yield return n;
        }

        private Task<List<PropertyType>> OrgTypesAsync() =>
            _db.PropertyTypes.Where(t => t.OrganizationId == OrgId).OrderBy(t => t.Name).ToListAsync();

        private Task<List<PropertySubType>> OrgSubTypesAsync() =>
            _db.PropertySubTypes.AsNoTracking().Include(s => s.PropertyType)
                .Where(s => s.OrganizationId == OrgId)
                .OrderBy(s => s.PropertyType!.Name).ThenBy(s => s.Name != GeneralSubType).ThenBy(s => s.Name)
                .ToListAsync();

        // Users is not tenant-filtered, so scope every user query to the org explicitly.
        private Task<List<User>> OrgUsersInRoleAsync(string role) =>
            _db.Users.AsNoTracking().Where(u => u.OrganizationId == OrgId && u.Role == role)
                .OrderBy(u => u.Username).ThenBy(u => u.Email).ToListAsync();

        private async Task<bool> IsOrgUserInRoleAsync(int userId, string role) =>
            await _db.Users.AnyAsync(u => u.Id == userId && u.OrganizationId == OrgId && u.Role == role);

        private async Task<Property?> LoadPropertyAsync(int id)
        {
            var p = await _db.Properties.Include(x => x.Organization).Include(x => x.PropertyType).Include(x => x.PropertySubType).Include(x => x.Region).Include(x => x.Zone).FirstOrDefaultAsync(x => x.Id == id);
            return _db.IsInCurrentTenant(p) ? p : null;
        }

        /// <param name="keepSubTypeId">The property's saved sub type: still offered on edit even if it was switched off.</param>
        private async Task FillPropertyFormAsync(int? keepSubTypeId = null, int? keepRegionId = null)
        {
            await EnsureDefaultTypesAsync();
            ViewBag.Types = await OrgTypesAsync();
            ViewBag.SubTypes = (await OrgSubTypesAsync())
                .Where(s => s.IsActive || (keepSubTypeId is int k && s.Id == k)).ToList();
            ViewBag.Clients = await OrgUsersInRoleAsync("Client");
            ViewBag.Supervisors = (await OrgUsersInRoleAsync("Supervisor")).Where(u => u.ReportsToUserId == null).ToList();   // NAN-47: site managers are not offered
            var orgId = OrgId;
            ViewBag.Regions = await _db.Regions.AsNoTracking()
                .Where(r => r.OrganizationId == orgId && (r.IsActive || r.Id == keepRegionId)).OrderBy(r => r.Name).ToListAsync();
            ViewBag.Zones = ZoneOptions(await _db.Zones.AsNoTracking().Include(z => z.ParentZone)
                .Where(z => z.OrganizationId == orgId && z.RegionId != null).ToListAsync());
        }

        /// <summary>NAN-41: zones in dropdown order, each main zone followed by its clusters.</summary>
        internal static List<Zone> ZoneOptions(List<Zone> zones) =>
            zones.OrderBy(z => z.ParentZone?.Name ?? z.Name, StringComparer.OrdinalIgnoreCase)
                .ThenBy(z => z.ParentZoneId ?? z.Id)
                .ThenBy(z => z.ParentZoneId.HasValue ? 1 : 0)
                .ThenBy(z => z.Name, StringComparer.OrdinalIgnoreCase).ToList();

        /// <summary>NAN-41: "Zone › Cluster" for a cluster, the plain name for a main zone (ParentZone must be loaded).</summary>
        internal static string ZoneLabel(Zone z) => z.ParentZone != null ? $"{z.ParentZone.Name} › {z.Name}" : z.Name;

        /// <param name="currentSubTypeId">On edit, the saved sub type (allowed even if it has since been switched off).</param>
        private async Task ValidatePropertyAsync(OpsPropertyInput input, int? currentSubTypeId = null, int? currentRegionId = null)
        {
            var type = await _db.PropertyTypes.FirstOrDefaultAsync(t => t.Id == input.PropertyTypeId);
            if (input.PropertyTypeId is > 0 && !_db.IsInCurrentTenant(type))
                ModelState.AddModelError(nameof(input.PropertyTypeId), "Property type not found.");
            if (input.PropertySubTypeId is int stid && stid > 0)
            {
                var sub = await _db.PropertySubTypes.FirstOrDefaultAsync(s => s.Id == stid);
                if (!_db.IsInCurrentTenant(sub) || sub!.OrganizationId != OrgId)
                    ModelState.AddModelError(nameof(input.PropertySubTypeId), "Sub type not found.");
                else if (sub.PropertyTypeId != input.PropertyTypeId)
                    ModelState.AddModelError(nameof(input.PropertySubTypeId), "The sub type does not belong to the chosen property type.");
                else if (!sub.IsActive && sub.Id != currentSubTypeId)
                    ModelState.AddModelError(nameof(input.PropertySubTypeId), $"Sub type '{sub.Name}' is switched off. Choose another one.");
            }
            if (input.ClientUserId is int cid && cid > 0 && !await IsOrgUserInRoleAsync(cid, "Client"))
                ModelState.AddModelError(nameof(input.ClientUserId), "The client must be a client in your organisation.");
            foreach (var sid in (input.SupervisorIds ?? new List<int>()).Distinct())
                if (!await IsOrgUserInRoleAsync(sid, "Supervisor"))
                    ModelState.AddModelError(nameof(input.SupervisorIds), "Every ticked supervisor must be a supervisor in your organisation.");
            // NAN-28: the location is optional (0/0 = not set yet), but latitude and longitude go together.
            if (input.Latitude.HasValue != input.Longitude.HasValue)
                ModelState.AddModelError(nameof(input.Latitude), "Enter both latitude and longitude, or leave both empty.");

            // NAN-28: region and zone are optional. A zone needs its region.
            Region? region = null;
            if (input.RegionId is not > 0)
            {
                if (input.ZoneId is > 0 || input.ZoneId == -1)
                    ModelState.AddModelError(nameof(input.RegionId), "Choose the region of the zone.");
            }
            else
            {
                region = await _db.Regions.FirstOrDefaultAsync(r => r.Id == input.RegionId);
                if (region == null || !_db.IsInCurrentTenant(region) || region.OrganizationId != OrgId)
                {
                    ModelState.AddModelError(nameof(input.RegionId), "Region not found.");
                    region = null;
                }
                else if (!region.IsActive && region.Id != currentRegionId)
                    ModelState.AddModelError(nameof(input.RegionId), $"Region '{region.Name}' is switched off. Choose another one.");
            }
            var zoneChoice = input.ZoneId ?? 0;
            Zone? zoneRow = null;
            if (zoneChoice == 0)
            {
                // no zone: allowed
            }
            else if (zoneChoice == -1)
            {
                var zname = input.NewZoneName?.Trim() ?? "";
                if (zname.Length == 0)
                    ModelState.AddModelError(nameof(input.NewZoneName), "Enter a name for the new zone.");
                else if (zname.Length > 150)
                    ModelState.AddModelError(nameof(input.NewZoneName), "Zone name is too long (150 characters at most).");
                else if (region != null && await _db.Zones.AnyAsync(z => z.OrganizationId == OrgId && z.RegionId == region.Id && z.Name.ToLower() == zname.ToLower()))
                    ModelState.AddModelError(nameof(input.NewZoneName), $"A zone called '{zname}' already exists in this region. Pick it from the list.");
            }
            else if (zoneChoice < -1)
                ModelState.AddModelError(nameof(input.ZoneId), "Zone not found.");
            else
            {
                zoneRow = await _db.Zones.FirstOrDefaultAsync(z => z.Id == zoneChoice);
                if (zoneRow == null || !_db.IsInCurrentTenant(zoneRow) || zoneRow.OrganizationId != OrgId)
                    ModelState.AddModelError(nameof(input.ZoneId), "Zone not found.");
                else if (region != null && zoneRow.RegionId != region.Id)
                    ModelState.AddModelError(nameof(input.ZoneId), "The zone does not belong to the chosen region.");
                else if (zoneRow.ParentZoneId != null)
                    ModelState.AddModelError(nameof(input.ZoneId), "Pick a zone, then a cluster.");
            }

            // Cluster is optional. When set, it must belong to the chosen zone (or be created under it).
            var clusterChoice = input.ClusterId ?? 0;
            if (clusterChoice == 0)
            {
                // no cluster: the property sits on the zone
            }
            else if (zoneChoice == 0)
                ModelState.AddModelError(nameof(input.ClusterId), "Choose the zone of the cluster.");
            else if (clusterChoice == -1)
            {
                var cname = input.NewClusterName?.Trim() ?? "";
                if (cname.Length == 0)
                    ModelState.AddModelError(nameof(input.NewClusterName), "Enter a name for the new cluster.");
                else if (cname.Length > 150)
                    ModelState.AddModelError(nameof(input.NewClusterName), "Cluster name is too long (150 characters at most).");
                else if (zoneChoice > 0)
                {
                    // Same name under the same zone: reuse that cluster instead of creating a second one.
                    var existing = await _db.Zones.FirstOrDefaultAsync(z => z.OrganizationId == OrgId && z.ParentZoneId == zoneChoice && z.Name.ToLower() == cname.ToLower());
                    if (existing != null) input.ClusterId = existing.Id;
                }
            }
            else if (clusterChoice < -1)
                ModelState.AddModelError(nameof(input.ClusterId), "Cluster not found.");
            else if (zoneChoice == -1)
                ModelState.AddModelError(nameof(input.ClusterId), "A new zone has no clusters yet. Choose None, or add a new cluster.");
            else
            {
                var cluster = await _db.Zones.FirstOrDefaultAsync(z => z.Id == clusterChoice);
                if (cluster == null || !_db.IsInCurrentTenant(cluster) || cluster.OrganizationId != OrgId)
                    ModelState.AddModelError(nameof(input.ClusterId), "Cluster not found.");
                else if (cluster.ParentZoneId == null)
                    ModelState.AddModelError(nameof(input.ClusterId), "That is a zone, not a cluster. Pick it under Zone.");
                else if (zoneRow != null && cluster.ParentZoneId != zoneRow.Id)
                    ModelState.AddModelError(nameof(input.ClusterId), "The cluster does not belong to the chosen zone.");
                else if (region != null && cluster.RegionId != region.Id)
                    ModelState.AddModelError(nameof(input.ClusterId), "The cluster does not belong to the chosen region.");
            }
        }

        private static void Apply(OpsPropertyInput input, Property p)
        {
            p.Name = input.Name.Trim();
            p.PropertyTypeId = input.PropertyTypeId!.Value;
            p.PropertySubTypeId = input.PropertySubTypeId!.Value;
            p.Address = string.IsNullOrWhiteSpace(input.Address) ? null : input.Address.Trim();
            p.ClientUserId = input.ClientUserId is > 0 ? input.ClientUserId : null;
            p.ContactName = string.IsNullOrWhiteSpace(input.ContactName) ? null : input.ContactName.Trim();
            p.ContactPhone = string.IsNullOrWhiteSpace(input.ContactPhone) ? null : input.ContactPhone.Trim();
            p.ContactEmail = string.IsNullOrWhiteSpace(input.ContactEmail) ? null : input.ContactEmail.Trim();
            p.IsActive = input.IsActive;
            p.Latitude = input.Latitude ?? 0;
            p.Longitude = input.Longitude ?? 0;
            p.GeofenceRadiusMeters = input.GeofenceRadiusMeters!.Value;
            p.GeofenceBufferMeters = input.GeofenceBufferMeters!.Value;
            // NAN-47: Properties.SupervisorUserId is no longer written from the form (see SyncSupervisorTicksAsync).
            p.DayGuardsRequired = GuardCoverage.Clamp(input.DayGuardsRequired);
            p.NightGuardsRequired = GuardCoverage.Clamp(input.NightGuardsRequired);
            p.PhotoRetentionDays = input.PhotoRetentionDays;
        }

        /// <summary>
        /// NAN-47: makes the property's supervisors exactly the ticked ones (equal links via SupervisorManagement).
        /// Unticking clears the old single field too when it named that supervisor. Site managers are left alone. Caller saves.
        /// </summary>
        private async Task<bool> SyncSupervisorTicksAsync(OpsPropertyInput input, Property p)
        {
            if (!input.SupervisorsShown) return false;
            var want = (input.SupervisorIds ?? new List<int>()).Distinct().ToHashSet();
            var current = p.Id > 0 ? await PropertySupervisorLinks.SupervisorIdsAsync(_db, p.Id) : new List<int>();
            var sups = await _db.Users.Where(u => u.OrganizationId == OrgId && u.Role == "Supervisor" && (want.Contains(u.Id) || current.Contains(u.Id))).ToListAsync();
            var changed = false;
            foreach (var u in sups)
            {
                if (u.ReportsToUserId != null) continue;   // site managers are managed by their supervisor
                if (want.Contains(u.Id) && !current.Contains(u.Id)) { await SupervisorManagement.AllocateAsync(_db, u, p, Actor); changed = true; }
                else if (!want.Contains(u.Id) && current.Contains(u.Id)) { SupervisorManagement.Remove(_db, u, p, Actor); changed = true; }
            }
            return changed;
        }

        /// <summary>
        /// Sets region, zone and cluster from a validated form. The property's ZoneId is the cluster when one is chosen or created, otherwise the zone.
        /// Returns any new zone or cluster rows so the caller can log them after save.
        /// </summary>
        private List<Zone> ApplyArea(OpsPropertyInput input, Property p)
        {
            var created = new List<Zone>();
            p.RegionId = input.RegionId is > 0 ? input.RegionId : null;
            p.Zone = null;
            p.ZoneId = null;

            Zone? zone = null;
            if (input.ZoneId == -1 && p.RegionId != null)
            {
                zone = new Zone { Name = input.NewZoneName!.Trim(), OrganizationId = OrgId, RegionId = input.RegionId, CreatedAt = DateTime.UtcNow };
                created.Add(zone);
            }

            var clusterChoice = input.ClusterId ?? 0;
            if (clusterChoice == -1 && (zone != null || input.ZoneId is > 0) && p.RegionId != null)
            {
                var cluster = new Zone
                {
                    Name = input.NewClusterName!.Trim(),
                    OrganizationId = OrgId,
                    RegionId = input.RegionId,
                    CreatedAt = DateTime.UtcNow
                };
                if (zone != null) cluster.ParentZone = zone;
                else cluster.ParentZoneId = input.ZoneId;
                created.Add(cluster);
                p.Zone = cluster;   // inserted together with the property (and a new zone, if any) in one SaveChanges
                return created;
            }
            if (clusterChoice > 0)
            {
                p.ZoneId = clusterChoice;
                return created;
            }
            if (zone != null) p.Zone = zone;
            else p.ZoneId = input.ZoneId is > 0 ? input.ZoneId : null;
            return created;
        }

        private Task LogNewZoneAsync(Zone z, Property p)
        {
            var isCluster = z.ParentZone != null || z.ParentZoneId != null;
            var parent = z.ParentZone != null ? $", in zone {z.ParentZone.Name}" : (z.ParentZoneId is int pid ? $", parent zone ID {pid}" : "");
            return OpsSupport.LogAuditAsync(_db, Actor, "Zone", isCluster ? "Cluster Created" : "Zone Created",
                $"New {(isCluster ? "cluster" : "zone")}: {z.Name} (ID {z.Id}){parent} in region ID {z.RegionId}, created from property {p.Name} (ID {p.Id})");
        }

        // ---- list ----------------------------------------------------------------------

        [HttpGet("Properties")]
        public async Task<IActionResult> Index(int? typeId, int? subTypeId, string? status, int? region, int? zone, int? cluster)
        {
            if (!OpsAccess.IsOpsAdmin(User))
                return await AssignedPropertiesAsync();
            await EnsureDefaultTypesAsync();
            var orgId = OrgId;
            var q = _db.Properties.AsNoTracking().Include(p => p.Organization).Include(p => p.PropertyType).Include(p => p.PropertySubType).Include(p => p.Region).Include(p => p.Zone).Where(p => p.OrganizationId == orgId);
            if (typeId is int t && t > 0) q = q.Where(p => p.PropertyTypeId == t);
            if (subTypeId is int st && st > 0) q = q.Where(p => p.PropertySubTypeId == st);
            if (status == "active") q = q.Where(p => p.IsActive);
            else if (status == "inactive") q = q.Where(p => !p.IsActive);
            var props = await q.OrderBy(p => p.Name).ToListAsync();

            // NAN-41: region tabs > zone chips > cluster chips (?region=&zone=&cluster=). A property in a cluster has
            // ZoneId = the cluster, so its parent is shown as the Zone.
            var orgZones = await _db.Zones.AsNoTracking().Where(z => z.OrganizationId == orgId).ToListAsync();
            var zoneById = orgZones.ToDictionary(z => z.Id);
            Zone? ZoneRow(Property p) => p.ZoneId is int zid && zoneById.TryGetValue(zid, out var z) ? z : null;
            Zone? TopZone(Property p) { var z = ZoneRow(p); return z?.ParentZoneId is int pid && zoneById.TryGetValue(pid, out var par) ? par : z; }
            Zone? ClusterOf(Property p) { var z = ZoneRow(p); return z?.ParentZoneId != null ? z : null; }
            int? RegionOf(Property p) => p.RegionId ?? TopZone(p)?.RegionId;

            var regionList = await _db.Regions.AsNoTracking().Where(r => r.OrganizationId == orgId).OrderBy(r => r.Name).ToListAsync();
            var area = new OpsAreaFilter { Regions = regionList, AllCount = props.Count, IsDay = PropertyPortal.IsDayNow() };
            foreach (var g in props.Where(p => RegionOf(p) != null).GroupBy(p => RegionOf(p)!.Value)) area.RegionCounts[g.Key] = g.Count();
            int? selRegion = region is int rid && regionList.Any(r => r.Id == rid) ? rid : null;
            Zone? selZone = zone is int zid2 && zoneById.TryGetValue(zid2, out var zz) && zz.ParentZoneId == null && (selRegion == null || zz.RegionId == selRegion) ? zz : null;
            if (selZone != null && selRegion == null) selRegion = selZone.RegionId;
            Zone? selCluster = selZone != null && cluster is int cid && zoneById.TryGetValue(cid, out var cz) && cz.ParentZoneId == selZone.Id ? cz : null;

            var inRegion = selRegion == null ? props : props.Where(p => RegionOf(p) == selRegion).ToList();
            area.RegionTotal = inRegion.Count;
            area.Zones = orgZones.Where(z => z.ParentZoneId == null && (selRegion == null || z.RegionId == selRegion)).OrderBy(z => z.Name).ToList();
            foreach (var g in inRegion.Where(p => TopZone(p) != null).GroupBy(p => TopZone(p)!.Id)) area.ZoneCounts[g.Key] = g.Count();
            var inZone = selZone == null ? inRegion : inRegion.Where(p => TopZone(p)?.Id == selZone.Id).ToList();
            area.ZoneTotal = inZone.Count;
            area.Clusters = selZone == null ? new() : orgZones.Where(z => z.ParentZoneId == selZone.Id).OrderBy(z => z.Name).ToList();
            foreach (var g in inZone.Where(p => ClusterOf(p) != null).GroupBy(p => ClusterOf(p)!.Id)) area.ClusterCounts[g.Key] = g.Count();
            var shown = selCluster == null ? inZone : inZone.Where(p => p.ZoneId == selCluster.Id).ToList();
            area.RegionId = selRegion;
            area.RegionName = regionList.FirstOrDefault(r => r.Id == selRegion)?.Name;
            area.Zone = selZone;
            area.Cluster = selCluster;

            var shownIds = shown.Select(p => p.Id).ToList();
            var onDuty = await _db.Attendance.AsNoTracking().Where(OnDuty.Open())
                .Where(a => a.PropertyId != null && shownIds.Contains(a.PropertyId.Value))
                .GroupBy(a => a.PropertyId!.Value).Select(g => new { g.Key, N = g.Count() })
                .ToDictionaryAsync(x => x.Key, x => x.N);
            area.GuardsOnDuty = onDuty.Values.Sum();
            area.GuardsRequired = shown.Where(p => p.IsActive).Sum(p => area.IsDay ? p.DayGuardsRequired : p.NightGuardsRequired);
            if (selZone != null)
            {
                var supZoneIds = selCluster != null ? new List<int> { selZone.Id, selCluster.Id } : new List<int> { selZone.Id };
                area.ZoneSupervisors = (await _db.SupervisorZones.AsNoTracking().Include(sz => sz.User)
                        .Where(sz => supZoneIds.Contains(sz.ZoneId)).ToListAsync())
                    .Select(sz => Label(sz.User)).Distinct().OrderBy(n => n).ToList();
            }
            ViewBag.Area = area;
            props = shown;

            var ids = props.Select(p => p.Id).ToList();
            var ownerIds = props.Where(p => p.ClientUserId != null).Select(p => p.ClientUserId!.Value).Distinct().ToList();
            var owners = await _db.Users.AsNoTracking().Where(u => ownerIds.Contains(u.Id) && u.OrganizationId == orgId)
                .ToDictionaryAsync(u => u.Id);

            var rows = props.Select(p => new OpsPropertyRow
            {
                Property = p,
                TypeName = p.PropertyType?.Name ?? "",
                SubTypeName = p.PropertySubType?.Name ?? "",
                OwnerName = p.ClientUserId is int oid && owners.TryGetValue(oid, out var n) ? Label(n) : null,
                Client = p.ClientUserId is int cid2 && owners.TryGetValue(cid2, out var cu) ? cu : null,
                RegionName = p.Region?.Name ?? regionList.FirstOrDefault(r => r.Id == RegionOf(p))?.Name,
                ZoneName = TopZone(p)?.Name ?? p.Zone?.Name,
                ClusterName = ClusterOf(p)?.Name,
                OnDuty = onDuty.TryGetValue(p.Id, out var od) ? od : 0
            }).ToList();

            ViewBag.Types = await OrgTypesAsync();
            ViewBag.SubTypes = await OrgSubTypesAsync();
            ViewBag.TypeId = typeId;
            ViewBag.SubTypeId = subTypeId;
            ViewBag.Status = status;
            await FillAddPropertyWizardAsync();
            ViewBag.UsePropertyAdmins = await PropertyAdminSetting.EnabledAsync(_db, OrgId);
            return View(rows);
        }

        // ---- create / edit -------------------------------------------------------------

        [HttpGet("Properties/Create")]
        public IActionResult Create() => Redirect("/Ops/Properties?add=1");   // NAN-28: the Add property wizard on the list

        [HttpPost("Properties/Create")]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Create(OpsPropertyInput input)
        {
            if (!CanMapSite)
            {
                TempData["Error"] = "Only a company admin can place a property on the map.";
                return RedirectToAction(nameof(Index));
            }
            await ValidatePropertyAsync(input);
            if (!ModelState.IsValid)
            {
                await FillPropertyFormAsync();
                return View("Edit", input);
            }
            var p = new Property { OrganizationId = OrgId, CreatedAt = DateTime.UtcNow };
            Apply(input, p);
            await SyncContactFromClientAsync(p);
            var createdAreas = ApplyArea(input, p);
            p.IsLoginEnabled = true;   // every new property gets its own sign-in page; Ops can switch it off later
            _db.Properties.Add(p);
            await _db.SaveChangesAsync();
            if (await SyncSupervisorTicksAsync(input, p)) await _db.SaveChangesAsync();
            foreach (var z in createdAreas) await LogNewZoneAsync(z, p);
            await PropertyPortal.EnsureSlugAsync(_db, p);   // link name generated from the property name
            await OpsSupport.LogAuditAsync(_db, Actor, "Property", "Property created", $"New property: {p.Name}", organizationId: p.OrganizationId, propertyId: p.Id);
            TempData["Success"] = $"Property '{p.Name}' created.";
            return RedirectToAction(nameof(Detail), new { id = p.Id });
        }

        [HttpGet("Properties/{id:int}/Edit")]
        public async Task<IActionResult> Edit(int id)
        {
            var p = await LoadPropertyAsync(id);
            if (p == null) return NotFound();
            await FillPropertyFormAsync(p.PropertySubTypeId, p.RegionId);
            return View(new OpsPropertyInput
            {
                Id = p.Id, Name = p.Name, PropertyTypeId = p.PropertyTypeId, PropertySubTypeId = p.PropertySubTypeId, Address = p.Address,
                ClientUserId = p.ClientUserId, ContactName = p.ContactName, ContactPhone = p.ContactPhone,
                ContactEmail = p.ContactEmail, IsActive = p.IsActive,
                RegionId = p.RegionId,
                ZoneId = p.Zone?.ParentZoneId ?? p.ZoneId,
                ClusterId = p.Zone?.ParentZoneId != null ? p.ZoneId : null,
                Latitude = p.Latitude, Longitude = p.Longitude,
                GeofenceRadiusMeters = p.GeofenceRadiusMeters, GeofenceBufferMeters = p.GeofenceBufferMeters,
                SupervisorIds = await PropertySupervisorLinks.SupervisorIdsAsync(_db, p.Id), DayGuardsRequired = p.DayGuardsRequired, NightGuardsRequired = p.NightGuardsRequired,
                PhotoRetentionDays = PhotoRetention.DaysOrDefault(p.PhotoRetentionDays)
            });
        }

        [HttpPost("Properties/{id:int}/Edit")]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Edit(int id, OpsPropertyInput input)
        {
            var p = await LoadPropertyAsync(id);
            if (p == null) return NotFound();
            input.Id = id;
            if (!CanMapSite)
            {
                input.Latitude = p.Latitude;
                input.Longitude = p.Longitude;
                input.GeofenceRadiusMeters = p.GeofenceRadiusMeters;
                input.GeofenceBufferMeters = p.GeofenceBufferMeters;
                ModelState.Remove(nameof(input.Latitude));
                ModelState.Remove(nameof(input.Longitude));
                ModelState.Remove(nameof(input.GeofenceRadiusMeters));
                ModelState.Remove(nameof(input.GeofenceBufferMeters));
            }
            await ValidatePropertyAsync(input, p.PropertySubTypeId, p.RegionId);
            if (!ModelState.IsValid)
            {
                await FillPropertyFormAsync(p.PropertySubTypeId, p.RegionId);
                return View(input);
            }
            var keepWas = p.PhotoRetentionDays;
            Apply(input, p);
            if (keepWas != p.PhotoRetentionDays)
                PhotoLibrary.LogSetting(_db, p, PhotoLibrary.ActorOf(User), $"Keep photos for {p.PhotoRetentionDays} days \u00B7 Was {keepWas} days");
            await SyncContactFromClientAsync(p);   // NAN-28: the client is the contact person
            await Security_firm_project.Services.GuardAllocationService.SyncDefaultsAsync(_db, p); // keep the shift requirement rows in step
            var createdAreas = ApplyArea(input, p);
            await SyncSupervisorTicksAsync(input, p);
            await _db.SaveChangesAsync();
            foreach (var z in createdAreas) await LogNewZoneAsync(z, p);
            await OpsSupport.LogAuditAsync(_db, Actor, "Property", "Property updated", $"Property updated: {p.Name}", organizationId: p.OrganizationId, propertyId: p.Id);
            TempData["Success"] = $"Property '{p.Name}' saved.";
            return RedirectToAction(nameof(Detail), new { id });
        }

        // ---- detail --------------------------------------------------------------------

        [HttpGet("Properties/{id:int}")]
        public async Task<IActionResult> Detail(int id)
        {
            var p = await LoadPropertyAsync(id);
            if (p == null) return NotFound();
            var orgId = OrgId;
            var manage = OpsAccess.IsOpsAdmin(User);
            if (!manage && !await _db.PropertyAdmins.AnyAsync(a => a.PropertyId == id && a.UserId == UserId))
                return Forbid();

            var properties = await _db.Properties.AsNoTracking()
                .Include(s => s.Zone)!.ThenInclude(z => z!.Region)
                .Where(s => s.Id == id).OrderBy(s => s.Name).ToListAsync();
            var propertyIds = properties.Select(s => s.Id).ToList();
            var today = KenyaTime.TodayStartUtc(); // start of today in Kenya (EAT), as UTC
            var adminIds = await _db.PropertyAdmins.Where(a => a.PropertyId == id).Select(a => a.UserId).ToListAsync();
            var checkIns = propertyIds.Count == 0 ? new List<Attendance>() : await _db.Attendance.AsNoTracking().Include(a => a.Property)
                .Where(a => a.PropertyId != null && propertyIds.Contains(a.PropertyId.Value)).OrderByDescending(a => a.Timestamp).Take(manage ? 8 : 200).ToListAsync();
            var todayCheckIns = propertyIds.Count == 0 ? 0 : await _db.Attendance.CountAsync(a => a.PropertyId != null && propertyIds.Contains(a.PropertyId.Value) && a.Timestamp >= today);
            // Property admins only see guards allocated to this property. Operations admin still sees every check-in, including unallocated guards.
            if (!manage && propertyIds.Count > 0)
            {
                var tied = orgId > 0 ? await PatrolAllocation.TiedGuardsAsync(_db, orgId, id) : new List<User>();
                var keys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (var g in tied)
                    foreach (var k in EmergencyExitService.GuardKeys(g))
                        if (!string.IsNullOrWhiteSpace(k)) keys.Add(k);
                bool Allocated(string? guardId) => !string.IsNullOrWhiteSpace(guardId) && keys.Contains(guardId.Trim());
                var todayIds = await _db.Attendance.AsNoTracking()
                    .Where(a => a.PropertyId != null && propertyIds.Contains(a.PropertyId.Value) && a.Timestamp >= today)
                    .Select(a => a.GuardId).ToListAsync();
                todayCheckIns = todayIds.Count(Allocated);
                checkIns = checkIns.Where(a => Allocated(a.GuardId)).Take(8).ToList();
            }
            var vm = new PropertyPortalVm
            {
                Property = p,
                CanManage = manage,
                Properties = properties,
                TodayCheckIns = todayCheckIns,
                HighPriority = propertyIds.Count == 0 ? 0 : await _db.DigitalOB.CountAsync(o => propertyIds.Contains(o.PropertyId) && (o.Priority == "High" || o.Priority == "Critical")),
                OpenComplaints = propertyIds.Count == 0 ? 0 : await _db.ClientComplaints.CountAsync(c => c.PropertyId != null && propertyIds.Contains(c.PropertyId.Value) && c.Status == "Open"),
                Incidents = propertyIds.Count == 0 ? new() : await ObPropertyLocation.WithPlace(_db.DigitalOB.AsNoTracking())
                    .Where(d => propertyIds.Contains(d.PropertyId)).OrderByDescending(d => d.Timestamp).Take(8).ToListAsync(),
                CheckIns = checkIns,
                Admins = await _db.Users.AsNoTracking()
                    .Where(u => adminIds.Contains(u.Id) && u.OrganizationId == orgId)
                    .OrderBy(u => u.Username).ToListAsync(),
                AvailableAdmins = manage
                    ? await _db.Users.AsNoTracking()
                        .Where(u => u.OrganizationId == orgId && OpsAccess.PropertyAssignableRoles.Contains(u.Role) && !adminIds.Contains(u.Id))
                        .OrderBy(u => u.Username).ThenBy(u => u.Email).ToListAsync()
                    : new()
            };
            if (manage)
            {
                await FillPropertyDashboardAsync(vm, id, orgId);
                await FillPropertyGuardsAsync(vm, id, orgId);
            }
            ViewData["PropertyPortal"] = true;
            ViewData["PropertyName"] = p.Name;
            ViewData["PropertyId"] = p.Id;
            ViewData["PropertyUrl"] = "/Ops/Properties/" + p.Id;
            ViewData["Title"] = p.Name;
            ViewBag.CanDownloadPhotos = PhotoRetention.CanManagePhotos(User);
            ViewBag.UsePropertyAdmins = await PropertyAdminSetting.EnabledAsync(_db, orgId);
            // NAN-47: every supervisor on the property, all equal ("via <zone>" when it came with a zone they hold).
            ViewBag.SupervisorLine = ZoneCoverage.Joined((await ZoneCoverage.SupervisorsByPropertyAsync(_db, new[] { id }))[id]);
            return View("Portal", vm);
        }

        /// <summary>
        /// Overall figures for this one property. Counts stay on the property id already checked against the caller's organisation.
        /// </summary>
        private async Task FillPropertyDashboardAsync(PropertyPortalVm vm, int propertyId, int orgId)
        {
            var today = KenyaTime.Today();
            var eatStart = OpsSupport.TodayUtcStartEat();
            var eatEnd = OpsSupport.TodayUtcEndEat();

            var openAtt = await _db.Attendance.AsNoTracking()
                .Where(a => a.PropertyId == propertyId && a.CheckOutTimestamp == null && a.Timestamp >= OnDuty.HardCutUtc() && (a.ExtendedUntilUtc ?? a.PlannedEndUtc ?? a.Timestamp.AddHours(OnDuty.FallbackShiftHours)) >= OnDuty.GraceCutUtc())
                .OrderByDescending(a => a.Timestamp)
                .ToListAsync();
            var guards = orgId > 0
                ? await _db.Users.AsNoTracking().Where(u => u.OrganizationId == orgId && u.Role == "Guard").ToListAsync()
                : new List<User>();
            var openRounds = await _db.PatrolRounds.AsNoTracking()
                .Where(r => r.PropertyId == propertyId && r.Status == PatrolService.InProgress)
                .OrderByDescending(r => r.StartedAt)
                .ToListAsync();

            vm.GuardsOnDuty = openAtt.Count;
            vm.ScheduledShiftsToday = await _db.ShiftAssignments.CountAsync(a => a.PropertyId == propertyId && a.Date == today);
            vm.OpenIncidents = await _db.DigitalOB.CountAsync(o => o.PropertyId == propertyId && o.EntryType == "Incident" && o.Status != "Resolved");
            vm.MissedPatrolsToday = await _db.PatrolRounds.CountAsync(r =>
                r.PropertyId == propertyId && r.Status == PatrolService.Missed
                && ((r.ScheduledFor >= eatStart && r.ScheduledFor < eatEnd) || (r.FinishedAt >= eatStart && r.FinishedAt < eatEnd)));

            vm.OnDuty = openAtt.Select(a =>
            {
                var user = guards.FirstOrDefault(g => OpsSupport.MatchesGuard(OpsSupport.GuardKeys(g), a.GuardId));
                var keys = (user != null ? OpsSupport.GuardKeys(user) : new[] { a.GuardId }).ToList();
                var round = openRounds.FirstOrDefault(r => OpsSupport.MatchesGuard(keys, r.GuardId));
                var parts = new List<string>();
                if (round != null && !string.IsNullOrWhiteSpace(round.RouteName))
                    parts.Add("Patrol: " + round.RouteName.Trim());
                if (!string.IsNullOrWhiteSpace(a.Shift))
                    parts.Add("Shift: " + a.Shift.Trim());
                var name = user != null
                    ? GuardIdentity.CanonicalId(user)
                    : (string.IsNullOrWhiteSpace(a.GuardId) ? "Guard" : a.GuardId.Trim());
                return new PropertyOnDutyRow
                {
                    Name = name,
                    Initials = Initials(name),
                    CheckInUtc = a.Timestamp,
                    Assignment = parts.Count == 0 ? null : string.Join(" · ", parts)
                };
            }).ToList();
        }

        private static string Initials(string name)
        {
            var parts = name.Split(new[] { ' ', '.', '_', '-' }, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            if (parts.Length == 0) return "?";
            if (parts.Length == 1)
            {
                var one = parts[0];
                return (one.Length >= 2 ? one[..2] : one).ToUpperInvariant();
            }
            return string.Concat(char.ToUpperInvariant(parts[0][0]), char.ToUpperInvariant(parts[^1][0]));
        }

        /// <summary>Property admin (assigned properties) and operations admin (their organisation) set how long photos are kept.</summary>
        [HttpPost("Properties/{id:int}/PhotoDays")]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> SavePhotoDays(int id, int photoRetentionDays, string? photoDeletionMode)
        {
            var p = await PhotoRetention.AuthorizedPropertyAsync(_db, User, id);
            if (p == null) return Forbid();
            if (photoRetentionDays < PhotoRetention.MinDays || photoRetentionDays > PhotoRetention.MaxDays)
            {
                TempData["Error"] = "Keep photos for between 1 and 90 days.";
                return RedirectToAction(nameof(Detail), new { id });
            }
            var actor = PhotoLibrary.ActorOf(User);
            var keepWas = p.PhotoRetentionDays;
            p.PhotoRetentionDays = photoRetentionDays;
            if (keepWas != photoRetentionDays)
                PhotoLibrary.LogSetting(_db, p, actor, $"Keep photos for {photoRetentionDays} days \u00B7 Was {keepWas} days");
            var modeChanged = photoDeletionMode != null && await PhotoLibrary.SetModeAsync(_db, p, photoDeletionMode, actor);
            var mode = PhotoLibrary.NormalizeMode(p.PhotoDeletionMode);
            await OpsSupport.LogAuditAsync(_db, Actor, "Property", "Photo retention updated",
                $"{p.Name} (ID {p.Id}): keep photos for {photoRetentionDays} days; photo deletion {mode}{(modeChanged ? " (changed)" : "")}.");
            await _db.SaveChangesAsync();
            TempData["Success"] = $"Photos for {p.Name} are kept for {photoRetentionDays} days. Photo deletion: {mode}.";
            return RedirectToAction(nameof(Detail), new { id });
        }

        /// <summary>Builds a zip of the property's photos still on disk (all types on Settings → Photos), and logs the download. The zip is not stored.</summary>
        [HttpPost("Properties/{id:int}/Photos")]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> DownloadPhotos(int id, string? from, string? to)
        {
            var p = await PhotoRetention.AuthorizedPropertyAsync(_db, User, id);
            if (p == null) return Forbid();
            if (!PhotoRetention.TryRange(from, to, out var fromUtc, out var toUtc, out var error))
            {
                TempData["Error"] = error;
                return RedirectToAction(nameof(Detail), new { id });
            }
            var zip = await PhotoRetention.BuildZipAsync(_db, _uploads, p, fromUtc, toUtc);
            if (zip.Count == 0)
            {
                TempData["Error"] = "No photos are still on file for that date range.";
                return RedirectToAction(nameof(Detail), new { id });
            }
            PhotoLibrary.LogDownload(_db, p.OrganizationId, p.Id, PhotoLibrary.ActorOf(User), "DateRangeZip", PhotoRetention.RangeLabel(fromUtc, toUtc), zip.Count, zip.ByteCount);
            await _db.SaveChangesAsync();
            Response.Headers.CacheControl = "no-store";
            return File(zip.Bytes, "application/zip", zip.FileName);
        }

        private async Task<IActionResult> AssignedPropertiesAsync()
        {
            var ids = await _db.PropertyAdmins.AsNoTracking().Where(a => a.UserId == UserId).Select(a => a.PropertyId).ToListAsync();
            var props = await _db.Properties.AsNoTracking().Where(p => ids.Contains(p.Id) && p.OrganizationId == OrgId).OrderBy(p => p.Name).ToListAsync();
            if (props.Count == 1)
                return RedirectToAction(nameof(Detail), new { id = props[0].Id });
            ViewData["PropertyPortal"] = true;
            ViewData["PropertyName"] = OpsAccess.OrgName(User);
            ViewData["PropertyUrl"] = "/Ops/Properties";
            ViewData["Title"] = "Properties";
            return View("Mine", props);
        }

        // ---- NAN-37: open a property's admin area as the operations admin ---------------

        /// <summary>
        /// Opens this property's admin area (the same dashboard a property admin uses) with the operations admin's own login.
        /// No portal session and no other account: PropertyPortalController.SessionAsync accepts an OpsAdmin of the same company.
        /// Gives the property its address first if it has none yet.
        /// </summary>
        [Authorize(Roles = "OpsAdmin")]
        [HttpGet("Properties/{id:int}/PropertyAdmin")]
        public async Task<IActionResult> OpenPropertyAdmin(int id)
        {
            var p = await _db.Properties.Include(x => x.Organization).FirstOrDefaultAsync(x => x.Id == id && x.OrganizationId == OrgId);
            if (p == null || p.Organization == null || string.IsNullOrEmpty(p.Organization.Slug)) return NotFound();
            if (!p.IsActive)
            {
                TempData["Error"] = p.Name + " is inactive. Make it active to open its property admin area.";
                return RedirectToAction(nameof(Detail), new { id });
            }
            if (string.IsNullOrEmpty(p.Slug))
            {
                await PropertyPortal.EnsureSlugAsync(_db, p);
                if (string.IsNullOrEmpty(p.Slug))
                {
                    TempData["Error"] = "Could not give " + p.Name + " a page address. Open Sign-in page and save it once, then try again.";
                    return RedirectToAction(nameof(Detail), new { id });
                }
            }
            await OpsSupport.LogAuditAsync(_db, Actor, "Property", "Property Admin Area Opened", $"Operations admin opened the property admin area of {p.Name} (ID {p.Id})", organizationId: p.OrganizationId, propertyId: p.Id);
            return Redirect(PropertyPortal.Url(p) + "/overview");
        }

        // ---- property admins -----------------------------------------------------------

        [HttpPost("Properties/{id:int}/Admins/Add")]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> AddAdmin(int id, int userId)
        {
            var p = await LoadPropertyAsync(id);
            if (p == null) return NotFound();
            if (!await PropertyAdminSetting.EnabledAsync(_db, p.OrganizationId))
            {
                TempData["Error"] = "Property admins are switched off for this company (Settings). You manage this property with your own login.";
                return RedirectToAction(nameof(Detail), new { id });
            }
            var admin = await _db.Users.AsNoTracking().FirstOrDefaultAsync(u => u.Id == userId && u.OrganizationId == OrgId);
            if (admin == null || !OpsAccess.CanAssignProperty(admin.Role))
            {
                TempData["Error"] = "Choose an existing admin from your organisation.";
                return RedirectToAction(nameof(Detail), new { id });
            }
            if (!await _db.PropertyAdmins.AnyAsync(a => a.PropertyId == id && a.UserId == userId))
            {
                _db.PropertyAdmins.Add(new PropertyAdmin { PropertyId = id, UserId = userId });
                await _db.SaveChangesAsync();
                await OpsSupport.LogAuditAsync(_db, Actor, "Property", "Property Admin Assigned", $"User {userId} -> property {p.Name} (ID {id})");
            }
            TempData["Success"] = "Property admin assigned.";
            return RedirectToAction(nameof(Detail), new { id });
        }

        /// <summary>Home-property guards (with on/off duty) and the guards that can be added, for the Guards section.</summary>
        private async Task FillPropertyGuardsAsync(PropertyPortalVm vm, int propertyId, int orgId)
        {
            var guards = await _db.Users.AsNoTracking()
                .Where(u => u.Role == "Guard" && u.OrganizationId == orgId)
                .OrderBy(u => u.Username).ToListAsync();
            var open = await _db.Attendance.AsNoTracking().Where(a => a.CheckOutTimestamp == null && a.Timestamp >= OnDuty.HardCutUtc() && (a.ExtendedUntilUtc ?? a.PlannedEndUtc ?? a.Timestamp.AddHours(OnDuty.FallbackShiftHours)) >= OnDuty.GraceCutUtc()).ToListAsync();
            foreach (var g in guards.Where(g => g.AssignedPropertyId == propertyId))
            {
                var keys = OpsSupport.GuardKeys(g).ToList();
                vm.HomeGuards.Add(new OpsPropertyGuardRow { User = g, OnDuty = open.Any(a => OpsSupport.MatchesGuard(keys, a.GuardId)) });
            }
            vm.GuardCandidates = guards.Where(g => g.AssignedPropertyId != propertyId).ToList();
        }

        /// <summary>Allocate guards to this property. Guards already at another property are only moved when the admin confirmed the warning.</summary>
        [Authorize(Roles = "OpsAdmin")]
        [HttpPost("Properties/{id:int}/Guards/Add")]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> AddGuards(int id, int[]? guardUserIds, bool confirmMove = false)
        {
            var p = await LoadPropertyAsync(id);
            if (p == null || p.OrganizationId != OrgId) return NotFound();
            IActionResult Back() => Redirect("/Ops/Properties/" + id + "#guards");
            var wanted = (guardUserIds ?? Array.Empty<int>()).Distinct().ToList();
            if (wanted.Count == 0) { TempData["Error"] = "Choose at least one guard."; return Back(); }
            var guards = await _db.Users.Where(u => u.Role == "Guard" && u.OrganizationId == p.OrganizationId && wanted.Contains(u.Id)).ToListAsync();
            var moving = guards.Where(g => g.AssignedPropertyId != null && g.AssignedPropertyId != id).ToList();
            if (moving.Count > 0 && !confirmMove)
            {
                TempData["Error"] = "Nothing changed: " + string.Join(", ", moving.Select(g => g.Username ?? g.Email)) + " already belong to another property. Confirm the move to continue.";
                return Back();
            }
            int added = 0, moved = 0;
            foreach (var g in guards)
            {
                var wasElsewhere = g.AssignedPropertyId != null && g.AssignedPropertyId != id;
                if (PropertyAllocation.Apply(_db, g, p, Actor)) { added++; if (wasElsewhere) moved++; }
            }
            if (added > 0) await _db.SaveChangesAsync();
            var skipped = wanted.Count - guards.Count;
            TempData["Success"] = $"{added} guard(s) added to {p.Name}" + (moved > 0 ? $" ({moved} moved from another property)" : "") + "."
                + (guards.Count - added > 0 ? $" {guards.Count - added} already there." : "")
                + (skipped > 0 ? $" {skipped} not found in your organisation." : "");
            return Back();
        }

        /// <summary>Unallocate one guard from this property (home link only; roster rows are not changed).</summary>
        [Authorize(Roles = "OpsAdmin")]
        [HttpPost("Properties/{id:int}/Guards/{userId:int}/Remove")]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> RemoveGuard(int id, int userId)
        {
            var p = await LoadPropertyAsync(id);
            if (p == null || p.OrganizationId != OrgId) return NotFound();
            var g = await _db.Users.FirstOrDefaultAsync(u => u.Id == userId && u.Role == "Guard" && u.OrganizationId == p.OrganizationId);
            if (g == null || g.AssignedPropertyId != id) TempData["Error"] = "That guard is not allocated to this property.";
            else
            {
                PropertyAllocation.Apply(_db, g, null, Actor);
                await _db.SaveChangesAsync();
                TempData["Success"] = (g.Username ?? g.Email) + " removed from " + p.Name + ". Roster entries are not changed.";
            }
            return Redirect("/Ops/Properties/" + id + "#guards");
        }

        [HttpPost("Properties/{id:int}/Admins/Remove")]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> RemoveAdmin(int id, int userId)
        {
            var p = await LoadPropertyAsync(id);
            if (p == null) return NotFound();
            var link = await _db.PropertyAdmins.FirstOrDefaultAsync(a => a.PropertyId == id && a.UserId == userId);
            if (link != null)
            {
                _db.PropertyAdmins.Remove(link);
                await _db.SaveChangesAsync();
                await OpsSupport.LogAuditAsync(_db, Actor, "Property", "Property Admin Removed", $"User {userId} removed from property {p.Name} (ID {id})");
            }
            TempData["Success"] = "Property admin removed.";
            return RedirectToAction(nameof(Detail), new { id });
        }

        // ---- property types (Settings) -------------------------------------------------

        [HttpGet("Settings/PropertyTypes")]
        public async Task<IActionResult> Types()
        {
            ViewBag.OpsNav = "settings";
            await EnsureDefaultTypesAsync();
            var orgId = OrgId;
            var types = await OrgTypesAsync();
            ViewBag.UseCounts = await _db.Properties.Where(p => p.OrganizationId == orgId)
                .GroupBy(p => p.PropertyTypeId).Select(g => new { g.Key, C = g.Count() })
                .ToDictionaryAsync(x => x.Key, x => x.C);
            ViewBag.SubTypes = await OrgSubTypesAsync();
            ViewBag.SubUseCounts = await _db.Properties.Where(p => p.OrganizationId == orgId)
                .GroupBy(p => p.PropertySubTypeId).Select(g => new { g.Key, C = g.Count() })
                .ToDictionaryAsync(x => x.Key, x => x.C);
            return View(types);
        }

        [HttpPost("Settings/PropertyTypes/Create")]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> CreateType(string name)
        {
            name = (name ?? "").Trim();
            if (name.Length == 0 || name.Length > 80)
            {
                TempData["Error"] = "Type name is required (max 80 characters).";
                return RedirectToAction(nameof(Types));
            }
            var orgId = OrgId;
            if (await _db.PropertyTypes.AnyAsync(t => t.OrganizationId == orgId && t.Name == name))
            {
                TempData["Error"] = $"A type called '{name}' already exists.";
                return RedirectToAction(nameof(Types));
            }
            var newType = new PropertyType { OrganizationId = orgId, Name = name };
            _db.PropertyTypes.Add(newType);
            await _db.SaveChangesAsync();
            // Every type needs at least one sub type so properties of that type can be created.
            _db.PropertySubTypes.Add(new PropertySubType { OrganizationId = orgId, PropertyTypeId = newType.Id, Name = GeneralSubType, IsActive = true });
            await _db.SaveChangesAsync();
            await OpsSupport.LogAuditAsync(_db, Actor, "Property", "Property Type Created", "New property type: " + name);
            TempData["Success"] = $"Type '{name}' added.";
            return RedirectToAction(nameof(Types));
        }

        [HttpPost("Settings/PropertyTypes/Rename")]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> RenameType(int typeId, string name)
        {
            name = (name ?? "").Trim();
            var t = await _db.PropertyTypes.FirstOrDefaultAsync(x => x.Id == typeId);
            if (!_db.IsInCurrentTenant(t))
            {
                TempData["Error"] = "Type not found.";
                return RedirectToAction(nameof(Types));
            }
            if (name.Length == 0 || name.Length > 80)
            {
                TempData["Error"] = "Type name is required (max 80 characters).";
                return RedirectToAction(nameof(Types));
            }
            if (await _db.PropertyTypes.AnyAsync(x => x.OrganizationId == t!.OrganizationId && x.Name == name && x.Id != typeId))
            {
                TempData["Error"] = $"A type called '{name}' already exists.";
                return RedirectToAction(nameof(Types));
            }
            var old = t!.Name;
            t.Name = name;
            await _db.SaveChangesAsync();
            await OpsSupport.LogAuditAsync(_db, Actor, "Property", "Property Type Renamed", $"{old} -> {name}");
            TempData["Success"] = $"Type renamed to '{name}'.";
            return RedirectToAction(nameof(Types));
        }

        [HttpPost("Settings/PropertyTypes/Delete")]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> DeleteType(int typeId)
        {
            var t = await _db.PropertyTypes.FirstOrDefaultAsync(x => x.Id == typeId);
            if (!_db.IsInCurrentTenant(t))
            {
                TempData["Error"] = "Type not found.";
                return RedirectToAction(nameof(Types));
            }
            var inUse = await _db.Properties.CountAsync(p => p.PropertyTypeId == typeId);
            if (inUse > 0)
            {
                TempData["Error"] = $"'{t!.Name}' is used by {inUse} propert{(inUse == 1 ? "y" : "ies")} and cannot be deleted. Rename it or move those properties first.";
                return RedirectToAction(nameof(Types));
            }
            _db.PropertyTypes.Remove(t!);
            await _db.SaveChangesAsync();
            await OpsSupport.LogAuditAsync(_db, Actor, "Property", "Property Type Deleted", "Deleted property type: " + t!.Name);
            TempData["Success"] = $"Type '{t.Name}' deleted.";
            return RedirectToAction(nameof(Types));
        }

        // ---- property sub types (Settings) ---------------------------------------------

        private async Task<PropertySubType?> LoadSubTypeAsync(int subTypeId)
        {
            var s = await _db.PropertySubTypes.Include(x => x.PropertyType).FirstOrDefaultAsync(x => x.Id == subTypeId);
            return _db.IsInCurrentTenant(s) && s!.OrganizationId == OrgId ? s : null;
        }

        [HttpPost("Settings/PropertySubTypes/Create")]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> CreateSubType(int typeId, string name)
        {
            name = (name ?? "").Trim();
            var t = await _db.PropertyTypes.FirstOrDefaultAsync(x => x.Id == typeId);
            if (!_db.IsInCurrentTenant(t) || t!.OrganizationId != OrgId)
            {
                TempData["Error"] = "Type not found.";
                return RedirectToAction(nameof(Types));
            }
            if (name.Length == 0 || name.Length > 80)
            {
                TempData["Error"] = "Sub type name is required (max 80 characters).";
                return RedirectToAction(nameof(Types));
            }
            if (await _db.PropertySubTypes.AnyAsync(s => s.OrganizationId == t.OrganizationId && s.PropertyTypeId == typeId && s.Name == name))
            {
                TempData["Error"] = $"'{t.Name}' already has a sub type called '{name}'.";
                return RedirectToAction(nameof(Types));
            }
            _db.PropertySubTypes.Add(new PropertySubType { OrganizationId = t.OrganizationId, PropertyTypeId = typeId, Name = name, IsActive = true });
            await _db.SaveChangesAsync();
            await OpsSupport.LogAuditAsync(_db, Actor, "Property", "Property Sub Type Created", $"New sub type: {t.Name} > {name}");
            TempData["Success"] = $"Sub type '{name}' added under {t.Name}.";
            return RedirectToAction(nameof(Types));
        }

        [HttpPost("Settings/PropertySubTypes/Rename")]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> RenameSubType(int subTypeId, string name)
        {
            name = (name ?? "").Trim();
            var s = await LoadSubTypeAsync(subTypeId);
            if (s == null)
            {
                TempData["Error"] = "Sub type not found.";
                return RedirectToAction(nameof(Types));
            }
            if (name.Length == 0 || name.Length > 80)
            {
                TempData["Error"] = "Sub type name is required (max 80 characters).";
                return RedirectToAction(nameof(Types));
            }
            if (await _db.PropertySubTypes.AnyAsync(x => x.OrganizationId == s.OrganizationId && x.PropertyTypeId == s.PropertyTypeId && x.Name == name && x.Id != subTypeId))
            {
                TempData["Error"] = $"'{s.PropertyType?.Name}' already has a sub type called '{name}'.";
                return RedirectToAction(nameof(Types));
            }
            var old = s.Name;
            s.Name = name;
            await _db.SaveChangesAsync();
            await OpsSupport.LogAuditAsync(_db, Actor, "Property", "Property Sub Type Renamed", $"{s.PropertyType?.Name} > {old} -> {name}");
            TempData["Success"] = $"Sub type renamed to '{name}'.";
            return RedirectToAction(nameof(Types));
        }

        /// <summary>Switch a sub type off (hidden from new/edited properties; existing properties keep it) or back on.</summary>
        [HttpPost("Settings/PropertySubTypes/Toggle")]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> ToggleSubType(int subTypeId)
        {
            var s = await LoadSubTypeAsync(subTypeId);
            if (s == null)
            {
                TempData["Error"] = "Sub type not found.";
                return RedirectToAction(nameof(Types));
            }
            if (s.IsActive && !await _db.PropertySubTypes.AnyAsync(x => x.PropertyTypeId == s.PropertyTypeId && x.IsActive && x.Id != s.Id))
            {
                TempData["Error"] = $"'{s.Name}' is the only active sub type under {s.PropertyType?.Name}. Add or switch on another one first, otherwise no new {s.PropertyType?.Name} properties can be created.";
                return RedirectToAction(nameof(Types));
            }
            s.IsActive = !s.IsActive;
            await _db.SaveChangesAsync();
            await OpsSupport.LogAuditAsync(_db, Actor, "Property", s.IsActive ? "Property Sub Type Switched On" : "Property Sub Type Switched Off", $"{s.PropertyType?.Name} > {s.Name}");
            TempData["Success"] = s.IsActive ? $"Sub type '{s.Name}' switched on." : $"Sub type '{s.Name}' switched off. Properties already using it keep it.";
            return RedirectToAction(nameof(Types));
        }

        [HttpPost("Settings/PropertySubTypes/Delete")]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> DeleteSubType(int subTypeId)
        {
            var s = await LoadSubTypeAsync(subTypeId);
            if (s == null)
            {
                TempData["Error"] = "Sub type not found.";
                return RedirectToAction(nameof(Types));
            }
            var inUse = await _db.Properties.CountAsync(p => p.PropertySubTypeId == subTypeId);
            if (inUse > 0)
            {
                TempData["Error"] = $"'{s.Name}' is used by {inUse} propert{(inUse == 1 ? "y" : "ies")} and cannot be deleted. Switch it off instead.";
                return RedirectToAction(nameof(Types));
            }
            if (!await _db.PropertySubTypes.AnyAsync(x => x.PropertyTypeId == s.PropertyTypeId && x.Id != s.Id))
            {
                TempData["Error"] = $"'{s.Name}' is the last sub type under {s.PropertyType?.Name}. Every type needs at least one sub type.";
                return RedirectToAction(nameof(Types));
            }
            _db.PropertySubTypes.Remove(s);
            await _db.SaveChangesAsync();
            await OpsSupport.LogAuditAsync(_db, Actor, "Property", "Property Sub Type Deleted", $"Deleted sub type: {s.PropertyType?.Name} > {s.Name}");
            TempData["Success"] = $"Sub type '{s.Name}' deleted.";
            return RedirectToAction(nameof(Types));
        }
    }
}
