using System.ComponentModel.DataAnnotations;

namespace Security_firm_project.Models
{
    public class SupervisorVisit
    {
        public int Id { get; set; }

        [Required]
        [Display(Name = "Supervisor Name / ID")]
        public string SupervisorId { get; set; } = string.Empty;

        public int? SiteId { get; set; }
        public Site? Site { get; set; }

        public DateTime VisitTime { get; set; } = DateTime.UtcNow;

        [Display(Name = "Guards Present")]
        public int GuardsOnDuty { get; set; }

        [Required]
        [Display(Name = "Audit Remarks")]
        public string Remarks { get; set; } = string.Empty;

        [Display(Name = "Site Pass Condition")]
        public bool IsSiteSatisfactory { get; set; } = true;
    }
}
