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

        /// <summary>
        /// Blank or the shared default becomes the shared default and must be changed on first sign-in.
        /// A different password is kept. <paramref name="mustChangeIfCustom"/> is the form's own
        /// "must change" choice for that other password. The shared default always requires a change.
        /// </summary>
        public static (string Password, bool MustChange, string? Error) ResolveIssuedPassword(string? posted, bool mustChangeIfCustom)
        {
            var temp = posted?.Trim() ?? "";
            if (temp.Length == 0 || IsSharedDefault(temp))
                return (SharedDefault, true, null);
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
