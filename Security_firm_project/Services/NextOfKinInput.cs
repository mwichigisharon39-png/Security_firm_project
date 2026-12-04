using System.Text.RegularExpressions;
using Security_firm_project.Models;

namespace Security_firm_project.Services
{
    /// <summary>Form input for the optional "Next of kin" section (posted with the "nok." prefix).</summary>
    public class NextOfKinInput
    {
        public static readonly string[] Relationships = { "Spouse", "Parent", "Sibling", "Child", "Other" };

        public string? FullName { get; set; }
        public string? Relationship { get; set; }
        public string? RelationshipDetail { get; set; }
        public string? PhoneNumber { get; set; }
        /// <summary>Optional "Other phone" (second contact number).</summary>
        public string? AlternatePhoneNumber { get; set; }
        public string? NationalIdNumber { get; set; }
        public string? Email { get; set; }
        public string? PhysicalAddress { get; set; }

        /// <summary>Edit form only: clear the stored ID (a blank ID field otherwise keeps it).</summary>
        public bool ClearNationalId { get; set; }

        /// <summary>True when every field is blank (the section was skipped).</summary>
        public bool IsEmpty =>
            string.IsNullOrWhiteSpace(FullName) && string.IsNullOrWhiteSpace(Relationship) &&
            string.IsNullOrWhiteSpace(RelationshipDetail) && string.IsNullOrWhiteSpace(PhoneNumber) &&
            string.IsNullOrWhiteSpace(AlternatePhoneNumber) &&
            string.IsNullOrWhiteSpace(NationalIdNumber) && string.IsNullOrWhiteSpace(Email) &&
            string.IsNullOrWhiteSpace(PhysicalAddress);

        public static NextOfKinInput From(GuardNextOfKin? k) => k == null ? new NextOfKinInput() : new NextOfKinInput
        {
            FullName = k.FullName, Relationship = k.Relationship, RelationshipDetail = k.RelationshipDetail,
            PhoneNumber = k.PhoneNumber, AlternatePhoneNumber = k.AlternatePhoneNumber, NationalIdNumber = k.NationalIdNumber, Email = k.Email,
            PhysicalAddress = k.PhysicalAddress
        };

        /// <summary>
        /// Lenient Kenyan phone check: spaces, dashes, dots and brackets are ignored; a leading letter O is read as 0.
        /// Accepts 07xx/01xx (10 digits), 7xx/1xx (9 digits), 2547.., +2547.. (and 2541/+2541). Returns +254XXXXXXXXX or null.
        /// </summary>
        public static string? NormalizeKenyanPhone(string? raw)
        {
            if (string.IsNullOrWhiteSpace(raw)) return null;
            var s = raw.Trim();
            if (s[0] == 'O' || s[0] == 'o') s = "0" + s.Substring(1);
            s = Regex.Replace(s, @"[\s\-\.\(\)]", "");
            var m = Regex.Match(s, @"^(?:\+?254|0)?([17]\d{8})$");
            return m.Success ? "+254" + m.Groups[1].Value : null;
        }

        private static string? Clean(string? v, int max)
        {
            if (string.IsNullOrWhiteSpace(v)) return null;
            v = v.Trim();
            return v.Length > max ? v.Substring(0, max) : v;
        }

