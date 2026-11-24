using System.ComponentModel.DataAnnotations;

namespace Security_firm_project.Models
{
    /// <summary>
    /// An admin's saved report setup (type + filters + columns) on /Admin/Reports. Tenant-scoped by OrganizationId.
    /// </summary>
    public class SavedReport
    {
        public int Id { get; set; }

        public int OrganizationId { get; set; }

        [Required, StringLength(120)]
        public string Name { get; set; } = string.Empty;

        /// <summary>Report key: incidents, attendance, visitors, ob, exits, requests.</summary>
        [Required, StringLength(40)]
        public string ReportType { get; set; } = "incidents";

        /// <summary>JSON of the filters (dates, property, zone, guard, status, type).</summary>
        [StringLength(2000)]
        public string FiltersJson { get; set; } = "{}";

        /// <summary>Comma-separated column keys.</summary>
        [StringLength(1000)]
        public string Columns { get; set; } = string.Empty;

        [StringLength(256)]
        public string? CreatedBy { get; set; }

        public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    }
}
