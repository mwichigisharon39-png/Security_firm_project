using Security_firm_project.Models;

namespace Security_firm_project.Services
{
    /// <summary>
    /// Shared create-user logic for the staff Create User page and the Operations Admin portal.
    /// Always assigns OrganizationId from the caller, never from form input.
    /// </summary>
    public interface IUserProvisioningService
    {
        string? NormalizeRole(string? role);

        Task<UserProvisionResult> CreateAsync(
            int organizationId,
            UserProvisionRequest request,
            UserProvisionOptions options,
            string actor);

        Task<string?> ScopePreviewTextAsync(int organizationId, string? kind, int? regionId, int? zoneId, int? siteId);
    }

    public sealed class UserProvisionRequest
    {
        public string? Role { get; set; }
        public string? FullName { get; set; }
        public string? Email { get; set; }
        public string? Phone { get; set; }
        public string? TemporaryPassword { get; set; }

        public string? GuardName { get; set; }
        public string? WorkId { get; set; }
        public string? GuardEmail { get; set; }
        public string? Password { get; set; }
        public int? RegionId { get; set; }
        public int? ZoneId { get; set; }
        public int? SiteId { get; set; }

        public string? ScopeKind { get; set; }
        public int? ScopeRegionId { get; set; }
        public int? ScopeZoneId { get; set; }
        public int? ScopeSiteId { get; set; }

        public string? Company { get; set; }
        public bool InviteClient { get; set; }
        public List<int>? SiteIds { get; set; }
        public int DayGuardsRequired { get; set; } = 1;
        public int NightGuardsRequired { get; set; } = 1;
        public string? SentByEmail { get; set; }

        /// <summary>Null = existing behaviour (must change on first login when a password is set).</summary>
        public bool? MustChangePassword { get; set; }

        /// <summary>Used when ScopeKind == "multi": several regions / zones / sites the supervisor heads.</summary>
        public List<int>? ScopeRegionIds { get; set; }
        public List<int>? ScopeZoneIds { get; set; }
        public List<int>? ScopeSiteIds { get; set; }

        /// <summary>Client only: properties this client owns (sets Property.ClientUserId).</summary>
        public List<int>? PropertyIds { get; set; }
    }

    public sealed class UserProvisionOptions
    {
        public required IReadOnlyCollection<string> AllowedRoles { get; init; }
        public bool SupervisorScopeRequired { get; init; } = true;
        public bool ClientSitesRequired { get; init; } = true;
        public bool AllowClientInvitation { get; init; } = true;
        public Func<int, Task<bool>>? SiteAllowedAsync { get; init; }
    }

    public sealed class UserProvisionResult
    {
        public List<string> Errors { get; } = new();
        public bool Succeeded => Errors.Count == 0;
        public User? User { get; set; }
        public ClientInvitation? Invitation { get; set; }
        public bool SendSetPasswordLink { get; set; }
        public bool ClientPortal { get; set; }
        public string? Email { get; set; }
        public string Role { get; set; } = "";
        public string? SuccessMessage { get; set; }
        public string? SetPasswordIntro { get; set; }
        public string? SetPasswordKind { get; set; }
    }
}
