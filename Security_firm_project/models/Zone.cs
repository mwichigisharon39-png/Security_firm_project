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

        /// <summary>NAN-41: set when this zone is a cluster inside another zone. One level only; the parent is a main zone in the same organisation and region (checked in the app).</summary>
        public int? ParentZoneId { get; set; }
        public Zone? ParentZone { get; set; }

        /// <summary>NAN-41: clusters inside this zone.</summary>
        public ICollection<Zone> Children { get; set; } = new List<Zone>();

        public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

        // A zone can contain many properties; a property belongs to only one zone
        public ICollection<Property> Properties { get; set; } = new List<Property>();

        // Many-to-many relationship: One supervisor covers several zones, and a zone can have multiple supervisors
        public ICollection<SupervisorZone> SupervisorZones { get; set; } = new List<SupervisorZone>();
    }
}
