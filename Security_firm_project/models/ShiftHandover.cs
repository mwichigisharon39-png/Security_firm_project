using System.ComponentModel.DataAnnotations;

namespace Security_firm_project.Models
{
    /// <summary>
    /// One guard-to-guard shift handover at a property. Created when the outgoing guard submits the handover form,
    /// or by the handover monitor when nobody has relieved a guard 15 min after the shift end ("No relief").
    /// Times are stored in UTC (like Attendance); ShiftDate is the EAT calendar date the shift started on.
    /// Checklist answers and the auto summary are JSON snapshots, so later edits to the property's checklist
    /// or to OB/patrol data never change a signed-off handover.
    /// </summary>
    public class ShiftHandover
    {
        public int Id { get; set; }
        public int OrganizationId { get; set; }

        public int PropertyId { get; set; }
        public Property? Property { get; set; }

        /// <summary>EAT date the outgoing shift started on (midnight).</summary>
        [DataType(DataType.Date)]
        public DateTime ShiftDate { get; set; }

        [Required, StringLength(60)]
        public string ShiftName { get; set; } = "Day";

        /// <summary>Outgoing shift start / end (UTC).</summary>
        public DateTime ShiftStartUtc { get; set; }
        public DateTime ShiftEndUtc { get; set; }

        // ---- outgoing guard
        public int? OutgoingGuardUserId { get; set; }
        [Required, StringLength(120)]
        public string OutgoingGuardId { get; set; } = string.Empty;
        public int? OutgoingAttendanceId { get; set; }

        /// <summary>"Normal" (all normal) or "Issues".</summary>
        [StringLength(20)]
        public string? PropertyStatus { get; set; }
        [StringLength(1000)]
        public string? OutgoingNotes { get; set; }
        /// <summary>JSON list of { item, status (Present/Missing/Damaged), note }.</summary>
        public string? OutgoingChecklistJson { get; set; }
        /// <summary>JSON snapshot of the auto shift summary (OB entries, open incidents, patrol rounds, visitors on site).</summary>
        public string? SummaryJson { get; set; }
        /// <summary>When the outgoing guard submitted the form (null = created by the monitor, not yet submitted).</summary>
        public DateTime? SubmittedAt { get; set; }
        public DateTime? OutgoingCheckedOutAt { get; set; }
        /// <summary>Minutes the outgoing guard stayed past the shift end (check-out or now while still on site).</summary>
        public int? ExtraMinutes { get; set; }

        // ---- incoming guard
        public int? IncomingGuardUserId { get; set; }
        [StringLength(120)]
        public string? IncomingGuardId { get; set; }
        public int? IncomingAttendanceId { get; set; }
        public DateTime? IncomingCheckedInAt { get; set; }
        public string? IncomingChecklistJson { get; set; }
        [StringLength(1000)]
        public string? IncomingNotes { get; set; }
        public DateTime? TakenOverAt { get; set; }
        /// <summary>OB entry raised when the takeover found a problem.</summary>
        public int? IssueOBId { get; set; }

        /// <summary>Submitted, Accepted, AcceptedWithIssues, NoRelief, Covered.</summary>
        [Required, StringLength(30)]
        public string Status { get; set; } = "Submitted";

        // ---- no relief / cover
        public DateTime? NoReliefAt { get; set; }
        public DateTime? UrgentAlertedAt { get; set; }
        public DateTime? CoveredAt { get; set; }
        public int? TimeToCoverMinutes { get; set; }

        // ---- review / sign-off (supervisor or operations)
        [StringLength(120)]
        public string? ReviewedBy { get; set; }
        [StringLength(30)]
        public string? ReviewedRole { get; set; }
        public DateTime? ReviewedAt { get; set; }
        [StringLength(500)]
        public string? ReviewNote { get; set; }

        // ---- post-level handover and supervisor override
        /// <summary>The security post this handover belongs to (null = property-level, no post could be resolved).</summary>
        public int? SecurityPostId { get; set; }
        public SecurityPost? SecurityPost { get; set; }

        /// <summary>Supervisor / admin who released the outgoing guard without the incoming guard accepting.</summary>
        [StringLength(256)]
        public string? OverriddenBy { get; set; }
        public DateTime? OverriddenAt { get; set; }
        [StringLength(500)]
        public string? OverrideReason { get; set; }

        // NAN-21: supervisor-held handover ("Via supervisor"). The outgoing guard's relief has not checked in, so the handover
        // goes to every supervisor linked to the property; the first to acknowledge holds it and picks a substitute, who
        // receives it automatically at check-in and confirms or flags each item. GuardToGuard = the normal direct handover.
        /// <summary>"GuardToGuard" (default) or "ViaSupervisor".</summary>
        [Required, StringLength(20)]
        public string HandoverType { get; set; } = "GuardToGuard";
        /// <summary>When the outgoing guard sent the handover to the supervisors.</summary>
        public DateTime? SentToSupervisorAt { get; set; }
        /// <summary>Supervisor (or operations user) who acknowledged it first, and when.</summary>
        [StringLength(256)]
        public string? HeldBy { get; set; }
        public DateTime? HeldAt { get; set; }
        /// <summary>Substitute guard picked by the supervisor; their check-in at the property attaches the handover.</summary>
        public int? SubstituteGuardUserId { get; set; }
        [StringLength(120)]
        public string? SubstituteGuardId { get; set; }
        [StringLength(256)]
        public string? SubstituteAssignedBy { get; set; }
        public DateTime? SubstituteAssignedAt { get; set; }

        public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
        public DateTime? UpdatedAt { get; set; }
    }

    /// <summary>
    /// A keys/equipment checklist item for shift handovers. PropertyId null = the organisation's default list,
    /// used by every property that has no items of its own.
    /// </summary>
    public class PropertyHandoverItem
    {
        public int Id { get; set; }
        public int OrganizationId { get; set; }

        public int? PropertyId { get; set; }
        public Property? Property { get; set; }

        /// <summary>Set = this item belongs to one security post (post list beats the property list).</summary>
        public int? SecurityPostId { get; set; }
        public SecurityPost? SecurityPost { get; set; }

        [Required, StringLength(120)]
        public string Name { get; set; } = string.Empty;

        /// <summary>Expected count, e.g. 2 for "Gate keys x2" (optional).</summary>
        public int? Quantity { get; set; }

        public int SortOrder { get; set; }
        public bool IsActive { get; set; } = true;
        public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    }
}
