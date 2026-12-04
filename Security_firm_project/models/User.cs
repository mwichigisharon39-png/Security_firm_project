using System.ComponentModel.DataAnnotations;

namespace Security_firm_project.Models
{
    public class User
    {
        public int Id { get; set; }

        public string? Username { get; set; }

        public string? PhoneNumber { get; set; }

        // NAN-28: optional second contact number (clients: 'Another contact number').
        [StringLength(30)]
        public string? SecondaryPhoneNumber { get; set; }

        [EmailAddress]
        public string? Email { get; set; }

        // Store a salted hash (PasswordHasher<T> output)
        [Required]
        public string PasswordHash { get; set; } = null!;

        [Required]
        public string Role { get; set; } = null!;

        // Optional extra info preserved from the old static dictionary
        // Display mirror of the allocated property's name (real link: AssignedPropertyId; refreshed on rename).
        public string? AssignedProperty { get; set; }

        // Property this user is allocated to. NULL = unallocated. FK -> Properties, ON DELETE SET NULL.
        public int? AssignedPropertyId { get; set; }
        public string? Region { get; set; }

        // Work ID / guard number, e.g. "202" for login "Ronoo.202". Unique per organization when set.
        [StringLength(30)]
        public string? WorkId { get; set; }

        // Multi-tenancy: which org this user belongs to (null = unassigned)
        public int? OrganizationId { get; set; }

        // Navigation: supervisor zones (many-to-many)
        public ICollection<SupervisorZone> SupervisorZones { get; set; } = new List<SupervisorZone>();

        // Many-to-many: supervisor heads whole regions
        public ICollection<SupervisorRegion> SupervisorRegions { get; set; } = new List<SupervisorRegion>();

        // When true, user must set a new password before using the app (admin-issued temp password).
        public bool MustChangePassword { get; set; }

        // When true, ordinary (non-urgent) browser pushes are sent. Urgent pushes do not use this switch.
        public bool OrdinaryPush { get; set; }

        // NAN-24 sign-in protection. Wrong attempts since the last success; reset on success or when the lock starts.
        public int FailedLoginCount { get; set; }

        // Locked until this UTC time after too many wrong attempts (Auth:LockoutThreshold / Auth:LockoutMinutes). NULL = not locked.
        public DateTime? LockoutEndUtc { get; set; }

        // Switched off by an Operations Admin or the super admin. Cannot sign in on any page; the account and its history stay.
        public bool IsDisabled { get; set; }

        /// <summary>NAN-43: the guard's weekly off days, e.g. "Tue" or "Sat,Sun" (warning only in pickers).</summary>
        [MaxLength(30)]
        public string? WeeklyOffDays { get; set; }

        /// <summary>Site managers: the supervisor who added this site manager (FK -> Users, no cascade). NULL for everyone else.</summary>
        public int? ReportsToUserId { get; set; }

        /// <summary>Guard photos: registered (profile) photo, web path under /uploads/guard-profile/. Private: served only through access-checked routes.</summary>
        [MaxLength(260)]
        public string? ProfilePhotoPath { get; set; }

        /// <summary>When the profile photo was taken or replaced (UTC).</summary>
        public DateTime? ProfilePhotoUpdatedAt { get; set; }

        /// <summary>Who took or replaced the profile photo.</summary>
        [MaxLength(256)]
        public string? ProfilePhotoUpdatedBy { get; set; }
    }
}
