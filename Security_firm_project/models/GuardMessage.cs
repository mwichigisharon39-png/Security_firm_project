using System.ComponentModel.DataAnnotations;

namespace Security_firm_project.Models
{
    /// <summary>
    /// Admin -> guard message or disciplinary warning. Immutable after send (no edit/delete);
    /// follow-ups go into the reply thread. The guard's covering supervisors get a copy (GuardMessageCopy).
    /// </summary>
    public class GuardMessage
    {
        public int Id { get; set; }

        public int OrganizationId { get; set; }

        /// <summary>Recipient user id (a guard, or a supervisor when RecipientRole == "Supervisor"). Name kept for compatibility.</summary>
        public int GuardUserId { get; set; }

        /// <summary>"Guard" (default; covering supervisors CC'd) or "Supervisor" (admin -> supervisor; no CC).</summary>
        [Required, StringLength(20)]
        public string RecipientRole { get; set; } = "Guard";

        /// <summary>Recipient display name at send time (canonical guard id / supervisor username).</summary>
        [Required, StringLength(120)]
        public string GuardName { get; set; } = string.Empty;

        public int? SenderUserId { get; set; }

        [Required, StringLength(120)]
        public string SenderName { get; set; } = string.Empty;

        /// <summary>General notice, Verbal warning, Written warning, Final warning, Commendation.</summary>
        [Required, StringLength(30)]
        public string Type { get; set; } = "General notice";

        [Required, StringLength(200)]
        public string Subject { get; set; } = string.Empty;

        [Required, StringLength(4000)]
        public string Body { get; set; } = string.Empty;

        public int? DigitalOBId { get; set; }

        /// <summary>Optional attendance date the message refers to (date only).</summary>
        public DateTime? AttendanceDate { get; set; }

        /// <summary>Same value on every message of one bulk send (property/zone general notice).</summary>
        [StringLength(40)]
        public string? BulkKey { get; set; }

        /// <summary>e.g. "No supervisor copied" when the guard's property has no covering supervisor.</summary>
        [StringLength(200)]
        public string? CcNote { get; set; }

        public DateTime SentAt { get; set; } = DateTime.UtcNow;
        public DateTime? ReadAt { get; set; }
        public DateTime? AcknowledgedAt { get; set; }

        /// <summary>Guard's response / appeal (set once).</summary>
        [StringLength(2000)]
        public string? ResponseText { get; set; }
        public DateTime? ResponseAt { get; set; }

        public List<GuardMessageCopy> Copies { get; set; } = new();
        public List<GuardMessageReply> Replies { get; set; } = new();
    }

    /// <summary>CC of a guard message to one supervisor.</summary>
    public class GuardMessageCopy
    {
        public int Id { get; set; }
        public int OrganizationId { get; set; }
        public int GuardMessageId { get; set; }
        public GuardMessage? GuardMessage { get; set; }
        public int SupervisorUserId { get; set; }
        [StringLength(120)]
        public string SupervisorName { get; set; } = string.Empty;
        public DateTime? ReadAt { get; set; }
    }

    /// <summary>Thread entry on a guard message (admin follow-up, supervisor comment, guard reply). Immutable.</summary>
    public class GuardMessageReply
    {
        public int Id { get; set; }
        public int OrganizationId { get; set; }
        public int GuardMessageId { get; set; }
        public GuardMessage? GuardMessage { get; set; }
        public int? AuthorUserId { get; set; }
        [Required, StringLength(120)]
        public string Author { get; set; } = string.Empty;
        [Required, StringLength(20)]
        public string AuthorRole { get; set; } = string.Empty;
        /// <summary>Reply, Appeal, Acknowledged, Comment, FollowUp.</summary>
        [StringLength(20)]
        public string Kind { get; set; } = "Reply";
        [Required, StringLength(2000)]
        public string Body { get; set; } = string.Empty;
        public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    }
}
