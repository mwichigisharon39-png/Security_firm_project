using System.ComponentModel.DataAnnotations;
using Security_firm_project.Services;

namespace Security_firm_project.Models
{
    public class Visitor
    {
        public int Id { get; set; }

        // Populated server-side (the logged-in guard/admin who recorded the visitor).
        public string GuardId { get; set; } = string.Empty;

        [Required]
        public int PropertyId { get; set; }
        public Property? Property { get; set; }

        [Required]
        [StringLength(120)]
        [Display(Name = "Visitor Name")]
        public string VisitorName { get; set; } = string.Empty;

        [Required]
        [StringLength(60)]
        [Display(Name = "ID / Passport No.")]
        public string IdNumber { get; set; } = string.Empty;

        [Display(Name = "Time In")]
        public DateTime TimeIn { get; set; } = KenyaTime.Now();

        [Display(Name = "Time Out")]
        public DateTime? TimeOut { get; set; }

        [Required]
        [StringLength(300)]
        public string Purpose { get; set; } = string.Empty;

        [StringLength(500)]
        public string? Notes { get; set; }

        [StringLength(30)]
        [Display(Name = "Phone")]
        public string? Phone { get; set; }

        [StringLength(120)]
        public string? Company { get; set; }

        [StringLength(120)]
        [Display(Name = "Host / Person Visited")]
        public string? HostName { get; set; }

        /// <summary>Staff directory entry chosen as host (null = "Other", typed by hand).</summary>
        [Display(Name = "Host (directory)")]
        public int? HostStaffId { get; set; }
        public StaffMember? HostStaff { get; set; }

        /// <summary>Snapshot of the host's position at check-in (history stays readable if the directory changes).</summary>
        [StringLength(100)]
        [Display(Name = "Host Position")]
        public string? HostPosition { get; set; }

        /// <summary>Snapshot of the host's office location at check-in, shown so the guard can direct the visitor.</summary>
        [StringLength(200)]
        [Display(Name = "Host Office")]
        public string? HostOffice { get; set; }

        /// <summary>When the host was emailed (EAT wall-clock, like TimeIn). Set once to prevent duplicate sends.</summary>
        [Display(Name = "Host Notified At")]
        public DateTime? HostNotifiedAt { get; set; }

        [StringLength(120)]
        public string? HostNotifiedBy { get; set; }

        [StringLength(20)]
        [Display(Name = "Vehicle Reg")]
        public string? VehicleReg { get; set; }

        [StringLength(300)]
        public string? PhotoPath { get; set; }

        [StringLength(120)]
        [Display(Name = "Signed Out By")]
        public string? SignedOutBy { get; set; }

        [Display(Name = "Logged At")]
        public DateTime LoggedAt { get; set; } = DateTime.UtcNow;
    }
}
