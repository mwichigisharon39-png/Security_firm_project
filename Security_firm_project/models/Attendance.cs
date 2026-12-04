using System.ComponentModel.DataAnnotations;

namespace Security_firm_project.Models
{
    public class Attendance
    {
        public int Id { get; set; }

        [Required]
        public string GuardId { get; set; } = string.Empty;

        public int? PropertyId { get; set; }
        public Property? Property { get; set; }

        public double Latitude { get; set; }
        public double Longitude { get; set; }

        public DateTime Timestamp { get; set; }
        public bool IsWithinGeofence { get; set; }

        /// <summary>Auto-stamped check-out time (server UTC) when the guard checks out. Null = still on shift.</summary>
        [Display(Name = "Check-Out Time")]
        public DateTime? CheckOutTimestamp { get; set; }

        /// <summary>Shift the guard checked in for: "Day" or "Night".</summary>
        [Display(Name = "Shift")]
        public string Shift { get; set; } = "Day";

        public string? PhotoPath { get; set; }

        /// <summary>Set when the check-in photo was deleted after the property's retention period. The attendance row is kept.</summary>
        public bool PhotoRemoved { get; set; }

        /// <summary>GPS latitude captured at check-out (null until the guard checks out).</summary>
        public double? CheckOutLatitude { get; set; }

        /// <summary>GPS longitude captured at check-out.</summary>
        public double? CheckOutLongitude { get; set; }

        /// <summary>Geofence result at check-out against the check-in property (null = not checked out / unknown).</summary>
        public bool? CheckOutWithinGeofence { get; set; }

        /// <summary>Optional on-site verification photo taken at check-out (/uploads/attendance/...).</summary>
        public string? CheckOutPhotoPath { get; set; }

        /// <summary>True when an admin closed this shift from Admin Attendance (not a guard check-out).</summary>
        public bool CheckOutByAdmin { get; set; }

        /// <summary>Guard photos: client "Not the right guard" check on this check-in. Null, Reported, Confirmed or Disputed.</summary>
        [MaxLength(20)]
        public string? IdentityCheckStatus { get; set; }

        /// <summary>The Digital OB entry opened for the identity check (FK DigitalOB, no cascade).</summary>
        public int? IdentityCheckIncidentId { get; set; }

        /// <summary>NAN-43: planned end of the shift (roster row / shift slot, else check-in + 12h), set at check-in. Normal hours end here.</summary>
        public DateTime? PlannedEndUtc { get; set; }

        /// <summary>NAN-43: approved new end when a supervisor, property admin or Ops Admin extended the shift (never past check-in + MaxShiftHours).</summary>
        public DateTime? ExtendedUntilUtc { get; set; }

        [MaxLength(256)]
        public string? ExtendedBy { get; set; }

        public DateTime? ExtendedAt { get; set; }

        /// <summary>ReliefNoShow / ReliefLate / Incident / ClientRequest / Other.</summary>
        [MaxLength(30)]
        public string? ExtensionReason { get; set; }

        [MaxLength(500)]
        public string? ExtensionNote { get; set; }

        /// <summary>Agreed / Declined: the guard's answer to the extension ("I agree" / "I can't stay").</summary>
        [MaxLength(10)]
        public string? ExtensionGuardReply { get; set; }

        public DateTime? ExtensionGuardReplyAt { get; set; }

        /// <summary>NAN-43: minutes worked after the planned end, set at check-out. Normal hours = worked - extra.</summary>
        public int? ExtraMinutes { get; set; }

        /// <summary>Admin who closed the shift (login name), when CheckOutByAdmin is true.</summary>
        [MaxLength(256)]
        public string? CheckOutClosedBy { get; set; }

        /// <summary>Optional reason/note the admin gave when closing the shift.</summary>
        [MaxLength(500)]
        public string? CheckOutNote { get; set; }

        /// <summary>Site manager or supervisor who recorded this check-in for the guard on their own phone (FK Users, no cascade). Null = the guard checked in themselves.</summary>
        public int? AssistedByUserId { get; set; }

        /// <summary>Why the check-in was assisted: PhoneDead / NoData / Other.</summary>
        [MaxLength(30)]
        public string? AssistReason { get; set; }

        /// <summary>Short note from the helper (required when the reason is Other).</summary>
        [MaxLength(300)]
        public string? AssistNote { get; set; }

        /// <summary>True when the guard's typed full name and work ID both matched their record (the typed values are not stored).</summary>
        public bool? AssistConfirmed { get; set; }

        /// <summary>Site manager or supervisor who recorded this check-out for the guard (FK Users, no cascade). Not the same as CheckOutByAdmin (forgotten sign-out).</summary>
        public int? CheckOutAssistedByUserId { get; set; }

        [MaxLength(30)]
        public string? CheckOutAssistReason { get; set; }

        [MaxLength(300)]
        public string? CheckOutAssistNote { get; set; }

        /// <summary>Hours worked between check-in and check-out (null while still on shift).</summary>
        [System.ComponentModel.DataAnnotations.Schema.NotMapped]
        public TimeSpan? WorkedDuration => CheckOutTimestamp.HasValue ? CheckOutTimestamp.Value - Timestamp : null;
    }
}