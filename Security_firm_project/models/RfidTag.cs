using System.ComponentModel.DataAnnotations;

namespace Security_firm_project.Models
{
    /// <summary>
    /// A physical card, fob or sticker tag linked to a patrol checkpoint. Guards tap it (NFC, 13.56 MHz) or scan it with a
    /// handheld scanner (RFID, 125 kHz) instead of scanning the checkpoint QR code. One active row per UID in a company; when a tag is
    /// unlinked, lost or replaced the row is kept and switched off (DeactivatedAt / DeactivatedBy / DeactivateReason) for history.
    /// </summary>
    public class RfidTag
    {
        public const string TechRfid = "RFID";
        public const string TechNfc = "NFC";
        public const string KindCheckpoint = "checkpoint";
        public static readonly string[] Forms = { "Card", "Fob", "Tag" };

        public int Id { get; set; }
        public int OrganizationId { get; set; }

        /// <summary>Normalized UID: upper-case letters and digits only (spaces, colons and dashes removed).</summary>
        [Required, StringLength(64)]
        public string Uid { get; set; } = string.Empty;

        /// <summary>RFID (125 kHz, handheld scanner) or NFC (13.56 MHz, phone tap or USB reader).</summary>
        [Required, StringLength(10)]
        public string Technology { get; set; } = TechNfc;

        /// <summary>Card, Fob or Tag (sticker).</summary>
        [Required, StringLength(10)]
        public string Form { get; set; } = "Card";

        /// <summary>What the tag is for. Only "checkpoint" today.</summary>
        [Required, StringLength(20)]
        public string Kind { get; set; } = KindCheckpoint;

        public int? PatrolCheckpointId { get; set; }
        public PatrolCheckpoint? PatrolCheckpoint { get; set; }

        /// <summary>Property of the checkpoint when linked (kept for the register even if the checkpoint later moves).</summary>
        public int? PropertyId { get; set; }

        [StringLength(100)]
        public string? Label { get; set; }

        public bool IsActive { get; set; } = true;

        public DateTime AddedAt { get; set; } = DateTime.UtcNow;
        [Required, StringLength(256)]
        public string AddedBy { get; set; } = string.Empty;

        public DateTime? DeactivatedAt { get; set; }
        [StringLength(256)]
        public string? DeactivatedBy { get; set; }
        [StringLength(200)]
        public string? DeactivateReason { get; set; }
    }
}
