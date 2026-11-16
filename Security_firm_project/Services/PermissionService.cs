using System.Security.Claims;
using Microsoft.EntityFrameworkCore;
using Security_firm_project.Data;
using Security_firm_project.Models;

namespace Security_firm_project.Services
{
    public class PermissionService : IPermissionService
    {
        private readonly Security_firm_projectContext _db;
        private Dictionary<string, bool>? _cache;
        private int? _cacheOrgId;

        public PermissionService(Security_firm_projectContext db)
        {
            _db = db;
        }

        public bool Has(ClaimsPrincipal user, string permissionKey) =>
            HasCore(user, permissionKey, async: false, ct: default).GetAwaiter().GetResult();

        public Task<bool> HasAsync(ClaimsPrincipal user, string permissionKey, CancellationToken ct = default) =>
            HasCore(user, permissionKey, async: true, ct);

        private async Task<bool> HasCore(ClaimsPrincipal user, string permissionKey, bool async, CancellationToken ct)
        {
            if (user?.Identity?.IsAuthenticated != true) return false;
            if (user.IsInRole("SuperAdmin") || user.IsInRole("Admin")) return true;

            // 1) Per-user override (UserPermissions) wins for every other role: Granted true/false.
            var userId = UserIdOf(user);
            if (userId > 0)
            {
                var overrides = async ? await LoadOverridesAsync(userId, ct) : LoadOverrides(userId);
                if (overrides.TryGetValue(permissionKey, out var granted)) return granted;
            }

            // 2) Role default. The permissions grid is enforced for Office. Other roles keep their existing
            //    [Authorize(Roles=...)] gates (no override row = unchanged behaviour).
            if (!user.IsInRole("Office")) return true;

            var orgId = OrgIdOf(user);
            if (orgId <= 0) return false;

            var map = async ? await LoadAsync(orgId, "Office", ct) : Load(orgId, "Office");
            return map.TryGetValue(permissionKey, out var allowed) && allowed;
        }

        /// <summary>
        /// What a user of this role gets for each key when they have no override row.
        /// Admin: everything. Office: the org's Roles &amp; permissions grid. Supervisor / Guard / Client and others:
        /// allowed (the grid is not enforced for them; their [Authorize(Roles=...)] gates decide).
        /// </summary>
        public async Task<Dictionary<string, bool>> GetRoleBaselineAsync(int organizationId, string role, CancellationToken ct = default)
        {
            var result = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);
            if (string.Equals(role, "Office", StringComparison.OrdinalIgnoreCase))
            {
                var grid = await GetGridAsync(organizationId, ct);
                var office = grid.TryGetValue("Office", out var inner) ? inner : new Dictionary<string, bool>();
                foreach (var key in PermissionKeys.All)
                    result[key] = office.TryGetValue(key, out var v) && v;
                return result;
            }
            foreach (var key in PermissionKeys.All) result[key] = true;
            return result;
        }

        public async Task<Dictionary<string, bool>> GetUserOverridesAsync(int userId, CancellationToken ct = default)
        {
            var rows = await _db.UserPermissions.AsNoTracking()
                .Where(p => p.UserId == userId)
                .ToListAsync(ct);
            return rows.ToDictionary(r => r.PermissionKey, r => r.Granted, StringComparer.OrdinalIgnoreCase);
        }

