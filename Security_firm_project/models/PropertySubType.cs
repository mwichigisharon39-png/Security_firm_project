using System.ComponentModel.DataAnnotations;

namespace Security_firm_project.Models
{
    /// <summary>Organisation-scoped sub category under a property type (e.g. Residential > Apartment).</summary>
    public class PropertySubType
    {
        public int Id { get; set; }

        [Required]
        public int OrganizationId { get; set; }
        public Organization? Organization { get; set; }

        [Required]
        public int PropertyTypeId { get; set; }
        public PropertyType? PropertyType { get; set; }

        [Required]
        [StringLength(80)]
        public string Name { get; set; } = string.Empty;

        public bool IsActive { get; set; } = true;
    }
}
