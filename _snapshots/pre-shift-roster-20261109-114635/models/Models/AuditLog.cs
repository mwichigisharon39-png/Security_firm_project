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
        public string Category { get; set; } = string.Empty; // Attendance, Incident, Supervision, Complaint, Administration, Client, Site

        [Required]
        public string Action { get; set; } = string.Empty;

        public string Detail { get; set; } = string.Empty;

        public string Status { get; set; } = "Success"; // Success, Warning, Failed
    }
}
