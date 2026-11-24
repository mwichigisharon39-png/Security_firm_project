using System.ComponentModel.DataAnnotations;

namespace Security_firm_project.Models
{
    public class DigitalOB
    {
        public int Id { get; set; }

        [Required]
        public string GuardId { get; set; } = string.Empty;

        [Required]
        public int PropertyId { get; set; }
        public Property? Property { get; set; }

        [Required]
        [Display(Name = "Category")]
        public string IncidentType { get; set; } = "Routine Log"; // e.g., Routine Log, Security Breach, Visitor, Maintenance

        /// <summary>Top-level split of the occurrence book: "Incident" or "Complaint".</summary>
        [Required]
        [Display(Name = "Entry Type")]
        public string EntryType { get; set; } = "Incident";

        [Required]
        [StringLength(1000)]
        public string Description { get; set; } = string.Empty;

        public DateTime Timestamp { get; set; } = DateTime.UtcNow;

        public string Priority { get; set; } = "Low"; // Low, Medium, High, Critical

        /// <summary>Shift the guard was on when logging: "Day" or "Night".</summary>
        [Display(Name = "Shift")]
        public string Shift { get; set; } = "Day";

        // ── Resolution workflow (assigned/managed by Admin & Supervisor) ──
        public string Status { get; set; } = "Open"; // Open, Assigned, Resolved

        [Display(Name = "Assigned Supervisor")]
        public string? AssignedSupervisor { get; set; }

        [Display(Name = "Assigned Admin")]
        public string? AssignedAdmin { get; set; }

        [Display(Name = "Resolution Notes")]
        [StringLength(1000)]
        public string? ResolutionNotes { get; set; }

        [Display(Name = "Resolved At")]
        public DateTime? ResolvedAt { get; set; }

        /// <summary>
        /// Optional relative path to a guard-recorded voice note (e.g. uploads/audio/xxx.webm).
        /// Populated only when the guard chooses to attach a recording.
        /// </summary>
        public string? VoiceNotePath { get; set; }

        /// <summary>
        /// Optional relative path to an incident photo taken/uploaded by the guard (e.g. uploads/incidents/xxx.jpg).
        /// </summary>
        [Display(Name = "Incident Photo")]
        public string? PhotoPath { get; set; }

        /// <summary>Set when the incident photo was deleted after the property's retention period. The incident record is kept.</summary>
        public bool PhotoRemoved { get; set; }

        // ---- Guard assignment for simple (Low/Medium) incidents, managed by the property supervisor ----
        /// <summary>Canonical guard id of the single active assignee (null = not assigned to a guard).</summary>
        [StringLength(120)]
        public string? AssignedGuardId { get; set; }

        /// <summary>Assigned, InProgress or Resolved (null when no guard has been assigned).</summary>
        [StringLength(20)]
        public string? GuardStatus { get; set; }

        [StringLength(120)]
        public string? GuardAssignedBy { get; set; }

        public DateTime? GuardAssignedAt { get; set; }

        [StringLength(500)]
        public string? GuardResolutionNote { get; set; }

        public DateTime? GuardResolvedAt { get; set; }
        /// <summary>Optional supervisor instructions to the assigned guard on how to handle the incident.</summary>
        [StringLength(1000)]
        public string? HandlingInstructions { get; set; }


        /// <summary>Set when a supervisor escalates a simple incident to the admin.</summary>
        public DateTime? EscalatedToAdminAt { get; set; }

        [StringLength(120)]
        public string? EscalatedBy { get; set; }

        [StringLength(500)]
        public string? EscalationNote { get; set; }

        // ---- Follow-up verification of a resolution (Status stays "Resolved"; see IncidentVerification) ----
        /// <summary>Null (never resolved / legacy), Pending, Verified or Reopened.</summary>
        [StringLength(20)]
        public string? VerificationStatus { get; set; }

        /// <summary>Who marked it resolved (user name / canonical guard id). They may not verify their own resolution.</summary>
        [StringLength(120)]
        public string? ResolvedBy { get; set; }

        /// <summary>Optional photo evidence of the resolution (web path under /uploads/incidents).</summary>
        [StringLength(300)]
        public string? ResolutionPhotoPath { get; set; }

        /// <summary>Set when the resolution photo was deleted after the property's retention period. The resolution note is kept.</summary>
        public bool ResolutionPhotoRemoved { get; set; }

        [StringLength(120)]
        public string? VerifiedBy { get; set; }

        public DateTime? VerifiedAt { get; set; }

        [StringLength(500)]
        public string? VerificationNote { get; set; }

        /// <summary>Verification due by (default resolved + 24h).</summary>
        public DateTime? FollowUpDueAt { get; set; }

        /// <summary>Set once the "verification overdue" reminder has been sent.</summary>
        public DateTime? OverdueNotifiedAt { get; set; }

        public int ReopenCount { get; set; }

        // ---- Critical incident controls (see CriticalIncidents) ----
        [StringLength(120)]
        public string? AcknowledgedBy { get; set; }
        public DateTime? AcknowledgedAt { get; set; }

        /// <summary>When the "new Critical incident" admin alert went out (starts the 2h escalation clock; null for legacy rows).</summary>
        public DateTime? CriticalAlertedAt { get; set; }

        /// <summary>Set when no admin acted within 2 hours of the Critical alert.</summary>
        public DateTime? CriticalEscalatedAt { get; set; }

        /// <summary>Last admin acknowledge / update / assign / priority change / resolve.</summary>
        public DateTime? LastAdminActionAt { get; set; }

        [StringLength(120)]
        public string? ReadyForReviewBy { get; set; }
        public DateTime? ReadyForReviewAt { get; set; }

        [StringLength(120)]
        public string? RecommendedResolveBy { get; set; }
        public DateTime? RecommendedResolveAt { get; set; }
        [StringLength(1000)]
        public string? RecommendedResolveNote { get; set; }
    }
}