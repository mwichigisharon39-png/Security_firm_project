using System.ComponentModel.DataAnnotations;

namespace Security_firm_project.Models
{
    /// <summary>A named point on a site that guards must visit on patrol (scan its QR code, or check by GPS when within radius).</summary>
    public class PatrolCheckpoint
    {
        public int Id { get; set; }
        public int OrganizationId { get; set; }

        public int SiteId { get; set; }
        public Site? Site { get; set; }

        [Required, StringLength(150)]
        public string Name { get; set; } = string.Empty;

        [StringLength(500)]
        public string? Description { get; set; }

        /// <summary>Default order on the site (routes keep their own order).</summary>
        public int SortOrder { get; set; }

        /// <summary>Optional GPS fallback position (never shown to guards).</summary>
        public double? Latitude { get; set; }
        public double? Longitude { get; set; }

        /// <summary>GPS fallback radius in metres.</summary>
        [Range(5, 1000)]
        public int RadiusMeters { get; set; } = 30;

        /// <summary>Unique code printed on / encoded in the QR sticker.</summary>
        [Required, StringLength(40)]
        public string Token { get; set; } = string.Empty;

        public bool IsActive { get; set; } = true;
        public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

        public bool HasGps => Latitude.HasValue && Longitude.HasValue;
    }

    /// <summary>An ordered set of checkpoints on one site, with a schedule (every N hours or fixed times) and time allowed per round.</summary>
    public class PatrolRoute
    {
        public int Id { get; set; }
        public int OrganizationId { get; set; }

        public int SiteId { get; set; }
        public Site? Site { get; set; }

        [Required, StringLength(150)]
        public string Name { get; set; } = string.Empty;

        /// <summary>Any, Day or Night.</summary>
        [Required, StringLength(10)]
        public string Shift { get; set; } = "Any";

        /// <summary>Interval (every N hours from AnchorTime) or Fixed (FixedTimes list).</summary>
        [Required, StringLength(10)]
        public string FrequencyMode { get; set; } = "Interval";

        [Range(1, 24)]
        public int? IntervalHours { get; set; } = 2;

        /// <summary>First round of the day for Interval mode (EAT wall clock); default 00:00.</summary>
        public TimeSpan? AnchorTime { get; set; }

        /// <summary>Fixed mode: comma-separated EAT times, e.g. "08:00,12:00,22:00".</summary>
        [StringLength(300)]
        public string? FixedTimes { get; set; }

        /// <summary>Minutes a round may take before it is late.</summary>
        [Range(5, 600)]
        public int AllowedMinutes { get; set; } = 30;

        public bool IsActive { get; set; } = true;
        public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

        public ICollection<PatrolRouteCheckpoint> Checkpoints { get; set; } = new List<PatrolRouteCheckpoint>();
    }

    public class PatrolRouteCheckpoint
    {
        public int Id { get; set; }
        public int PatrolRouteId { get; set; }
        public PatrolRoute? PatrolRoute { get; set; }
        public int PatrolCheckpointId { get; set; }
        public PatrolCheckpoint? PatrolCheckpoint { get; set; }
        public int Order { get; set; }
    }

    /// <summary>One patrol round by one guard. Status: InProgress, Completed, Incomplete, Late, Missed (scheduled, never started), Abandoned.</summary>
    public class PatrolRound
    {
        public int Id { get; set; }
        public int OrganizationId { get; set; }

        public int SiteId { get; set; }
        public Site? Site { get; set; }

        public int? PatrolRouteId { get; set; }
        public PatrolRoute? PatrolRoute { get; set; }

        [StringLength(150)]
        public string? RouteName { get; set; }

        /// <summary>Canonical guard id (GuardIdentity.CanonicalId); empty for a missed scheduled round with nobody on it.</summary>
        [StringLength(120)]
        public string GuardId { get; set; } = string.Empty;
        public int? GuardUserId { get; set; }

        /// <summary>Who started it (the guard, or a supervisor/admin starting it for a guard).</summary>
        [StringLength(120)]
        public string? StartedBy { get; set; }

        /// <summary>Scheduled slot this round covers (UTC), when it matches the route schedule.</summary>
        public DateTime? ScheduledFor { get; set; }

        public DateTime? StartedAt { get; set; }
        public DateTime? DueAt { get; set; }
        public DateTime? FinishedAt { get; set; }

        [Required, StringLength(20)]
        public string Status { get; set; } = "InProgress";

        [StringLength(20)]
        public string? Shift { get; set; }

        public int TotalPoints { get; set; }
        public int DonePoints { get; set; }

        [StringLength(1000)]
        public string? MissedList { get; set; }

        [StringLength(500)]
        public string? Notes { get; set; }

        public int? DigitalOBId { get; set; }

        /// <summary>Set once the "round running late" alert went out.</summary>
        public DateTime? LateAlertedAt { get; set; }
        /// <summary>Set once the missed/incomplete alert went out.</summary>
        public DateTime? AlertedAt { get; set; }

        public ICollection<PatrolScan> Scans { get; set; } = new List<PatrolScan>();

        public bool IsOpen => Status == "InProgress";
        public TimeSpan? Duration => StartedAt.HasValue ? (FinishedAt ?? DateTime.UtcNow) - StartedAt.Value : null;
    }

    /// <summary>A checkpoint visited during a round. GPS is stored for audit only, never shown to guards.</summary>
    public class PatrolScan
    {
        public int Id { get; set; }
        public int OrganizationId { get; set; }

        public int PatrolRoundId { get; set; }
        public PatrolRound? PatrolRound { get; set; }

        public int? PatrolCheckpointId { get; set; }
        public PatrolCheckpoint? PatrolCheckpoint { get; set; }

        [StringLength(150)]
        public string CheckpointName { get; set; } = string.Empty;

        public int Order { get; set; }

        /// <summary>QR or GPS.</summary>
        [Required, StringLength(10)]
        public string Method { get; set; } = "QR";

        public DateTime ScannedAt { get; set; } = DateTime.UtcNow;

        public double? Latitude { get; set; }
        public double? Longitude { get; set; }
        public double? AccuracyMeters { get; set; }
        public double? DistanceMeters { get; set; }

        [StringLength(500)]
        public string? Note { get; set; }

        [StringLength(300)]
        public string? PhotoPath { get; set; }
    }
}
