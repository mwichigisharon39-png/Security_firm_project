using System.ComponentModel.DataAnnotations;

namespace Security_firm_project.Models
{
    /// <summary>
    /// Admin-defined shift clock for one organization: day/night start and end times for
    /// ordinary days, and an optional separate set of times for public holidays.
    /// Times are Kenya (EAT) wall-clock; a night shift normally ends after midnight.
    /// </summary>
    public class ShiftSchedule
    {
        public int Id { get; set; }

        [Required]
        public int OrganizationId { get; set; }

        [Display(Name = "Day shift starts")]
        public TimeSpan DayStart { get; set; } = new(7, 0, 0);

        [Display(Name = "Day shift ends")]
        public TimeSpan DayEnd { get; set; } = new(19, 0, 0);

        [Display(Name = "Night shift starts")]
        public TimeSpan NightStart { get; set; } = new(19, 0, 0);

        [Display(Name = "Night shift ends")]
        public TimeSpan NightEnd { get; set; } = new(7, 0, 0);

        /// <summary>When true, dates in the holiday list use the holiday times below instead of the ordinary ones.</summary>
        [Display(Name = "Use different hours on public holidays")]
        public bool UseHolidayTimes { get; set; }

        public TimeSpan HolidayDayStart { get; set; } = new(7, 0, 0);
        public TimeSpan HolidayDayEnd { get; set; } = new(19, 0, 0);
        public TimeSpan HolidayNightStart { get; set; } = new(19, 0, 0);
        public TimeSpan HolidayNightEnd { get; set; } = new(7, 0, 0);

        [Display(Name = "Last updated")]
        public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;

        [StringLength(120)]
        public string? UpdatedBy { get; set; }
    }
}