        /// <summary>
        /// Stores only the keys whose wanted value differs from the role baseline (others are removed, i.e. back to default).
        /// Only keys in PermissionKeys.OverridableKeysFor(role) are touched. The caller must have checked the user's organisation.
        /// </summary>
        public async Task<int> SaveUserOverridesAsync(int organizationId, int userId, string role, IReadOnlyDictionary<string, bool> wanted, CancellationToken ct = default)
        {
            var keys = PermissionKeys.OverridableKeysFor(role);
            var baseline = await GetRoleBaselineAsync(organizationId, role, ct);
            var existing = await _db.UserPermissions.Where(p => p.UserId == userId).ToListAsync(ct);
            foreach (var key in keys)
            {
                if (!wanted.TryGetValue(key, out var want)) continue;
                var row = existing.FirstOrDefault(r => string.Equals(r.PermissionKey, key, StringComparison.OrdinalIgnoreCase));
                var isDefault = baseline.TryGetValue(key, out var b) && b == want;
                if (isDefault)
                {
                    if (row != null) _db.UserPermissions.Remove(row);
                }
                else if (row == null)
                {
                    _db.UserPermissions.Add(new UserPermission { UserId = userId, PermissionKey = key, Granted = want });
                }
                else
                {
                    row.Granted = want;
                }
            }
            // Rows for keys that do not apply to this role are dropped (e.g. after a role change).
            foreach (var row in existing.Where(r => !keys.Contains(r.PermissionKey, StringComparer.OrdinalIgnoreCase)))
                _db.UserPermissions.Remove(row);
            await _db.SaveChangesAsync(ct);
            _overrideCache.Remove(userId);
            return await _db.UserPermissions.CountAsync(p => p.UserId == userId, ct);
        }

        private static int UserIdOf(ClaimsPrincipal user)
        {
            var raw = user.FindFirst(ClaimTypes.NameIdentifier)?.Value;
            return int.TryParse(raw, out var id) ? id : -1;
        }

        private readonly Dictionary<int, Dictionary<string, bool>> _overrideCache = new();

