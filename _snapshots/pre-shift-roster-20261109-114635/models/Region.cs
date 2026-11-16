using System;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;

namespace Security_firm_project.Models
{
    public class Region
    {
        public int Id { get; set; }

        [Required]
        [MaxLength(150)]
        public string Name { get; set; } = string.Empty;

        [MaxLength(500)]
        public string? Description { get; set; }

        public int? OrganizationId { get; set; }
        public Organization? Organization { get; set; }

        public bool IsActive { get; set; } = true;

        public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

        public ICollection<Zone> Zones { get; set; } = new List<Zone>();

        public ICollection<SupervisorRegion> SupervisorRegions { get; set; } = new List<SupervisorRegion>();
    }
}
