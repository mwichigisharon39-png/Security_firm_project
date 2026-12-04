using System.ComponentModel.DataAnnotations;

namespace Security_firm_project.Models
{
    /// <summary>
    /// NAN6b: an optional additional contact for a client (e.g. a relative, caretaker or office manager), edited on Ops Users > Clients.
    /// Separate from Property.ContactName/Phone/Email, which the Properties page keeps copying from the client.
    /// </summary>
    public class ClientContact
    {
        public int Id { get; set; }
        public int OrganizationId { get; set; }

        /// <summary>FK to Users.Id (the client). Cascade delete with the client.</summary>
        public int ClientUserId { get; set; }
        public User? ClientUser { get; set; }

        /// <summary>Optional: the property this contact is for (null = all the client's properties). No DB FK.</summary>
        public int? PropertyId { get; set; }

        [Required, MaxLength(150)]
        public string FullName { get; set; } = string.Empty;

        /// <summary>Optional relationship or role, e.g. Spouse, Caretaker, Office manager.</summary>
        [MaxLength(60)]
        public string? Relationship { get; set; }

        /// <summary>Format-checked only (may be shared with other people).</summary>
        [MaxLength(20)]
        public string? PhoneNumber { get; set; }

        [MaxLength(150)]
        public string? Email { get; set; }

        public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
        public DateTime? UpdatedAt { get; set; }

        [MaxLength(256)]
        public string? UpdatedBy { get; set; }
    }
}
