using System.ComponentModel.DataAnnotations;

namespace Security_firm_project.Models
{
    /// <summary>
    /// Staff directory entry: a person visitors come to see (host). Hosts are usually not app
    /// users, so they live in their own table. Tenant-scoped by OrganizationId (query filter);
    /// SiteId is optional (null = available at every site of the organization).
    /// </summary>
    public class StaffMember
    {
        public int Id { get; set; }

        public int? OrganizationId { get; set; }
        public Organization? Organization { get; set; }

        /// <summary>Optional zone. With no SiteId the person is offered at every site in this zone.
        /// When SiteId is set this mirrors the site's zone (the site's current zone is authoritative).</summary>
        public int? ZoneId { get; set; }
        public Zone? Zone { get; set; }

        /// <summary>Optional site the person works at. Null (and no zone) = shown for every site.</summary>
        public int? SiteId { get; set; }
        public Site? Site { get; set; }

        [Required, MaxLength(120)]
        public string Name { get; set; } = string.Empty;

        /// <summary>Job title, e.g. "Secretary". Several people may share a position.</summary>
        [Required, MaxLength(100)]
        public string Position { get; set; } = string.Empty;

        /// <summary>Where the guard should direct the visitor, e.g. "Block B, 2nd floor, Room 204".</summary>
        [MaxLength(200)]
        public string? OfficeLocation { get; set; }

        /// <summary>Optional, but required for the "Notify host" email.</summary>
        [MaxLength(256)]
        public string? Email { get; set; }

        [MaxLength(30)]
        public string? Phone { get; set; }

        public bool IsActive { get; set; } = true;

        public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
        public DateTime? UpdatedAt { get; set; }

        [MaxLength(256)]
        public string? UpdatedBy { get; set; }
    }
}
