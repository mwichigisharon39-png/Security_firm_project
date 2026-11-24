using System.ComponentModel.DataAnnotations;

namespace Security_firm_project.Models
{
    /// <summary>
    /// A request for more guards on one shift for a date range (temporary), or as a permanent headcount increase.
    /// Flow: Requested -> Approved -> Partially fulfilled / Fulfilled (ops sends guards) -> Closed (temporary guards returned or kept), or Declined / Cancelled.
    /// Source: Supervisor, PropertyAdmin or Client. Client requests go to ops admins only.
    /// </summary>
    public class GuardShiftRequest
    {
        public int Id { get; set; }

        public int OrganizationId { get; set; }

        public int PropertyId { get; set; }
        public Property? Property { get; set; }

        [Required, StringLength(60)]
        public string ShiftName { get; set; } = "Day";

        [DataType(DataType.Date)]
        public DateTime DateFrom { get; set; }

        [DataType(DataType.Date)]
        public DateTime DateTo { get; set; }

        [Range(1, 50)]
        public int ExtraGuards { get; set; } = 1;

        public int? PostId { get; set; }
        public SecurityPost? Post { get; set; }

        /// <summary>Normal or Urgent.</summary>
        [Required, StringLength(10)]
        public string Priority { get; set; } = "Normal";

        [Required, StringLength(500)]
        public string Reason { get; set; } = string.Empty;

        /// <summary>Requested, Approved, Partially fulfilled, Fulfilled, Closed, Declined or Cancelled.</summary>
        [Required, StringLength(20)]
        public string Status { get; set; } = "Requested";

        /// <summary>Supervisor, PropertyAdmin or Client.</summary>
        [Required, StringLength(20)]
        public string Source { get; set; } = "Supervisor";

        [StringLength(256)]
        public string? RequestedBy { get; set; }
        public DateTime RequestedAt { get; set; } = DateTime.UtcNow;

        [StringLength(256)]
        public string? ReviewedBy { get; set; }
        public DateTime? ReviewedAt { get; set; }

        [StringLength(1000)]
        public string? ReviewNote { get; set; }

        public DateTime? FulfilledAt { get; set; }

        /// <summary>
        /// Period. true = Permanent: the guards stay on the property; approving can also raise the required headcount.
        /// false = Temporary: the guards are lent until <see cref="EndDate"/> and Ops is reminded 1 day before to return or keep them.
        /// </summary>
        public bool IsPermanent { get; set; }

        /// <summary>
        /// Temporary requests (NAN-11 flow): the last day the guards stay. NULL for permanent requests and for older shift/date requests.
        /// NAN-11 requests have ShiftName "Any" (the supervisor assigns shifts and posts after the guards arrive).
        /// </summary>
        [DataType(DataType.Date)]
        public DateTime? EndDate { get; set; }
    }
}
