using System.ComponentModel.DataAnnotations;

namespace Security_firm_project.Models
{
    /// <summary>One row per photo deleted (by an admin, the nightly cleaner, a record delete or a leftover-file sweep), plus setting changes.</summary>
    public class PhotoDeletionLog
    {
        public int Id { get; set; }
        public int OrganizationId { get; set; }
        public int? PropertyId { get; set; }

        /// <summary>Groups the rows of one bulk or automatic run.</summary>
        [StringLength(40)]
        public string? BatchId { get; set; }

        public DateTime DeletedAt { get; set; } = DateTime.UtcNow;

        /// <summary>Null when the cleaner deleted it.</summary>
        public int? DeletedByUserId { get; set; }

        [Required, StringLength(120)]
        public string DeletedByName { get; set; } = "Automatic";

        /// <summary>Operations Admin, Property admin, Admin or Automatic.</summary>
        [Required, StringLength(40)]
        public string DeletedByRole { get; set; } = "Automatic";

        /// <summary>Manual, Automatic, RecordDelete, OrphanSweep or SettingChange.</summary>
        [Required, StringLength(20)]
        public string Mode { get; set; } = "Manual";

        [StringLength(500)]
        public string? Reason { get; set; }

        /// <summary>CheckIn, Incident, Resolution, IncidentUpdate, Patrol or Profile. Null on a setting change row.</summary>
        [StringLength(20)]
        public string? PhotoKind { get; set; }

        [StringLength(40)]
        public string? SourceTable { get; set; }
        public int? SourceId { get; set; }

        public DateTime? TakenAt { get; set; }

        [StringLength(200)]
        public string? SubjectLabel { get; set; }

        /// <summary>For the log only; the file is not restored from it.</summary>
        [StringLength(300)]
        public string? OriginalPath { get; set; }

        [StringLength(300)]
        public string? StampCaption { get; set; }
    }

    /// <summary>The open photo notice of a property: Auto (3 days before deletion) or Manual (due for review).</summary>
    public class PhotoRetentionNotice
    {
        public int Id { get; set; }
        public int OrganizationId { get; set; }
        public int PropertyId { get; set; }

        public int PhotoCount { get; set; }
        public int CheckInCount { get; set; }
        public int IncidentCount { get; set; }
        public int ResolutionCount { get; set; }
        public int PatrolCount { get; set; }

        public DateTime NoticeSentAt { get; set; } = DateTime.UtcNow;

        /// <summary>UTC. Null for a Manual (Review) notice: nothing is deleted on a date.</summary>
        public DateTime? ScheduledDeleteAt { get; set; }

        /// <summary>Notified, Held, Proceeded, Completed, Cancelled or Review.</summary>
        [Required, StringLength(20)]
        public string Status { get; set; } = "Notified";

        public DateTime? HeldUntil { get; set; }
        public int? HeldDays { get; set; }

        public int? RespondedByUserId { get; set; }

        [StringLength(120)]
        public string? RespondedByName { get; set; }

        public DateTime? RespondedAt { get; set; }

        /// <summary>Frozen list of photo keys in this batch (comma separated), so the set does not drift after the notice is sent.</summary>
        public string? PhotoKeys { get; set; }
    }

    /// <summary>One row per photo download (single photo, folder zip, selection zip or date-range zip).</summary>
    public class PhotoDownloadLog
    {
        public int Id { get; set; }
        public int OrganizationId { get; set; }
        public int? PropertyId { get; set; }

        public DateTime DownloadedAt { get; set; } = DateTime.UtcNow;

        public int? DownloadedByUserId { get; set; }

        [Required, StringLength(120)]
        public string DownloadedByName { get; set; } = string.Empty;

        [Required, StringLength(40)]
        public string DownloadedByRole { get; set; } = string.Empty;

        /// <summary>Single, FolderZip, SelectionZip or DateRangeZip.</summary>
        [Required, StringLength(20)]
        public string Kind { get; set; } = "Single";

        /// <summary>Folder path (for example Check-in / Nov 2026) or the date range.</summary>
        [StringLength(200)]
        public string? FolderPath { get; set; }

        public int PhotoCount { get; set; }
        public long ByteCount { get; set; }

        [StringLength(300)]
        public string? OriginalPath { get; set; }
    }
}
