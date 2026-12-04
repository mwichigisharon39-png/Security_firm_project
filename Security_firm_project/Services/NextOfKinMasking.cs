using Security_firm_project.Models;

namespace Security_firm_project.Services
{
    /// <summary>
    /// Server-side masking for next-of-kin contact details. Pages render only the masked values;
    /// the full phone / email / address are fetched on demand from a reveal endpoint that repeats
    /// the page's own access check. ID numbers keep using <see cref="IdMasking"/> (admin reveal only).
    /// </summary>
    public static class NextOfKinMasking
    {
        /// <summary>+254712345678 -> +254 7** *** 678. Short values are fully masked; blank returns "".</summary>
        public static string MaskPhone(string? phone)
        {
            if (string.IsNullOrWhiteSpace(phone)) return string.Empty;
            var p = phone.Trim();
            if (p.StartsWith("+254") && p.Length == 13)
                return "+254 " + p[4] + "** *** " + p.Substring(10);
            if (p.Length < 6) return new string('*', p.Length);
            return p.Substring(0, 2) + new string('*', p.Length - 5) + p.Substring(p.Length - 3);
        }

        /// <summary>jane.doe@gmail.com -> j*******@gmail.com. Blank returns "".</summary>
        public static string MaskEmail(string? email)
        {
            if (string.IsNullOrWhiteSpace(email)) return string.Empty;
            var e = email.Trim();
            var at = e.IndexOf('@');
            if (at <= 0) return new string('*', Math.Min(e.Length, 8));
            return e[0] + new string('*', Math.Max(at - 1, 3)) + e.Substring(at);
        }

        /// <summary>Addresses are hidden entirely until revealed.</summary>
        public static string MaskAddress(string? address) =>
            string.IsNullOrWhiteSpace(address) ? string.Empty : "Hidden";

        /// <summary>JSON payload for a reveal endpoint (never includes the ID number).</summary>
        public static object RevealPayload(GuardNextOfKin k) => new
        {
            ok = true,
            phone = k.PhoneNumber ?? "",
            phone2 = k.AlternatePhoneNumber ?? "",
            email = k.Email ?? "",
            address = k.PhysicalAddress ?? ""
        };
    }

    /// <summary>Model for the shared _NextOfKinCard partial.</summary>
    public class NextOfKinCardModel
    {
        public GuardNextOfKin? Kin { get; set; }
        /// <summary>POST endpoint returning <see cref="NextOfKinMasking.RevealPayload"/>; blank = no reveal.</summary>
        public string? RevealUrl { get; set; }
        /// <summary>Extra form fields posted with the reveal request (e.g. guard=...).</summary>
        public Dictionary<string, string> RevealFields { get; set; } = new();
        /// <summary>Admins get the audited eye button on the ID number.</summary>
        public bool CanRevealId { get; set; }
        public string? EditUrl { get; set; }
        public string EmptyText { get; set; } = "No next of kin recorded.";
        /// <summary>Unique suffix for element ids when several cards share a page.</summary>
        public string Key { get; set; } = "nok";
        /// <summary>Render without the outer card chrome (e.g. inside a modal list).</summary>
        public bool Compact { get; set; }
        /// <summary>Start expanded (values still masked until Reveal).</summary>
        public bool StartOpen { get; set; }
    }
}