        private Dictionary<string, bool> LoadOverrides(int userId)
        {
            if (_overrideCache.TryGetValue(userId, out var cached)) return cached;
            Dictionary<string, bool> map;
            try
            {
                map = _db.UserPermissions.AsNoTracking().Where(p => p.UserId == userId).ToList()
                    .ToDictionary(r => r.PermissionKey, r => r.Granted, StringComparer.OrdinalIgnoreCase);
            }
            catch (Microsoft.Data.SqlClient.SqlException ex) when (ex.Number == 208)
            {
                // UserPermissions table not created yet (DB not migrated): behave as "no overrides".
                map = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);
            }
            _overrideCache[userId] = map;
            return map;
        }

        private async Task<Dictionary<string, bool>> LoadOverridesAsync(int userId, CancellationToken ct)
        {
            if (_overrideCache.TryGetValue(userId, out var cached)) return cached;
            Dictionary<string, bool> map;
            try
            {
                var rows = await _db.UserPermissions.AsNoTracking().Where(p => p.UserId == userId).ToListAsync(ct);
                map = rows.ToDictionary(r => r.PermissionKey, r => r.Granted, StringComparer.OrdinalIgnoreCase);
            }
            catch (Microsoft.Data.SqlClient.SqlException ex) when (ex.Number == 208)
            {
                // UserPermissions table not created yet (DB not migrated): behave as "no overrides".
                map = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);
            }
            _overrideCache[userId] = map;
            return map;
        }

        public async Task EnsureDefaultsAsync(int organizationId, CancellationToken ct = default)
        {
            if (organizationId <= 0) return;
            var existing = await _db.RolePermissions.IgnoreQueryFilters()
                .Where(p => p.OrganizationId == organizationId)
                .Select(p => new { p.RoleName, p.PermissionKey })
                .ToListAsync(ct);
            var have = existing
                .Select(p => p.RoleName + "\u0000" + p.PermissionKey)
                .ToHashSet(StringComparer.OrdinalIgnoreCase);

            var added = false;
            foreach (var role in PermissionKeys.SeedRoles)
            {
                foreach (var key in PermissionKeys.All)
                {
                    if (have.Contains(role + "\u0000" + key)) continue;
                    _db.RolePermissions.Add(new RolePermission
                    {
                        OrganizationId = organizationId,
                        RoleName = role,
                        PermissionKey = key,
                        Allowed = PermissionKeys.DefaultAllowed(role, key)
                    });
                    added = true;
                }
            }
            if (added) await _db.SaveChangesAsync(ct);
        }

        public async Task EnsureDefaultsForAllOrgsAsync(CancellationToken ct = default)
        {
            var ids = await _db.Organizations.IgnoreQueryFilters().Select(o => o.Id).ToListAsync(ct);
            foreach (var id in ids)
                await EnsureDefaultsAsync(id, ct);
        }

        public async Task<Dictionary<string, Dictionary<string, bool>>> GetGridAsync(int organizationId, CancellationToken ct = default)
        {
            await EnsureDefaultsAsync(organizationId, ct);
            var rows = await _db.RolePermissions
                .AsNoTracking()
                .Where(p => p.OrganizationId == organizationId)
                .ToListAsync(ct);

            var grid = new Dictionary<string, Dictionary<string, bool>>(StringComparer.OrdinalIgnoreCase);
            foreach (var role in PermissionKeys.SeedRoles)
            {
                var inner = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);
                foreach (var key in PermissionKeys.All)
                {
                    var row = rows.FirstOrDefault(r =>
                        string.Equals(r.RoleName, role, StringComparison.OrdinalIgnoreCase) &&
                        string.Equals(r.PermissionKey, key, StringComparison.OrdinalIgnoreCase));
                    inner[key] = row?.Allowed ?? PermissionKeys.DefaultAllowed(role, key);
                }
                grid[role] = inner;
            }
            return grid;
        }

        public async Task SaveGridAsync(int organizationId, IReadOnlyDictionary<string, IReadOnlyDictionary<string, bool>> grid, CancellationToken ct = default)
        {
            await EnsureDefaultsAsync(organizationId, ct);
            var rows = await _db.RolePermissions
                .Where(p => p.OrganizationId == organizationId)
                .ToListAsync(ct);

            foreach (var role in PermissionKeys.GridRoles)
            {
                if (!grid.TryGetValue(role, out var keys)) continue;
                foreach (var key in PermissionKeys.All)
                {
                    if (!keys.TryGetValue(key, out var allowed)) continue;
                    var row = rows.FirstOrDefault(r =>
                        string.Equals(r.RoleName, role, StringComparison.OrdinalIgnoreCase) &&
                        string.Equals(r.PermissionKey, key, StringComparison.OrdinalIgnoreCase));
                    if (row == null)
                    {
                        _db.RolePermissions.Add(new RolePermission
                        {
                            OrganizationId = organizationId,
                            RoleName = role,
                            PermissionKey = key,
                            Allowed = allowed
                        });
                    }
                    else
                    {
                        row.Allowed = allowed;
                    }
                }
            }
            await _db.SaveChangesAsync(ct);
            _cache = null;
            _cacheOrgId = null;
        }

        private static int OrgIdOf(ClaimsPrincipal user)
        {
            var raw = user.FindFirst("OrganizationId")?.Value;
            return int.TryParse(raw, out var id) ? id : -1;
        }

        private Dictionary<string, bool> Load(int orgId, string role)
        {
            if (_cache != null && _cacheOrgId == orgId) return _cache;
            var rows = _db.RolePermissions.AsNoTracking()
                .Where(p => p.OrganizationId == orgId && p.RoleName == role)
                .ToList();
            _cache = rows.ToDictionary(r => r.PermissionKey, r => r.Allowed, StringComparer.OrdinalIgnoreCase);
            _cacheOrgId = orgId;
            return _cache;
        }

        private async Task<Dictionary<string, bool>> LoadAsync(int orgId, string role, CancellationToken ct)
        {
            if (_cache != null && _cacheOrgId == orgId) return _cache;
            var rows = await _db.RolePermissions.AsNoTracking()
                .Where(p => p.OrganizationId == orgId && p.RoleName == role)
                .ToListAsync(ct);
            _cache = rows.ToDictionary(r => r.PermissionKey, r => r.Allowed, StringComparer.OrdinalIgnoreCase);
            _cacheOrgId = orgId;
            return _cache;
        }
    }
}
