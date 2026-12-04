using System.ComponentModel.DataAnnotations;

namespace Security_firm_project.Models
{
    /// <summary>
    /// NAN-43: a guard's leave or time off (inclusive EAT dates). Shown as an amber warning in roster and cover pickers;
    /// Type "Suspended" blocks picking. Cancelled rows are kept for history.
    /// </summary>
    public class GuardTimeOff
    {
        public const string AnnualLeave = "AnnualLeave", Sick = "Sick", OffDuty = "OffDuty", Training = "Training", Suspended = "Suspended", Other = "Other";
        public static readonly string[] Types = { AnnualLeave, Sick, OffDuty, Training, Suspended, Other };

        public static string Label(string? t) => t switch
        {
            AnnualLeave => "Annual leave", Sick => "Sick", OffDuty => "Off duty", Training => "Training", Suspended => "Suspended", _ => "Other"
        };

        public int Id { get; set; }
        public int OrganizationId { get; set; }
        public int GuardUserId { get; set; }
        public User? GuardUser { get; set; }

        [Required, MaxLength(20)]
        public string Type { get; set; } = AnnualLeave;

        public DateTime StartDate { get; set; }
        public DateTime EndDate { get; set; }

        [MaxLength(500)]
        public string? Note { get; set; }

        [Required, MaxLength(256)]
        public string CreatedBy { get; set; } = "";
        public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

        [MaxLength(256)]
        public string? CancelledBy { get; set; }
        public DateTime? CancelledAt { get; set; }
    }
}
