using System.ComponentModel.DataAnnotations;

namespace Security_firm_project.Models
{
    /// <summary>
    /// A client's request to move their assigned property. Flow: Pending (reason only) -> Admin Approved/Rejected ->
    /// on Approved the client picks the new property -> Completed (change applied).
    /// </summary>
    public class PropertyChangeRequest
    {
        public int Id { get; set; }

        /// <summary>Client login name (same value ClientComplaints.ClientUserId uses).</summary>
        [Required, StringLength(256)]
        public string ClientUserId { get; set; } = string.Empty;

        /// <summary>Users.Id of the client.</summary>
        public int ClientUserPk { get; set; }

        public int? OrganizationId { get; set; }

        public int? FromPropertyId { get; set; }
        public Property? FromProperty { get; set; }

        /// <summary>Chosen by the client after approval (null until then).</summary>
        public int? ToPropertyId { get; set; }
        public Property? ToProperty { get; set; }

        [Required, StringLength(1000)]
        public string Reason { get; set; } = string.Empty;

        /// <summary>Pending, Approved (awaiting property selection), Rejected or Completed.</summary>
        [StringLength(20)]
        public string Status { get; set; } = "Pending";

        public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

        [StringLength(256)]
        public string? ReviewedBy { get; set; }
        public DateTime? ReviewedAt { get; set; }

        [StringLength(1000)]
        public string? ReviewNote { get; set; }

        /// <summary>When the client selected the new property and the change was applied.</summary>
        public DateTime? CompletedAt { get; set; }
    }
}