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

        Task<string?> ScopePreviewTextAsync(int organizationId, string? kind, int? regionId, int? zoneId, int? propertyId);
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
        public int? PropertyId { get; set; }

        public string? ScopeKind { get; set; }
        public int? ScopeRegionId { get; set; }
        public int? ScopeZoneId { get; set; }
        public int? ScopePropertyId { get; set; }

        public string? Company { get; set; }
        public bool InviteClient { get; set; }
        public List<int>? PropertyIds { get; set; }
        public int DayGuardsRequired { get; set; } = 1;
        public int NightGuardsRequired { get; set; } = 1;
        public string? SentByEmail { get; set; }

        /// <summary>Null = existing behaviour (must change on first login when a password is set).</summary>
        public bool? MustChangePassword { get; set; }

        /// <summary>Used when ScopeKind == "multi": several regions / zones / properties the supervisor heads.</summary>
        public List<int>? ScopeRegionIds { get; set; }
        public List<int>? ScopeZoneIds { get; set; }
        public List<int>? ScopePropertyIds { get; set; }
        /// <summary>NAN-47: properties Ops left ticked in the zone / region tick list. Only read when <see cref="ScopeZoneTicksConfirmed"/> is true
        /// (no confirmation = every property in the picked zones and regions).</summary>
        public List<int>? ScopeZonePropertyIds { get; set; }
        public bool ScopeZoneTicksConfirmed { get; set; }

        /// <summary>Client only: properties this client owns (sets Property.ClientUserId).</summary>

        /// <summary>Guard photos: optional registered photo for a new guard, read and checked by the controller. Never bound from the form.</summary>
        [Microsoft.AspNetCore.Mvc.ModelBinding.BindNever]
        public GuardProfilePhotos.Photo? GuardPhoto { get; set; }
    }

    public sealed class UserProvisionOptions
    {
        public required IReadOnlyCollection<string> AllowedRoles { get; init; }
        public bool SupervisorScopeRequired { get; init; } = true;
        public bool ClientPropertiesRequired { get; init; } = true;
        public bool AllowClientInvitation { get; init; } = true;
        public Func<int, Task<bool>>? PropertyAllowedAsync { get; init; }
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
