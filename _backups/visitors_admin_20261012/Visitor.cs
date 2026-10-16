using System.ComponentModel.DataAnnotations;

namespace Security_firm_project.Models
{
    public class Visitor
    {
        public int Id { get; set; }

        // Populated server-side (the logged-in guard/admin who recorded the visitor).
        public string GuardId { get; set; } = string.Empty;

        [Required]
        public int SiteId { get; set; }
        public Site? Site { get; set; }

        [Required]
        [StringLength(120)]
        [Display(Name = "Visitor Name")]
        public string VisitorName { get; set; } = string.Empty;

        [Required]
        [StringLength(60)]
        [Display(Name = "ID / Passport No.")]
        public string IdNumber { get; set; } = string.Empty;

        [Display(Name = "Time In")]
        public DateTime TimeIn { get; set; } = DateTime.UtcNow;

        [Display(Name = "Time Out")]
        public DateTime? TimeOut { get; set; }

        [Required]
        [StringLength(300)]
        public string Purpose { get; set; } = string.Empty;

        [StringLength(500)]
        public string? Notes { get; set; }

        [Display(Name = "Logged At")]
        public DateTime LoggedAt { get; set; } = DateTime.UtcNow;
    }
}
