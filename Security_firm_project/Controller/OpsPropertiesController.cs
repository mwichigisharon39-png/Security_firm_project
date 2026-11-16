using System.ComponentModel.DataAnnotations;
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
    }

    public class OpsPropertySiteInput
    {
        [Required(ErrorMessage = "Site name is required.")]
        [StringLength(150)]
        public string Name { get; set; } = string.Empty;

        [StringLength(300)]
        public string? Address { get; set; }

        [Range(-90, 90, ErrorMessage = "Latitude must be between -90 and 90.")]
        public double Latitude { get; set; }

        [Range(-180, 180, ErrorMessage = "Longitude must be between -180 and 180.")]
        public double Longitude { get; set; }

        [Range(10, 5000, ErrorMessage = "Geofence radius must be between 10 and 5000 metres.")]
        public double GeofenceRadiusMeters { get; set; } = 100;

        [Range(0, 1000, ErrorMessage = "Geofence buffer must be between 0 and 1000 metres.")]
        public double GeofenceBufferMeters { get; set; } = 50;

        public int? ZoneId { get; set; }
        public int? SupervisorUserId { get; set; }

        [Range(0, 50, ErrorMessage = "Day guards must be between 0 and 50.")]
        public int DayGuardsRequired { get; set; } = 1;

        [Range(0, 50, ErrorMessage = "Night guards must be between 0 and 50.")]
        public int NightGuardsRequired { get; set; } = 1;
    }

    public class OpsPropertyRow
    {
        public Property Property { get; set; } = null!;
        public string TypeName { get; set; } = "";
        public string SubTypeName { get; set; } = "";
        public string? OwnerName { get; set; }
        public int SiteCount { get; set; }
    }

    /// <summary>
    /// Ops portal: properties (with types, owner, contact), sites under a property, property admins,
    /// and property-type settings. OpsAdmin only; everything is scoped to the caller's organisation.
    /// </summary>
    [Authorize(Roles = "OpsAdmin,PropertyAdmin")]
    [Route("Ops")]
    public class OpsPropertiesController : Controller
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

        public OpsPropertiesController(Security_firm_projectContext db)
        {
            _db = db;
        }

        private int OrgId => OpsAccess.OrgId(User);
        private string Actor => OpsAccess.Actor(User);

        public override void OnActionExecuting(ActionExecutingContext context)
        {
            if (!OpsAccess.IsOpsAdmin(User))
            {
                context.Result = Redirect("/Ops/ComingSoon");
                return;
            }
            ViewBag.OpsOrgName = OpsAccess.OrgName(User);
            ViewBag.OpsUserName = Actor;
            ViewBag.OpsRole = "Operations Admin";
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
            var p = await _db.Properties.Include(x => x.PropertyType).Include(x => x.PropertySubType).FirstOrDefaultAsync(x => x.Id == id);
            return _db.IsInCurrentTenant(p) ? p : null;
        }

        /// <param name="keepSubTypeId">The property's saved sub type: still offered on edit even if it was switched off.</param>
        private async Task FillPropertyFormAsync(int? keepSubTypeId = null)
        {
            await EnsureDefaultTypesAsync();
            ViewBag.Types = await OrgTypesAsync();
            ViewBag.SubTypes = (await OrgSubTypesAsync())
                .Where(s => s.IsActive || (keepSubTypeId is int k && s.Id == k)).ToList();
            ViewBag.Clients = await OrgUsersInRoleAsync("Client");
        }

        /// <param name="currentSubTypeId">On edit, the saved sub type (allowed even if it has since been switched off).</param>
        private async Task ValidatePropertyAsync(OpsPropertyInput input, int? currentSubTypeId = null)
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
                ModelState.AddModelError(nameof(input.ClientUserId), "Owner must be a client in your organisation.");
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
        }

        // ---- list ----------------------------------------------------------------------

        [HttpGet("Properties")]
        public async Task<IActionResult> Index(int? typeId, int? subTypeId, string? status)
        {
            await EnsureDefaultTypesAsync();
            var orgId = OrgId;
            var q = _db.Properties.AsNoTracking().Include(p => p.PropertyType).Include(p => p.PropertySubType).Where(p => p.OrganizationId == orgId);
            if (typeId is int t && t > 0) q = q.Where(p => p.PropertyTypeId == t);
            if (subTypeId is int st && st > 0) q = q.Where(p => p.PropertySubTypeId == st);
            if (status == "active") q = q.Where(p => p.IsActive);
            else if (status == "inactive") q = q.Where(p => !p.IsActive);
            var props = await q.OrderBy(p => p.Name).ToListAsync();

            var ids = props.Select(p => p.Id).ToList();
            var siteCounts = await _db.Site.Where(s => s.PropertyId != null && ids.Contains(s.PropertyId.Value))
                .GroupBy(s => s.PropertyId!.Value).Select(g => new { g.Key, C = g.Count() })
                .ToDictionaryAsync(x => x.Key, x => x.C);
            var ownerIds = props.Where(p => p.ClientUserId != null).Select(p => p.ClientUserId!.Value).Distinct().ToList();
            var owners = await _db.Users.AsNoTracking().Where(u => ownerIds.Contains(u.Id) && u.OrganizationId == orgId)
                .ToDictionaryAsync(u => u.Id, u => Label(u));

            var rows = props.Select(p => new OpsPropertyRow
            {
                Property = p,
                TypeName = p.PropertyType?.Name ?? "",
                SubTypeName = p.PropertySubType?.Name ?? "",
                OwnerName = p.ClientUserId is int oid && owners.TryGetValue(oid, out var n) ? n : null,
                SiteCount = siteCounts.TryGetValue(p.Id, out var c) ? c : 0
            }).ToList();

            ViewBag.Types = await OrgTypesAsync();
            ViewBag.SubTypes = await OrgSubTypesAsync();
            ViewBag.TypeId = typeId;
            ViewBag.SubTypeId = subTypeId;
            ViewBag.Status = status;
            return View(rows);
        }

        // ---- create / edit -------------------------------------------------------------

        [HttpGet("Properties/Create")]
        public async Task<IActionResult> Create()
        {
            await FillPropertyFormAsync();
            return View("Edit", new OpsPropertyInput());
        }

        [HttpPost("Properties/Create")]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Create(OpsPropertyInput input)
        {
            await ValidatePropertyAsync(input);
            if (!ModelState.IsValid)
            {
                await FillPropertyFormAsync();
                return View("Edit", input);
            }
            var p = new Property { OrganizationId = OrgId, CreatedAt = DateTime.UtcNow };
            Apply(input, p);
            _db.Properties.Add(p);
            await _db.SaveChangesAsync();
            await OpsSupport.LogAuditAsync(_db, Actor, "Property", "Property Created", $"New property: {p.Name} (ID {p.Id})");
            TempData["Success"] = $"Property '{p.Name}' created. Add its first site below.";
            return RedirectToAction(nameof(Detail), new { id = p.Id });
        }

        [HttpGet("Properties/{id:int}/Edit")]
        public async Task<IActionResult> Edit(int id)
        {
            var p = await LoadPropertyAsync(id);
            if (p == null) return NotFound();
            await FillPropertyFormAsync(p.PropertySubTypeId);
            return View(new OpsPropertyInput
            {
                Id = p.Id, Name = p.Name, PropertyTypeId = p.PropertyTypeId, PropertySubTypeId = p.PropertySubTypeId, Address = p.Address,
                ClientUserId = p.ClientUserId, ContactName = p.ContactName, ContactPhone = p.ContactPhone,
                ContactEmail = p.ContactEmail, IsActive = p.IsActive
            });
        }

        [HttpPost("Properties/{id:int}/Edit")]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Edit(int id, OpsPropertyInput input)
        {
            var p = await LoadPropertyAsync(id);
            if (p == null) return NotFound();
            input.Id = id;
            await ValidatePropertyAsync(input, p.PropertySubTypeId);
            if (!ModelState.IsValid)
            {
                await FillPropertyFormAsync(p.PropertySubTypeId);
                return View(input);
            }
            Apply(input, p);
            await _db.SaveChangesAsync();
            await OpsSupport.LogAuditAsync(_db, Actor, "Property", "Property Updated", $"Property updated: {p.Name} (ID {p.Id})");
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
            ViewBag.Owner = p.ClientUserId is int cid
                ? await _db.Users.AsNoTracking().FirstOrDefaultAsync(u => u.Id == cid && u.OrganizationId == orgId)
                : null;
            ViewBag.Sites = await _db.Site.AsNoTracking()
                .Include(s => s.Zone)!.ThenInclude(z => z!.Region)
                .Include(s => s.SupervisorUser)
                .Where(s => s.PropertyId == id).OrderBy(s => s.Name).ToListAsync();
            var adminIds = await _db.PropertyAdmins.Where(a => a.PropertyId == id).Select(a => a.UserId).ToListAsync();
            ViewBag.Admins = await _db.Users.AsNoTracking()
                .Where(u => adminIds.Contains(u.Id) && u.OrganizationId == orgId)
                .OrderBy(u => u.Username).ToListAsync();
            ViewBag.AvailableAdmins = (await OrgUsersInRoleAsync(OpsAccess.PropertyAdmin))
                .Where(u => !adminIds.Contains(u.Id)).ToList();
            return View(p);
        }

        // ---- property admins -----------------------------------------------------------

        [HttpPost("Properties/{id:int}/Admins/Add")]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> AddAdmin(int id, int userId)
        {
            var p = await LoadPropertyAsync(id);
            if (p == null) return NotFound();
            if (!await IsOrgUserInRoleAsync(userId, OpsAccess.PropertyAdmin))
            {
                TempData["Error"] = "Choose a Property Admin user from your organisation.";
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

        // ---- create site under a property ----------------------------------------------

        private async Task FillSiteFormAsync(Property p)
        {
            var orgId = OrgId;
            ViewBag.Property = p;
            ViewBag.Zones = await _db.Zones.Include(z => z.Region).Where(z => z.OrganizationId == orgId).OrderBy(z => z.Name).ToListAsync();
            ViewBag.Supervisors = await OrgUsersInRoleAsync("Supervisor");
        }

        [HttpGet("Properties/{id:int}/Sites/Create")]
        public async Task<IActionResult> CreateSite(int id)
        {
            var p = await LoadPropertyAsync(id);
            if (p == null) return NotFound();
            await FillSiteFormAsync(p);
            return View(new OpsPropertySiteInput { Address = p.Address });
        }

        [HttpPost("Properties/{id:int}/Sites/Create")]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> CreateSite(int id, OpsPropertySiteInput input)
        {
            var p = await LoadPropertyAsync(id);
            if (p == null) return NotFound();
            if (Math.Abs(input.Latitude) < 0.000001 && Math.Abs(input.Longitude) < 0.000001)
                ModelState.AddModelError(nameof(input.Latitude), "Set the site's map location (latitude/longitude cannot both be 0).");
            int? zid = input.ZoneId is > 0 ? input.ZoneId : null;
            if (zid is int z && !_db.IsInCurrentTenant(await _db.Zones.FirstOrDefaultAsync(x => x.Id == z)))
                ModelState.AddModelError(nameof(input.ZoneId), "Zone not found.");
            int? sid = input.SupervisorUserId is > 0 ? input.SupervisorUserId : null;
            if (sid is int su && !await IsOrgUserInRoleAsync(su, "Supervisor"))
                ModelState.AddModelError(nameof(input.SupervisorUserId), "Supervisor must be a supervisor in your organisation.");
            if (!ModelState.IsValid)
            {
                await FillSiteFormAsync(p);
                return View(input);
            }
            var site = new Site
            {
                Name = input.Name.Trim(),
                Address = input.Address?.Trim() ?? string.Empty,
                Latitude = input.Latitude,
                Longitude = input.Longitude,
                GeofenceRadiusMeters = input.GeofenceRadiusMeters,
                GeofenceBufferMeters = input.GeofenceBufferMeters,
                ZoneId = zid,
                SupervisorUserId = sid,
                DayGuardsRequired = GuardCoverage.Clamp(input.DayGuardsRequired),
                NightGuardsRequired = GuardCoverage.Clamp(input.NightGuardsRequired),
                ClientUserId = p.ClientUserId ?? 0,
                OrganizationId = OrgId,
                PropertyId = p.Id
            };
            _db.Site.Add(site);
            await _db.SaveChangesAsync();
            await OpsSupport.LogAuditAsync(_db, Actor, "Site", "Site Created", $"New site {site.Name} (ID {site.Id}) under property {p.Name} (ID {p.Id})");
            TempData["Success"] = $"Site '{site.Name}' added to {p.Name}.";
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
