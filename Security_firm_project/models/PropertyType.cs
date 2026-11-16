using System.ComponentModel.DataAnnotations;

namespace Security_firm_project.Models
{
    /// <summary>Organisation-scoped property category (Residential, Commercial, ...).</summary>
    public class PropertyType
    {
        public int Id { get; set; }

        [Required]
        public int OrganizationId { get; set; }
        public Organization? Organization { get; set; }

        [Required]
        [StringLength(80)]
        public string Name { get; set; } = string.Empty;
    }
}
