using Microsoft.EntityFrameworkCore;
using Security_firm_project.Data;

namespace Security_firm_project.Services
{
    /// <summary>Shared phone normalisation and uniqueness (primary and secondary numbers).</summary>
    public static class PhoneNumbers
    {
        public static string? Normalize(string? raw)
        {
            if (string.IsNullOrWhiteSpace(raw)) return null;
            var s = raw.Trim();
            if (s.Length > 0 && (s[0] == 'O' || s[0] == 'o'))
                s = "0" + s[1..];
            var chars = new System.Text.StringBuilder();
            foreach (var c in s)
            {
                if (char.IsDigit(c)) chars.Append(c);
                else if (c == '+' && chars.Length == 0) chars.Append(c);
                else if (c is ' ' or '-' or '(' or ')') continue;
                else return null;
            }
            var normalized = chars.ToString();
            var digits = normalized.StartsWith('+') ? normalized[1..] : normalized;
            if (digits.Length < 9 || digits.Length > 15) return null;
            return normalized;
        }

        public static string? Digits(string? normalized)
        {
            if (string.IsNullOrEmpty(normalized)) return null;
            var d = normalized.StartsWith('+') ? normalized[1..] : normalized;
            if (d.StartsWith("254") && d.Length >= 12) d = "0" + d[3..];
            return d;
        }

        public const string InvalidMessage = "Enter a valid phone number: 9 to 15 digits, an optional leading +, spaces, dashes or brackets (a leading letter O becomes 0).";
        public const string TakenMessage = "This phone number is already used by another user. Each user needs their own number.";

        /// <summary>
        /// The one phone check for every create and edit path (primary or secondary number): normalises with <see cref="Normalize"/>, and
        /// rejects a number already used by ANY other user (primary or secondary, any format of the same number). Blank is allowed unless
        /// <paramref name="required"/>. <paramref name="sameAs"/> is the user's other number (a secondary may not repeat the primary).
        /// </summary>
        public static async Task<(string? Phone, string? Error)> ValidateAsync(Security_firm_projectContext db, string? raw, int? excludeUserId,
            bool required = false, string label = "Phone", string? sameAs = null)
        {
            if (string.IsNullOrWhiteSpace(raw))
                return required ? (null, $"{label}: enter a phone number.") : (null, null);
            var norm = Normalize(raw);
            if (norm == null) return (null, $"{label}: {InvalidMessage}");
            if (sameAs != null && Digits(Normalize(sameAs) ?? sameAs) == Digits(norm))
                return (null, $"{label}: this is the same as the main phone number.");
            if (await TakenAsync(db, norm, excludeUserId)) return (null, $"{label}: {TakenMessage}");
            return (norm, null);
        }

        public static async Task<bool> TakenAsync(Security_firm_projectContext db, string normalized, int? excludeUserId = null)
        {
            var digits = Digits(normalized);
            if (digits == null) return false;
            var users = await db.Users.IgnoreQueryFilters().AsNoTracking()
                .Where(u => excludeUserId == null || u.Id != excludeUserId)
                .Select(u => new { u.PhoneNumber, u.SecondaryPhoneNumber }).ToListAsync();
            return users.Any(u => Same(u.PhoneNumber, digits) || Same(u.SecondaryPhoneNumber, digits));
        }

        private static bool Same(string? stored, string digits)
        {
            var d = Digits(Normalize(stored) ?? stored);
            return d != null && d == digits;
        }
    }
}
