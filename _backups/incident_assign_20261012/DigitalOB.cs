using System.ComponentModel.DataAnnotations;

namespace Security_firm_project.Models
{
    public class DigitalOB
    {
        public int Id { get; set; }

        [Required]
        public string GuardId { get; set; } = string.Empty;

        [Required]
        public int SiteId { get; set; }
        public Site? Site { get; set; }

        [Required]
        [Display(Name = "Category")]
        public string IncidentType { get; set; } = "Routine Log"; // e.g., Routine Log, Security Breach, Visitor, Maintenance

        /// <summary>Top-level split of the occurrence book: "Incident" or "Complaint".</summary>
        [Required]
        [Display(Name = "Entry Type")]
        public string EntryType { get; set; } = "Incident";

        [Required]
        [StringLength(1000)]
        public string Description { get; set; } = string.Empty;

        public DateTime Timestamp { get; set; } = DateTime.UtcNow;

        public string Priority { get; set; } = "Low"; // Low, Medium, High, Critical

        /// <summary>Shift the guard was on when logging: "Day" or "Night".</summary>
        [Display(Name = "Shift")]
        public string Shift { get; set; } = "Day";

        // ── Resolution workflow (assigned/managed by Admin & Supervisor) ──
        public string Status { get; set; } = "Open"; // Open, Assigned, Resolved

        [Display(Name = "Assigned Supervisor")]
        public string? AssignedSupervisor { get; set; }

        [Display(Name = "Assigned Admin")]
        public string? AssignedAdmin { get; set; }

        [Display(Name = "Resolution Notes")]
        [StringLength(1000)]
        public string? ResolutionNotes { get; set; }

        [Display(Name = "Resolved At")]
        public DateTime? ResolvedAt { get; set; }

        /// <summary>
        /// Optional relative path to a guard-recorded voice note (e.g. uploads/audio/xxx.webm).
        /// Populated only when the guard chooses to attach a recording.
        /// </summary>
        public string? VoiceNotePath { get; set; }
    }
}