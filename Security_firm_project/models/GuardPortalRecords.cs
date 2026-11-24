using System.ComponentModel.DataAnnotations;

namespace Security_firm_project.Models
{
    /// <summary>A post on a property that a guard is responsible for during a shift.</summary>
    public class SecurityPost
    {
        public int Id { get; set; }
        public int OrganizationId { get; set; }

        public int PropertyId { get; set; }
        public Property? Property { get; set; }

        [Required, StringLength(120)]
        public string Name { get; set; } = string.Empty;

        [StringLength(1000)]
        public string? Instructions { get; set; }

        /// <summary>Any, Day, or Night.</summary>
        [Required, StringLength(10)]
        public string Shift { get; set; } = "Any";

        public int SortOrder { get; set; }
        public bool IsActive { get; set; } = true;
        public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

        /// <summary>
        /// Legacy read-only "Located at checkpoint" reference on posts that were linked before posts and checkpoints became separate. No new links are made; it can be unlinked.
        /// The post name and on/off state no longer follow the checkpoint.
        /// </summary>
        public int? PatrolCheckpointId { get; set; }
        public PatrolCheckpoint? PatrolCheckpoint { get; set; }
    }

    /// <summary>A guard stationed at a security post (several guards per post, a guard may hold several posts).</summary>
    public class SecurityPostGuard
    {
        public int Id { get; set; }
        public int SecurityPostId { get; set; }
        public SecurityPost SecurityPost { get; set; } = null!;
        public int GuardUserId { get; set; }
        public User GuardUser { get; set; } = null!;
        /// <summary>"Day" or "Night": the shift this guard is stationed for. NULL = the post's own shift (both when the post is Any); older rows.</summary>
        [StringLength(10)]
        public string? Shift { get; set; }
        public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    }

    /// <summary>A notice for guards. PropertyId null means the whole organisation.</summary>
    public class Announcement
    {
        public int Id { get; set; }
        public int OrganizationId { get; set; }

        public int? PropertyId { get; set; }
        public Property? Property { get; set; }

        [Required, StringLength(160)]
        public string Title { get; set; } = string.Empty;

        [Required, StringLength(2000)]
        public string Body { get; set; } = string.Empty;

        [StringLength(120)]
        public string? CreatedBy { get; set; }

        public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
        public DateTime? ExpiresAt { get; set; }

        public ICollection<AnnouncementRead> Reads { get; set; } = new List<AnnouncementRead>();
    }

    public class AnnouncementRead
    {
        public int AnnouncementId { get; set; }
        public Announcement? Announcement { get; set; }

        public int UserId { get; set; }
        public User? User { get; set; }

        public DateTime ReadAt { get; set; } = DateTime.UtcNow;
    }

    /// <summary>A task the outgoing guard leaves for the incoming guard.</summary>
    public class HandoverTask
    {
        public int Id { get; set; }
        public int OrganizationId { get; set; }
        public int ShiftHandoverId { get; set; }
        public ShiftHandover? ShiftHandover { get; set; }

        [Required, StringLength(200)]
        public string Title { get; set; } = string.Empty;

        [StringLength(500)]
        public string? Detail { get; set; }

        public int SortOrder { get; set; }
        public bool Acknowledged { get; set; }
        [StringLength(500)]
        public string? AckNote { get; set; }
    }

    /// <summary>An open incident the outgoing guard recorded, which the incoming guard must acknowledge.</summary>
    public class HandoverIncidentAck
    {
        public int Id { get; set; }
        public int OrganizationId { get; set; }
        public int ShiftHandoverId { get; set; }
        public ShiftHandover? ShiftHandover { get; set; }

        public int DigitalOBId { get; set; }
        public DigitalOB? DigitalOB { get; set; }

        [StringLength(500)]
        public string? Note { get; set; }

        public bool Acknowledged { get; set; }
    }
}
