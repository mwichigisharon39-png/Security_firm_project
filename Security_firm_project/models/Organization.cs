using System;
using System.ComponentModel.DataAnnotations;

namespace Security_firm_project.Models
{
    /// <summary>Whether the company may sign in. Suspended is temporary; Deactivated is closed. Both block sign-in.</summary>
    public static class OrganizationAccountStatus
    {
        public const string Active = "Active";
        public const string Suspended = "Suspended";
        public const string Deactivated = "Deactivated";

        public static readonly string[] All = { Active, Suspended, Deactivated };

        public static bool IsKnown(string? status) =>
            All.Contains(status ?? "", StringComparer.Ordinal);
    }

    /// <summary>What the superadmin records for the company's subscription. There is no payment processor behind this.</summary>
    public static class OrganizationSubscriptionStatus
    {
        public const string None = "None";
        public const string Trial = "Trial";
        public const string Active = "Active";
        public const string PastDue = "PastDue";
        public const string Expired = "Expired";

        public static readonly string[] All = { None, Trial, Active, PastDue, Expired };

        public static bool IsKnown(string? status) =>
            All.Contains(status ?? "", StringComparer.Ordinal);

        public static string Label(string? status) => status switch
        {
            PastDue => "Past due",
            _ => string.IsNullOrEmpty(status) ? None : status
        };
    }

    public class Organization
    {
        public int Id { get; set; }
        public string Name { get; set; } = string.Empty;
        public string BusinessRegistrationNumber { get; set; } = string.Empty;
        public string ContactEmail { get; set; } = string.Empty;
        public string Phone { get; set; } = string.Empty;

        [StringLength(300)]
        public string Address { get; set; } = string.Empty;

        /// <summary>Web path under /uploads/company-logos, or null when no logo has been uploaded.</summary>
        [StringLength(260)]
        public string? LogoPath { get; set; }

        /// <summary>Generated company identifier, unique on the platform. Not the URL.</summary>
        [StringLength(20)]
        public string CompanyCode { get; set; } = string.Empty;

        /// <summary>URL key. The company page /nanosec/{Slug} is the Operations Admin sign-in; its properties are /nanosec/{Slug}/{property}.</summary>
        public string Slug { get; set; } = string.Empty;

        /// <summary>Kept in step with <see cref="AccountStatus"/>: true only while the company is Active.</summary>
        public bool IsActive { get; set; } = true;

        [StringLength(20)]
        public string AccountStatus { get; set; } = OrganizationAccountStatus.Active;

        [StringLength(20)]
        public string SubscriptionStatus { get; set; } = OrganizationSubscriptionStatus.None;

        public DateTime? SubscriptionRenewsOn { get; set; }

        /// <summary>
        /// NAN-37: when true (default) properties may have property admins (PropertyAdmins links) who sign in on the property page.
        /// When false the company has no property admin sign-in: the links are removed (recorded for undo in the audit log) and
        /// the operations admin manages every property, opening its property admin area with their own login.
        /// </summary>
        public bool UsePropertyAdmins { get; set; } = true;

        /// <summary>
        /// Guard photos: how many past days of check-in photos a client may view (0 = today only). Set by the operations admin.
        /// The photo cleaner keeps check-in photos at least this long for every property of the company.
        /// </summary>
        public int ClientPhotoHistoryDays { get; set; }

        /// <summary>Company photo storage limit in MB (100 to 20,480; default 2,048). Notices at 80% and 100%; uploads are never blocked.</summary>
        public int PhotoStorageLimitMb { get; set; } = 2048;

        /// <summary>When the last 80% storage notice was sent (UTC). Cleared when usage drops below 80%.</summary>
        public DateTime? PhotoStorageNotified80At { get; set; }

        /// <summary>When the last 100% storage notice was sent (UTC). Cleared when usage drops below 100%.</summary>
        public DateTime? PhotoStorageNotified100At { get; set; }

        /// <summary>NAN-43: longest a shift may run including extensions (1-36 hours; 36 is the system limit).</summary>
        public int MaxShiftHours { get; set; } = 36;

        /// <summary>NAN-43: rest recommended after a shift that ran past its planned end (warning only in pickers).</summary>
        public int RestAfterLongShiftHours { get; set; } = 12;

        /// <summary>
        /// The one way guards check patrol checkpoints at this company's properties unless a property sets its own:
        /// "QR" (camera), "NFC" (tap a card, fob or tag) or "RFID" (handheld scanner). See <c>Property.ScanMethod</c>.
        /// </summary>
        [Required, StringLength(10)]
        public string DefaultScanMethod { get; set; } = "QR";

        /// <summary>Named contact person shown to the client on the Contact page. Set by the operations admin.</summary>
        [StringLength(150)]
        public string? ContactPersonName { get; set; }

        [StringLength(40)]
        public string? ContactPersonPhone { get; set; }

        [StringLength(256)]
        public string? ContactPersonEmail { get; set; }

        /// <summary>Optional second contact person for the client Contact page.</summary>
        [StringLength(150)]
        public string? SecondaryContactPersonName { get; set; }

        [StringLength(40)]
        public string? SecondaryContactPersonPhone { get; set; }

        [StringLength(256)]
        public string? SecondaryContactPersonEmail { get; set; }

        public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

        public ICollection<Property> Properties { get; set; } = new List<Property>();

        public bool CanSignIn => AccountStatus == OrganizationAccountStatus.Active;

        public void ApplyAccountStatus(string status)
        {
            AccountStatus = status;
            IsActive = status == OrganizationAccountStatus.Active;
        }
    }
}
