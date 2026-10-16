using System.ComponentModel.DataAnnotations;

namespace Security_firm_project.Models
{
    /// <summary>A public holiday (EAT date) an organization's guards work on reduced or alternate shift hours.</summary>
    public class Holiday
    {
        public int Id { get; set; }

        [Required]
        public int OrganizationId { get; set; }

        /// <summary>Holiday date, Kenya wall-clock (time part always midnight).</summary>
        [Required]
        [Display(Name = "Date")]
        [DataType(DataType.Date)]
        public DateTime Date { get; set; }

        [Required]
        [StringLength(100)]
        [Display(Name = "Holiday")]
        public string Name { get; set; } = string.Empty;

        [Display(Name = "Added")]
        public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

        /// <summary>Custom shifts configured specifically for this holiday (can have more than two shifts).</summary>
        public virtual ICollection<ShiftDefinition> Shifts { get; set; } = new List<ShiftDefinition>();
    }
}
