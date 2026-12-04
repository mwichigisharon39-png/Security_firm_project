using System.Text;
using Microsoft.EntityFrameworkCore;
using Security_firm_project.Data;
using Security_firm_project.Models;

namespace Security_firm_project.Services
{
    /// <summary>
    /// Patrol scan methods (QR code, NFC tap, handheld scanner = RFID) and the cards / fobs / tags linked to patrol checkpoints.
    /// A property uses exactly one method: its own setting, or the company default when it has none. Guards see only that method's
    /// button, and the server refuses the others. Typing the code printed under the QR and GPS checks are fallbacks that always work.
    /// </summary>
    public static class ScanMethods
    {
        public const string Qr = "QR";
        public const string Code = "Code";
        public const string Gps = "GPS";
        public const string Rfid = RfidTag.TechRfid;
        public const string Nfc = RfidTag.TechNfc;

        /// <summary>The three choices, in the order they are offered.</summary>
        public static readonly string[] Choices = { Qr, Nfc, Rfid };

        /// <summary>"QR", "NFC" or "RFID" (any case), otherwise null.</summary>
        public static string? CleanChoice(string? m) => Choices.FirstOrDefault(x => string.Equals(x, m?.Trim(), StringComparison.OrdinalIgnoreCase));

        /// <summary>What a guard sees for a method: "QR code", "NFC tap" or "Handheld scanner (RFID)".</summary>
        public static string ChoiceLabel(string? m) => CleanChoice(m) switch { Nfc => "NFC tap", Rfid => "Handheld scanner (RFID)", _ => "QR code" };

        /// <summary>
        /// The scan method in force at a property: exactly one of the three is true. QR is the fallback when nothing valid is stored,
        /// so a lookup problem never leaves guards without a way to patrol.
        /// </summary>
        public sealed record Flags(bool AllowQr, bool AllowRfid, bool AllowNfc)
        {
            public static Flags For(string? method) => CleanChoice(method) switch
            {
                Nfc => new(false, false, true),
                Rfid => new(false, true, false),
                _ => new(true, false, false)
            };
            public static readonly Flags Default = For(Qr);
            /// <summary>"QR", "NFC" or "RFID".</summary>
            public string Method => AllowNfc ? Nfc : AllowRfid ? Rfid : Qr;
            public string Label => ChoiceLabel(Method);
            /// <summary>The method in force is allowed; typed codes and GPS checks always are.</summary>
            public bool Allows(string method) => method switch
            {
                Qr => AllowQr,
                Rfid => AllowRfid,
                Nfc => AllowNfc,
                _ => true
            };
        }

        /// <summary>The company's default method ("QR" when unset).</summary>
        public static async Task<string> CompanyDefaultAsync(Security_firm_projectContext db, int organizationId) =>
            CleanChoice(await db.Organizations.IgnoreQueryFilters().AsNoTracking().Where(o => o.Id == organizationId)
                .Select(o => o.DefaultScanMethod).FirstOrDefaultAsync()) ?? Qr;

        /// <summary>The property's own choice, or null when it follows the company default.</summary>
        public static async Task<string?> PropertyChoiceAsync(Security_firm_projectContext db, int organizationId, int propertyId) =>
            CleanChoice(await db.Properties.IgnoreQueryFilters().AsNoTracking().Where(p => p.Id == propertyId && p.OrganizationId == organizationId)
                .Select(p => p.ScanMethod).FirstOrDefaultAsync());

        /// <summary>The method in force: the property's own setting, else the company default. Without a property, the company default.</summary>
        public static async Task<Flags> FlagsAsync(Security_firm_projectContext db, int organizationId, int? propertyId = null)
        {
            var own = propertyId is int pid ? await PropertyChoiceAsync(db, organizationId, pid) : null;
            return Flags.For(own ?? await CompanyDefaultAsync(db, organizationId));
        }

        public static string MethodName(string method) => method switch
        {
            Qr or Code => "QR code",
            Rfid => "handheld scanner (RFID)",
            Nfc => "NFC tap",
            _ => method
        };

        /// <summary>Upper-case letters and digits only: "04:a2-1b 9c" and "04A21B9C" are the same card.</summary>
        public static string NormalizeUid(string? raw)
        {
            if (string.IsNullOrWhiteSpace(raw)) return "";
            var sb = new StringBuilder(raw.Length);
            foreach (var ch in raw.Trim().ToUpperInvariant())
                if ((ch >= '0' && ch <= '9') || (ch >= 'A' && ch <= 'Z')) sb.Append(ch);
            return sb.Length > 64 ? sb.ToString(0, 64) : sb.ToString();
        }

        /// <summary>
        /// Best guess when the person linking did not pick a technology: 125 kHz handheld scanners type a decimal number
        /// (usually 8 to 10 digits), while 13.56 MHz NFC UIDs are hex (8, 14 or 20 characters, often with letters).
        /// </summary>
        public static string GuessTechnology(string? raw)
        {
            var uid = NormalizeUid(raw);
            if (uid.Length > 0 && uid.Length <= 10 && uid.All(char.IsDigit)) return Rfid;
            return Nfc;
        }

