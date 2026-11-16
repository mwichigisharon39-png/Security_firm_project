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
    }
}
