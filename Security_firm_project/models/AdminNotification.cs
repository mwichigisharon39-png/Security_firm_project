using System.ComponentModel.DataAnnotations;

namespace Security_firm_project.Models
{
    /// <summary>Persistent per-organisation notification shown to that org's admins (bell + dashboard panel).</summary>
    public class AdminNotification
    {
        public int Id { get; set; }

        public int OrganizationId { get; set; }

        /// <summary>ClientAdded, PropertyCreated or PropertyChangeRequested.</summary>
        [Required, StringLength(40)]
        public string Type { get; set; } = string.Empty;

        [Required, StringLength(300)]
        public string Message { get; set; } = string.Empty;

        [StringLength(300)]
        public string? Link { get; set; }

        [StringLength(120)]
        public string? CreatedBy { get; set; }

        public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

        /// <summary>Null = unread. Read state is shared by the org's admins.</summary>
        public DateTime? ReadAt { get; set; }

        [StringLength(120)]
        public string? ReadBy { get; set; }
    }
}