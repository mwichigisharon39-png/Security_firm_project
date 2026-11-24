using System.ComponentModel.DataAnnotations;

namespace Security_firm_project.Models
{
    /// <summary>
    /// A client's requested number of guards on site for the day and night shift.
    /// Created at invite acceptance (Source = "Registration") and from the client portal (Source = "Change").
    /// Flow: Pending -> Approved (applied to Property.DayGuardsRequired/NightGuardsRequired) or Rejected.
    /// </summary>
    public class GuardRequirementRequest
    {
        public int Id { get; set; }

        /// <summary>Client login name (same value PropertyChangeRequest.ClientUserId uses).</summary>
        [Required, StringLength(256)]
        public string ClientUserId { get; set; } = string.Empty;

        /// <summary>Users.Id of the client.</summary>
        public int ClientUserPk { get; set; }

        public int? OrganizationId { get; set; }

        /// <summary>Target property. Null for a registration request made before the client had a property; approval then uses the client's property.</summary>
        public int? PropertyId { get; set; }
        public Property? Property { get; set; }

        [Range(0, 50)] public int DayGuards { get; set; } = 1;
        [Range(0, 50)] public int NightGuards { get; set; } = 1;

        /// <summary>Property values when the request was made (null for registration without a property).</summary>
        public int? PreviousDayGuards { get; set; }
        public int? PreviousNightGuards { get; set; }

        [StringLength(1000)]
        public string? Reason { get; set; }

        /// <summary>Registration or Change.</summary>
        [StringLength(20)]
        public string Source { get; set; } = "Change";

        /// <summary>Pending, Approved or Rejected.</summary>
        [StringLength(20)]
        public string Status { get; set; } = "Pending";

        public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

        [StringLength(256)]
        public string? ReviewedBy { get; set; }
        public DateTime? ReviewedAt { get; set; }

        [StringLength(1000)]
        public string? ReviewNote { get; set; }
    }
}
