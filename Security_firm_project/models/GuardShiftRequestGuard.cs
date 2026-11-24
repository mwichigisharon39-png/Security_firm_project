using System.ComponentModel.DataAnnotations;

namespace Security_firm_project.Models
{
    /// <summary>
    /// One guard sent to a property to fulfil a <see cref="GuardShiftRequest"/>. Lets Ops know whom to take back when a temporary
    /// request ends. GuardUserId / PreviousPropertyId are plain ids (history; no FK so deleting a user or property never breaks it).
    /// Decision: NULL (still on loan / permanent), "Returned" (back to the unassigned pool) or "Kept" (stays on the property).
    /// </summary>
    public class GuardShiftRequestGuard
    {
        public int Id { get; set; }

        public int RequestId { get; set; }
        public GuardShiftRequest? Request { get; set; }

        public int GuardUserId { get; set; }

        /// <summary>The guard's property before the move (NULL = was unassigned). History only; returns always go to the pool.</summary>
        public int? PreviousPropertyId { get; set; }

        public DateTime AssignedAt { get; set; } = DateTime.UtcNow;

        /// <summary>When Ops was reminded that this temporary guard is due back (once).</summary>
        public DateTime? ReminderSentAt { get; set; }

        [StringLength(20)]
        public string? Decision { get; set; }

        [StringLength(256)]
        public string? DecidedBy { get; set; }
        public DateTime? DecidedAt { get; set; }
    }
}
