using System;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;

namespace Security_firm_project.Models
{
    public class Zone
    {
        public int Id { get; set; }

        [Required]
        [MaxLength(150)]
        public string Name { get; set; } = string.Empty;

        [MaxLength(500)]
        public string? Description { get; set; }

        public int? OrganizationId { get; set; }
        public Organization? Organization { get; set; }

        /// <summary>Optional parent region. Null = Unassigned region bucket.</summary>
        public int? RegionId { get; set; }
        public Region? Region { get; set; }

        public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

        // A zone can contain many properties; a property belongs to only one zone
        public ICollection<Property> Properties { get; set; } = new List<Property>();

        // Many-to-many relationship: One supervisor covers several zones, and a zone can have multiple supervisors
        public ICollection<SupervisorZone> SupervisorZones { get; set; } = new List<SupervisorZone>();
    }
}
