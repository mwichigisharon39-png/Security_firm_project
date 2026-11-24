using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace Security_firm_project.Models
{
    /// <summary>
    /// A guard's request to leave their post early because of an injury or personal emergency.
    /// Reviewed (approved/rejected) by an Admin or a Supervisor covering the property. Times are UTC
    /// (same basis as Attendance); show them in EAT via EmergencyExitService.ToEat.
    /// </summary>
    public class EmergencyExitRequest
    {
        public static readonly string[] Types = { "Injury", "Medical", "Family/personal emergency", "Other" };

        public int Id { get; set; }

        public int OrganizationId { get; set; }

        /// <summary>Canonical guard id (GuardIdentity.CanonicalId), same as Attendance.GuardId.</summary>
        [Required, StringLength(120)]
        public string GuardId { get; set; } = string.Empty;

        /// <summary>Users.Id of the guard, used for in-app notifications (no FK so deleting a guard keeps history).</summary>
        public int? GuardUserId { get; set; }

        /// <summary>Property from the guard's open check-in, else their assigned property. Null = unknown (admins only).</summary>
        public int? PropertyId { get; set; }
        public Property? Property { get; set; }

        /// <summary>Open Attendance row at the time of the request, if any.</summary>
        public int? AttendanceId { get; set; }

        [Required, StringLength(40)]
        public string Type { get; set; } = "Injury";

        [Required, StringLength(1000)]
        public string Description { get; set; } = string.Empty;

        public bool NeedsMedicalHelp { get; set; }

        public DateTime RequestedAt { get; set; } = DateTime.UtcNow;

        public double? Latitude { get; set; }
        public double? Longitude { get; set; }

        /// <summary>Pending, Approved, Rejected or Cancelled.</summary>
        [Required, StringLength(20)]
        public string Status { get; set; } = "Pending";

        [StringLength(256)]
        public string? ReviewedBy { get; set; }
        public DateTime? ReviewedAt { get; set; }

        [StringLength(1000)]
        public string? ReviewerNote { get; set; }

        /// <summary>Canonical id of the replacement (relief) guard covering the rest of the shift. Set on approval
        /// or later via "Assign replacement". There is no per-guard shift roster in the app, so the cover
        /// assignment is recorded here (the replacement's permanent AssignedProperty is not changed).</summary>
        [StringLength(120)]
        public string? ReliefGuardId { get; set; }
        public int? ReliefGuardUserId { get; set; }
        public DateTime? ReliefAssignedAt { get; set; }
        [StringLength(256)]
        public string? ReliefAssignedBy { get; set; }

        /// <summary>When the replacement checked in at this request's property (UTC), and that Attendance row.
        /// Linked automatically on check-in, or at assignment if they were already checked in there. Cleared on reassignment.</summary>
        public DateTime? ReliefCheckedInAt { get; set; }
        public int? ReliefAttendanceId { get; set; }

        /// <summary>When the guard's open check-in was closed because of this exit (null = no open check-in).</summary>
        public DateTime? CheckedOutAt { get; set; }
        public int? CheckedOutAttendanceId { get; set; }

        /// <summary>Digital OB entry created on approval.</summary>
        public int? DigitalOBId { get; set; }

        /// <summary>When the request reached a final state (approved, rejected or cancelled).</summary>
        public DateTime? ResolvedAt { get; set; }

        /// <summary>Needs cover / Assigned, awaiting check-in / Covered (approved requests only; null otherwise).</summary>
        [NotMapped]
        public string? CoverStatus => Status != "Approved" ? null
            : string.IsNullOrEmpty(ReliefGuardId) ? "Needs cover"
            : ReliefCheckedInAt == null ? "Assigned, awaiting check-in" : "Covered";

        /// <summary>From the leaving guard's exit (check-out, else approval) to the replacement's check-in.</summary>
        [NotMapped]
        public TimeSpan? TimeToCover => ReliefCheckedInAt.HasValue && (CheckedOutAt ?? ReviewedAt).HasValue
            ? (ReliefCheckedInAt.Value > (CheckedOutAt ?? ReviewedAt)!.Value ? ReliefCheckedInAt.Value - (CheckedOutAt ?? ReviewedAt)!.Value : TimeSpan.Zero)
            : null;

        [NotMapped]
        public bool NeedsCover => Status == "Approved" && string.IsNullOrEmpty(ReliefGuardId);

        [NotMapped]
        public bool IsUrgent => NeedsMedicalHelp || Type == "Injury" || Type == "Medical";
    }
}
