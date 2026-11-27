using System.Text.RegularExpressions;

namespace Security_firm_project.Services
{
    /// <summary>
    /// The one password policy for every place a NEW password is set (client registration / set-password,
    /// forgot/reset password, admin-created staff, guard login reset). Existing passwords are never re-checked at login.
    /// Keep the client-side checklist (Views/Shared/_PasswordChecklist.cshtml) in step with these rules.
    /// </summary>
    public static class PasswordPolicy
    {
        public const int MinLength = 8;
        public const int MaxLength = 128;

        /// <summary>
        /// One temporary password for every new non-guard account. Guards keep their contact number.
        /// Shown filled in on create-user forms. Never write this value into an audit detail.
        /// </summary>
        public const string SharedDefault = "NanoSec@123";

        public static readonly string[] Rules =
        {
            $"At least {MinLength} characters",
            "At least one letter",
            "At least one number"
        };

        /// <summary>Null when valid, else the first problem. Pass <paramref name="confirm"/> = null when the form has no confirm field.</summary>
        public static string? Validate(string? password, string? confirm = null, bool checkConfirm = false)
        {
            if (string.IsNullOrEmpty(password) || password.Length < MinLength) return $"Password must be at least {MinLength} characters.";
            if (password.Length > MaxLength) return $"Password must be at most {MaxLength} characters.";
            if (!Regex.IsMatch(password, "[A-Za-z]")) return "Password must contain at least one letter.";
            if (!Regex.IsMatch(password, "[0-9]")) return "Password must contain at least one number.";
            if (checkConfirm && password != confirm) return "Passwords do not match.";
            return null;
        }

        public static bool IsSharedDefault(string? password) =>
            string.Equals(password?.Trim(), SharedDefault, StringComparison.Ordinal);

        public static bool IsGuardRole(string? role) =>
            string.Equals(role, "Guard", StringComparison.OrdinalIgnoreCase);

        /// <summary>True when the admin left the temporary password blank or kept the old shared one: the system then issues a random one.</summary>
        public static bool WantsGenerated(string? posted) =>
            string.IsNullOrWhiteSpace(posted) || IsSharedDefault(posted);

        /// <summary>A random 12-character temporary password (letters and digits, no look-alikes). Never the shared default.</summary>
        public static string GenerateTemporary()
        {
            const string letters = "abcdefghjkmnpqrstuvwxyzABCDEFGHJKLMNPQRSTUVWXYZ";
            const string digits = "23456789";
            const string all = letters + digits;
            string pw;
            do
            {
                var chars = new char[12];
                for (var i = 0; i < chars.Length; i++) chars[i] = all[System.Security.Cryptography.RandomNumberGenerator.GetInt32(all.Length)];
                // Guarantee at least one letter and one digit, in two different positions.
                var l = System.Security.Cryptography.RandomNumberGenerator.GetInt32(chars.Length);
                chars[l] = letters[System.Security.Cryptography.RandomNumberGenerator.GetInt32(letters.Length)];
                var g = (l + 1 + System.Security.Cryptography.RandomNumberGenerator.GetInt32(chars.Length - 1)) % chars.Length;
                chars[g] = digits[System.Security.Cryptography.RandomNumberGenerator.GetInt32(digits.Length)];
                pw = new string(chars);
            } while (Validate(pw) != null || IsSharedDefault(pw) || !pw.Any(char.IsLetter) || !pw.Any(char.IsDigit));
            return pw;
        }

        /// <summary>The line appended to an on-screen confirmation when the system issued the temporary password. Shown once; never log or audit it.</summary>
        public static string ShownOnce(string password) =>
            " Temporary password (shown once, copy it now): " + password;

        /// <summary>
        /// NAN-42: blank or the old shared default now gets a fresh RANDOM temporary password (the caller shows it once on screen),
        /// and a change is always required at first sign-in. A different password is kept. <paramref name="mustChangeIfCustom"/>
        /// is the form's own "must change" choice for that other password.
        /// </summary>
        public static (string Password, bool MustChange, string? Error) ResolveIssuedPassword(string? posted, bool mustChangeIfCustom)
        {
            var temp = posted?.Trim() ?? "";
            if (WantsGenerated(temp))
                return (GenerateTemporary(), true, null);
            var err = Validate(temp);
            if (err != null) return ("", false, err);
            return (temp, mustChangeIfCustom, null);
        }

        /// <summary>
        /// Session gate for a successful sign-in. Guards are never forced through it.
        /// A non-guard is gated when the account flag is set, or when the password they just used is the shared default.
        /// Does not write the flag.
        /// </summary>
        public static bool MustChangeOnSignIn(string? role, bool mustChangePassword, string? passwordUsed)
        {
            if (IsGuardRole(role)) return false;
            if (mustChangePassword) return true;
            return IsSharedDefault(passwordUsed);
        }

        /// <summary>Message when someone tries to keep or choose the shared temporary password as their own.</summary>
        public const string NotTemporaryMessage = "Choose a password that is not the temporary password.";
    }
}
