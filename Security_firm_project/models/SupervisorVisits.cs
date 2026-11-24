using System.ComponentModel.DataAnnotations;

namespace Security_firm_project.Models
{
    public class SupervisorVisit
    {
        public int Id { get; set; }

        [Required]
        [Display(Name = "Supervisor Name / ID")]
        public string SupervisorId { get; set; } = string.Empty;

        public int? PropertyId { get; set; }
        public Property? Property { get; set; }

        public DateTime VisitTime { get; set; } = DateTime.UtcNow;

        [Display(Name = "Guards Present")]
        public int GuardsOnDuty { get; set; }

        [Required]
        [Display(Name = "Audit Remarks")]
        public string Remarks { get; set; } = string.Empty;

        [Display(Name = "Property Pass Condition")]
        public bool IsPropertySatisfactory { get; set; } = true;

        /// <summary>Property inspection checklist answers as JSON: [{"ItemId":1,"Item":"Guard in uniform","Result":"Pass|Fail|NA","Note":null}]. Null for visits without a checklist.</summary>
        public string? ChecklistJson { get; set; }

        /// <summary>Guard on post at the time of the inspection (canonical guard id), when recorded.</summary>
        [StringLength(120)]
        public string? GuardOnPost { get; set; }

        /// <summary>Who inspected: "Supervisor" or "Property admin". Null for older visits (supervisor).</summary>
        [StringLength(30)]
        public string? InspectorRole { get; set; }
    }
}
