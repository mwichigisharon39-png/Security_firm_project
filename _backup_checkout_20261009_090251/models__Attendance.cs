using System.ComponentModel.DataAnnotations;

namespace Security_firm_project.Models
{
    public class Attendance
    {
        public int Id { get; set; }

        [Required]
        public string GuardId { get; set; } = string.Empty;

        public int? SiteId { get; set; }
        public Site? Site { get; set; }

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
    }
}