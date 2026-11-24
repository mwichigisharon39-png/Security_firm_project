using System.ComponentModel.DataAnnotations;

namespace Security_firm_project.Models
{
    /// <summary>
    /// One check on a property's inspection checklist (e.g. "Guard in uniform"). Answers are saved with each inspection visit (SupervisorVisit.ChecklistJson) with the item text copied,
    /// so renaming or removing an item never changes past inspections.
    /// </summary>
    public class PropertyInspectionItem
    {
        public int Id { get; set; }

        public int OrganizationId { get; set; }

        public int PropertyId { get; set; }

        [Required, StringLength(150)]
        public string Name { get; set; } = string.Empty;

        public int SortOrder { get; set; }

        public bool IsActive { get; set; } = true;

        public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    }
}
