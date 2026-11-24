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

        /// <summary>Admin who closed the shift (login name), when CheckOutByAdmin is true.</summary>
        [MaxLength(256)]
        public string? CheckOutClosedBy { get; set; }

        /// <summary>Optional reason/note the admin gave when closing the shift.</summary>
        [MaxLength(500)]
        public string? CheckOutNote { get; set; }

        /// <summary>Hours worked between check-in and check-out (null while still on shift).</summary>
        [System.ComponentModel.DataAnnotations.Schema.NotMapped]
        public TimeSpan? WorkedDuration => CheckOutTimestamp.HasValue ? CheckOutTimestamp.Value - Timestamp : null;
    }
}