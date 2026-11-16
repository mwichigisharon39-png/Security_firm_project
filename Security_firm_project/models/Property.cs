using System.ComponentModel.DataAnnotations;

namespace Security_firm_project.Models
{
    /// <summary>A client property (estate, building, compound). Sites are created under a property.</summary>
    public class Property
    {
        public int Id { get; set; }

        [Required]
        public int OrganizationId { get; set; }
        public Organization? Organization { get; set; }

        [Required]
        [StringLength(150)]
        public string Name { get; set; } = string.Empty;

        [Required]
        public int PropertyTypeId { get; set; }
        public PropertyType? PropertyType { get; set; }

        /// <summary>Required sub type; must belong to <see cref="PropertyTypeId"/> and the same organisation (checked in the app).</summary>
        [Required]
        public int PropertySubTypeId { get; set; }
        public PropertySubType? PropertySubType { get; set; }

        [StringLength(300)]
        public string? Address { get; set; }

        /// <summary>Owner: a Client user in the same organisation (optional). Validated in the app, no DB FK.</summary>
        public int? ClientUserId { get; set; }

        [StringLength(150)]
        public string? ContactName { get; set; }

        [StringLength(30)]
        public string? ContactPhone { get; set; }

        [StringLength(150)]
        public string? ContactEmail { get; set; }

        public bool IsActive { get; set; } = true;

        public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

        public ICollection<Site> Sites { get; set; } = new List<Site>();
        public ICollection<PropertyAdmin> Admins { get; set; } = new List<PropertyAdmin>();
    }
}