        /// <summary>Validates and normalises in place. Returns user-friendly errors (empty = OK). An empty section is valid.</summary>
        public List<string> Validate()
        {
            var errors = new List<string>();
            if (IsEmpty) return errors;

            FullName = Clean(FullName, 150);
            RelationshipDetail = Clean(RelationshipDetail, 60);
            NationalIdNumber = Clean(NationalIdNumber, 20);
            Email = Clean(Email, 150)?.ToLowerInvariant();
            PhysicalAddress = Clean(PhysicalAddress, 300);
            Relationship = Clean(Relationship, 20);

            if (FullName == null) errors.Add("Next of kin: full name is required when any next-of-kin detail is entered.");

            var phone = NormalizeKenyanPhone(PhoneNumber);
            if (string.IsNullOrWhiteSpace(PhoneNumber))
                errors.Add("Next of kin: phone number is required when any next-of-kin detail is entered.");
            else if (phone == null)
                errors.Add("Next of kin: enter a valid Kenyan phone number, e.g. 0712 345 678 or +254 712 345 678.");
            else PhoneNumber = phone;

            // Other phone: optional, same Kenyan format as the main number, and must differ from it.
            // On an error the typed value is left as it was so the form shows it again.
            if (string.IsNullOrWhiteSpace(AlternatePhoneNumber)) AlternatePhoneNumber = null;
            else
            {
                var other = NormalizeKenyanPhone(AlternatePhoneNumber);
                if (other == null)
                    errors.Add("Next of kin: the other phone number is not valid. Enter a Kenyan number, e.g. 0712 345 678, or leave it empty.");
                else if (phone != null && other == phone)
                    errors.Add("Next of kin: the other phone number is the same as the main number. Enter a different number or leave it empty.");
                else AlternatePhoneNumber = other;
            }

            if (Relationship != null && !Relationships.Contains(Relationship))
                errors.Add("Next of kin: choose a relationship from the list.");
            if (Relationship == "Other" && RelationshipDetail == null)
                errors.Add("Next of kin: describe the relationship when you choose \"Other\" (e.g. Uncle, Friend).");
            if (Relationship != "Other") RelationshipDetail = null;

            if (NationalIdNumber != null && !Regex.IsMatch(NationalIdNumber, @"^[A-Za-z0-9]{5,20}$"))
                errors.Add("Next of kin: national ID / passport number should be 5-20 letters or digits.");
            if (Email != null && !new System.ComponentModel.DataAnnotations.EmailAddressAttribute().IsValid(Email))
                errors.Add("Next of kin: enter a valid email address, or leave it empty.");
            return errors;
        }

        /// <summary>Copies validated values onto the entity. Returns the names of fields that changed (for the audit log).</summary>
        public List<string> ApplyTo(GuardNextOfKin k)
        {
            var changed = new List<string>();
            void Set(string name, string? oldV, string? newV, Action<string?> set)
            {
                if (!string.Equals(oldV ?? "", newV ?? "", StringComparison.Ordinal)) { changed.Add(name); set(newV); }
            }
            Set("Full name", k.FullName, FullName, v => k.FullName = v ?? "");
            Set("Relationship", k.Relationship, Relationship, v => k.Relationship = v);
            Set("Relationship detail", k.RelationshipDetail, RelationshipDetail, v => k.RelationshipDetail = v);
            Set("Phone", k.PhoneNumber, PhoneNumber, v => k.PhoneNumber = v ?? "");
            // The audit gets "Other number added / changed / removed", never the number itself.
            var oldOther = string.IsNullOrWhiteSpace(k.AlternatePhoneNumber) ? null : k.AlternatePhoneNumber;
            var newOther = string.IsNullOrWhiteSpace(AlternatePhoneNumber) ? null : AlternatePhoneNumber;
            if (!string.Equals(oldOther ?? "", newOther ?? "", StringComparison.Ordinal))
            {
                changed.Add(oldOther == null ? "Other number added" : newOther == null ? "Other number removed" : "Other number changed");
                k.AlternatePhoneNumber = newOther;
            }
            Set("National ID", k.NationalIdNumber, NationalIdNumber, v => k.NationalIdNumber = v);
            Set("Email", k.Email, Email, v => k.Email = v);
            Set("Address", k.PhysicalAddress, PhysicalAddress, v => k.PhysicalAddress = v);
            return changed;
        }

        /// <summary>Suffix for "next of kin recorded" audit lines: notes that an other number was given, without the number.</summary>
        public static string OtherNumberNote(GuardNextOfKin k) =>
            string.IsNullOrWhiteSpace(k.AlternatePhoneNumber) ? "" : "; other number added";
    }
}