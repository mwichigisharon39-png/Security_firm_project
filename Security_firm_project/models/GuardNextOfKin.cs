using System.ComponentModel.DataAnnotations;

namespace Security_firm_project.Models
{
    /// <summary>
    /// Emergency contact (next of kin) for a guard. Kept in its own table so a guard can have
    /// several contacts later; for now a unique index on UserId allows one per guard.
    /// </summary>
    public class GuardNextOfKin
    {
        public int Id { get; set; }

        /// <summary>FK to Users.Id (the guard). Cascade delete with the guard.</summary>
        public int UserId { get; set; }
        public User? User { get; set; }

        [Required, MaxLength(150)]
        public string FullName { get; set; } = string.Empty;

        /// <summary>Spouse, Parent, Sibling, Child or Other.</summary>
        [MaxLength(20)]
        public string? Relationship { get; set; }

        /// <summary>Free-text detail, required when Relationship is "Other" (e.g. "Uncle").</summary>
        [MaxLength(60)]
        public string? RelationshipDetail { get; set; }

        /// <summary>Normalised Kenyan number, e.g. +254712345678.</summary>
        [Required, MaxLength(20)]
        public string PhoneNumber { get; set; } = string.Empty;

        /// <summary>Optional second number, normalised the same way as PhoneNumber and never equal to it.</summary>
        [MaxLength(30)]
        public string? AlternatePhoneNumber { get; set; }

        [MaxLength(20)]
        public string? NationalIdNumber { get; set; }

        [MaxLength(150)]
        public string? Email { get; set; }

        [MaxLength(300)]
        public string? PhysicalAddress { get; set; }

        public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
        public DateTime? UpdatedAt { get; set; }

        [MaxLength(256)]
        public string? UpdatedBy { get; set; }

        public string RelationshipDisplay =>
            Relationship == "Other" && !string.IsNullOrWhiteSpace(RelationshipDetail) ? $"Other ({RelationshipDetail})"
            : (Relationship ?? "");
    }
}