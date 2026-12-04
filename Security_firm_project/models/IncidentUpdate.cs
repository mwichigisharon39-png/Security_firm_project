using System.ComponentModel.DataAnnotations;

namespace Security_firm_project.Models
{
    /// <summary>Timeline entry for a Digital OB incident (Reported, Update, ReadyForReview, Recommend, PriorityChange, Acknowledged, Escalated, Resolved, Verified, Reopened).</summary>
    public class IncidentUpdate
    {
        public int Id { get; set; }

        public int OrganizationId { get; set; }

        public int DigitalOBId { get; set; }
        public DigitalOB? DigitalOB { get; set; }

        [Required, StringLength(120)]
        public string Author { get; set; } = string.Empty;

        /// <summary>Admin, Supervisor, Guard or System.</summary>
        [Required, StringLength(20)]
        public string AuthorRole { get; set; } = "System";

        [Required, StringLength(30)]
        public string Type { get; set; } = "Update";

        [StringLength(1000)]
        public string? Note { get; set; }

        /// <summary>Optional photo (protected; served via /Incidents/Detail?handler=Photo).</summary>
        [StringLength(300)]
        public string? PhotoPath { get; set; }

        /// <summary>True when the photo was removed (keep period, an admin delete, or a record delete). PhotoPath is then null.</summary>
        public bool PhotoRemoved { get; set; }

        public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    }
}
