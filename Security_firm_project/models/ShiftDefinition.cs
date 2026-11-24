using System.ComponentModel.DataAnnotations;

namespace Security_firm_project.Models
{
    /// <summary>
    /// Configurable shift slot. Can be associated with a specific day of the week (Monday-Sunday)
    /// or tied directly to a specific public holiday (supporting 1, 2, 3, or more shifts).
    /// </summary>
    public class ShiftDefinition
    {
        public int Id { get; set; }

        [Required]
        public int OrganizationId { get; set; }

        [Required]
        [StringLength(60)]
        [Display(Name = "Shift Name")]
        public string ShiftName { get; set; } = string.Empty;

        [Required]
        [Display(Name = "Start Time")]
        public TimeSpan StartTime { get; set; }

        [Required]
        [Display(Name = "End Time")]
        public TimeSpan EndTime { get; set; }

        /// <summary>
        /// When set (0 = Sunday ... 6 = Saturday), this shift belongs to that day of the week.
        /// </summary>
        public DayOfWeek? DayOfWeek { get; set; }

        /// <summary>
        /// When set, this shift belongs specifically to this public holiday.
        /// </summary>
        public int? HolidayId { get; set; }
        public virtual Holiday? Holiday { get; set; }

        /// <summary>
        /// When set, an every-day shift for this property only (DayOfWeek and HolidayId stay null, so the company's
        /// day-of-week and holiday screens never see it). At this property these shifts replace the company's
        /// day shifts; company holiday shifts still apply on holidays.
        /// </summary>
        public int? PropertyId { get; set; }

        public int DisplayOrder { get; set; } = 0;

        public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    }
}
