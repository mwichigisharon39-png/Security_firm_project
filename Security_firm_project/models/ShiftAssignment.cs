using System.ComponentModel.DataAnnotations;

namespace Security_firm_project.Models
{
    /// <summary>
    /// One guard assigned to one property for one calendar day (EAT) and one named shift.
    /// Does not change User.AssignedProperty — permanent home stays put; this is the duty plan for expected-on-duty math.
    /// </summary>
    public class ShiftAssignment
    {
        public int Id { get; set; }

        [Required]
        public int OrganizationId { get; set; }

        [Required]
        public int GuardUserId { get; set; }
        public User? GuardUser { get; set; }

        [Required]
        public int PropertyId { get; set; }
        public Property? Property { get; set; }

        /// <summary>EAT calendar date (time portion ignored / stored as midnight).</summary>
        [Required]
        [DataType(DataType.Date)]
        public DateTime Date { get; set; }

        [Required]
        [StringLength(60)]
        public string ShiftName { get; set; } = "Day";

        public TimeSpan StartTime { get; set; }
        public TimeSpan EndTime { get; set; }

        /// <summary>When true, also recorded as temporary Guard Cover (Digital OB) at assign time.</summary>
        public bool IsCover { get; set; }

        [StringLength(120)]
        public string? CreatedBy { get; set; }

        public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

        [StringLength(500)]
        public string? Notes { get; set; }
    }
}
