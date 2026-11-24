using System.ComponentModel.DataAnnotations;

namespace Security_firm_project.Models
{
    /// <summary>One browser push subscription for one user. The same person on a phone and a laptop has two rows.</summary>
    public class PushSubscription
    {
        public int Id { get; set; }

        public int UserId { get; set; }
        public User? User { get; set; }

        public int OrganizationId { get; set; }

        [Required, StringLength(800)]
        public string Endpoint { get; set; } = string.Empty;

        [Required, StringLength(200)]
        public string P256dh { get; set; } = string.Empty;

        [Required, StringLength(200)]
        public string Auth { get; set; } = string.Empty;

        public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    }
}
