using System.Security.Claims;

namespace Security_firm_project.Services
{
    public interface IPermissionService
    {
        bool Has(ClaimsPrincipal user, string permissionKey);
        Task<bool> HasAsync(ClaimsPrincipal user, string permissionKey, CancellationToken ct = default);
        Task EnsureDefaultsAsync(int organizationId, CancellationToken ct = default);
        Task EnsureDefaultsForAllOrgsAsync(CancellationToken ct = default);
        Task<Dictionary<string, Dictionary<string, bool>>> GetGridAsync(int organizationId, CancellationToken ct = default);
        Task SaveGridAsync(int organizationId, IReadOnlyDictionary<string, IReadOnlyDictionary<string, bool>> grid, CancellationToken ct = default);
        Task<Dictionary<string, bool>> GetRoleBaselineAsync(int organizationId, string role, CancellationToken ct = default);
        Task<Dictionary<string, bool>> GetUserOverridesAsync(int userId, CancellationToken ct = default);
        Task<int> SaveUserOverridesAsync(int organizationId, int userId, string role, IReadOnlyDictionary<string, bool> wanted, CancellationToken ct = default);
    }
}
