using System.ComponentModel.DataAnnotations;

namespace Security_firm_project.Models
{
    public class User
    {
        public int Id { get; set; }

        public string? Username { get; set; }

        public string? PhoneNumber { get; set; }

        [EmailAddress]
        public string? Email { get; set; }

        // Store a salted hash (PasswordHasher<T> output)
        [Required]
        public string PasswordHash { get; set; } = null!;

        [Required]
        public string Role { get; set; } = null!;

        // Optional extra info preserved from the old static dictionary
        public string? AssignedSite { get; set; }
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
    }
}
