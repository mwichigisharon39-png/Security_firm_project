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
