using System.ComponentModel.DataAnnotations;

namespace Security_firm_project.Models
{
    /// <summary>
    /// Guards required at a property for one named shift and day type (Weekday / Weekend / Holiday), optionally for one security post.
    /// Edited by ops/admin only. Seeded from Property.DayGuardsRequired / NightGuardsRequired; when no row matches, those two numbers still apply.
    /// A row is effective from EffectiveFrom until EffectiveTo (null = open ended); a newer row replaces an older one from its own EffectiveFrom.
    /// </summary>
    public class PropertyShiftRequirement
    {
        public int Id { get; set; }

        public int OrganizationId { get; set; }

        public int PropertyId { get; set; }
        public Property? Property { get; set; }

        [Required, StringLength(60)]
        public string ShiftName { get; set; } = "Day";

        /// <summary>Weekday, Weekend or Holiday.</summary>
        [Required, StringLength(10)]
        public string DayType { get; set; } = "Weekday";

        [Range(0, 50)]
        public int RequiredGuards { get; set; } = 1;

        /// <summary>Null = the whole property; otherwise this requirement is for one post only (post rows add up when there is no property-level row).</summary>
        public int? PostId { get; set; }
        public SecurityPost? Post { get; set; }

        [DataType(DataType.Date)]
        public DateTime EffectiveFrom { get; set; } = DateTime.UtcNow.Date;

        [DataType(DataType.Date)]
        public DateTime? EffectiveTo { get; set; }

        [StringLength(100)]
        public string? UpdatedBy { get; set; }

        public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;
    }
}
