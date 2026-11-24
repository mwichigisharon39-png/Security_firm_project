using System;
using System.ComponentModel.DataAnnotations;

namespace Security_firm_project.Models
{
    public class AuditLog
    {
        public int Id { get; set; }

        public DateTime Timestamp { get; set; } = DateTime.UtcNow;

        [Required]
        public string Actor { get; set; } = string.Empty;

        [Required]
        public string Category { get; set; } = string.Empty; // Attendance, Incident, Supervision, Complaint, Administration, Client, Property

        [Required]
        public string Action { get; set; } = string.Empty;

        public string Detail { get; set; } = string.Empty;

        public string Status { get; set; } = "Success"; // Success, Warning, Failed

        /// <summary>
        /// Company the event belongs to. Null on older rows and on platform-only events (super-admin sign-in).
        /// Security versus activity is still <see cref="Category"/>, not this column.
        /// </summary>
        public int? OrganizationId { get; set; }

        /// <summary>Property the event is about, when it has one. Supervisors and property admins are limited to these.</summary>
        public int? PropertyId { get; set; }
    }
}
