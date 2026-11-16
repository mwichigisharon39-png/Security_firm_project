using System.ComponentModel.DataAnnotations;

namespace Security_firm_project.Models
{
    /// <summary>In-app notification for one user (supervisors and guards; admins use AdminNotification).</summary>
    public class UserNotification
    {
        public int Id { get; set; }

        public int OrganizationId { get; set; }

        public int UserId { get; set; }
        public User? User { get; set; }

        [Required, StringLength(40)]
        public string Type { get; set; } = string.Empty;

        [Required, StringLength(300)]
        public string Message { get; set; } = string.Empty;

        [StringLength(300)]
        public string? Link { get; set; }

        public bool IsUrgent { get; set; }

        public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
        public DateTime? ReadAt { get; set; }
    }
}