        public static string? CleanTechnology(string? t) =>
            string.Equals(t?.Trim(), Rfid, StringComparison.OrdinalIgnoreCase) ? Rfid
            : string.Equals(t?.Trim(), Nfc, StringComparison.OrdinalIgnoreCase) ? Nfc : null;

        public static string? CleanForm(string? f) =>
            RfidTag.Forms.FirstOrDefault(x => string.Equals(x, f?.Trim(), StringComparison.OrdinalIgnoreCase));

        /// <summary>Active cards / fobs / tags per checkpoint, for the chips on the Checkpoints page.</summary>
        public static async Task<Dictionary<int, List<RfidTag>>> TagsByCheckpointAsync(Security_firm_projectContext db, int organizationId, IEnumerable<int> checkpointIds)
        {
            var ids = checkpointIds.ToList();
            if (ids.Count == 0) return new();
            var rows = await db.RfidTags.IgnoreQueryFilters().AsNoTracking()
                .Where(t => t.OrganizationId == organizationId && t.IsActive && t.PatrolCheckpointId != null && ids.Contains(t.PatrolCheckpointId.Value))
                .OrderBy(t => t.AddedAt).ToListAsync();
            return rows.GroupBy(t => t.PatrolCheckpointId!.Value).ToDictionary(g => g.Key, g => g.ToList());
        }

        public sealed record LinkResult(bool Ok, string Message, RfidTag? Tag = null, RfidTag? Replaced = null);

        /// <summary>
        /// Links a card / fob / tag to a checkpoint. The UID must not already be active anywhere in the company.
        /// With replaceTagId the old tag on this checkpoint is switched off ("Replaced") in the same save.
        /// The caller checks that the person may manage this checkpoint and writes the audit entry.
        /// </summary>
        public static async Task<LinkResult> LinkAsync(Security_firm_projectContext db, PatrolCheckpoint cp, string? rawUid, string? technology,
            string? form, string? label, string actor, int? replaceTagId = null)
        {
            var uid = NormalizeUid(rawUid);
            if (uid.Length < 4) return new(false, "No card number read. Tap or scan the card or fob again.");
            var tech = CleanTechnology(technology) ?? GuessTechnology(rawUid);
            var shape = CleanForm(form);
            if (shape == null) return new(false, "Choose whether it is a card, a fob or a tag.");

            var existing = await db.RfidTags.IgnoreQueryFilters().AsNoTracking()
                .FirstOrDefaultAsync(t => t.OrganizationId == cp.OrganizationId && t.IsActive && t.Uid == uid);
            if (existing != null)
            {
                var where = existing.PatrolCheckpointId is int ecp
                    ? await db.PatrolCheckpoints.IgnoreQueryFilters().AsNoTracking().Where(c => c.Id == ecp)
                        .Select(c => c.Name + (c.Property != null ? " at " + c.Property.Name : "")).FirstOrDefaultAsync()
                    : null;
                return existing.PatrolCheckpointId == cp.Id
                    ? new(false, $"This {existing.Form.ToLowerInvariant()} is already linked to {cp.Name}.")
                    : new(false, $"This {existing.Technology} {existing.Form.ToLowerInvariant()} ({uid}) is already linked to {where ?? "another checkpoint"}. Remove it there first.");
            }

            RfidTag? old = null;
            if (replaceTagId is int rid)
            {
                old = await db.RfidTags.IgnoreQueryFilters().FirstOrDefaultAsync(t => t.Id == rid && t.OrganizationId == cp.OrganizationId && t.PatrolCheckpointId == cp.Id && t.IsActive);
                if (old == null) return new(false, "The card or fob to replace is no longer linked to this checkpoint.");
                Deactivate(old, actor, "Replaced by " + uid);
            }

            var tag = new RfidTag
            {
                OrganizationId = cp.OrganizationId, Uid = uid, Technology = tech, Form = shape, Kind = RfidTag.KindCheckpoint,
                PatrolCheckpointId = cp.Id, PropertyId = cp.PropertyId, IsActive = true, AddedAt = DateTime.UtcNow,
                AddedBy = Trunc(actor, 256), Label = string.IsNullOrWhiteSpace(label) ? null : Trunc(label.Trim(), 100)
            };
            db.RfidTags.Add(tag);
            var msg = old != null
                ? $"{tech} {shape.ToLowerInvariant()} {uid} now replaces {old.Uid} on {cp.Name}."
                : $"{tech} {shape.ToLowerInvariant()} {uid} linked to {cp.Name}.";
            return new(true, msg, tag, old);
        }

        public static void Deactivate(RfidTag tag, string actor, string reason)
        {
            tag.IsActive = false;
            tag.DeactivatedAt = DateTime.UtcNow;
            tag.DeactivatedBy = Trunc(actor, 256);
            tag.DeactivateReason = Trunc(string.IsNullOrWhiteSpace(reason) ? "Removed" : reason.Trim(), 200);
        }

        /// <summary>Plain description for audit lines: "NFC card 04A21B9C".</summary>
        public static string Describe(RfidTag t) => $"{t.Technology} {t.Form.ToLowerInvariant()} {t.Uid}";

        private static string Trunc(string s, int max) => s.Length > max ? s[..max] : s;
    }
}
