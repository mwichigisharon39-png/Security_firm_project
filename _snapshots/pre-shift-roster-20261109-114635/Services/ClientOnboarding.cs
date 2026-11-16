using System.Net;
using System.Security.Cryptography;

namespace Security_firm_project.Services
{
    /// <summary>
    /// Client onboarding helpers: one-time link tokens, the shared password policy, and the branded nanosec emails.
    /// Passwords are only ever chosen by the client on the set-password page; nothing here creates or emails one.
    /// </summary>
    public static class ClientOnboarding
    {
        /// <summary>Invite / set-password links are valid this long and single use.</summary>
        public static readonly TimeSpan LinkLifetime = TimeSpan.FromHours(72);
        public const string LinkLifetimeText = "72 hours";

        /// <summary>Password rules: the shared <see cref="PasswordPolicy"/>.</summary>
        public const int MinPasswordLength = PasswordPolicy.MinLength;
        public static string[] PasswordRules => PasswordPolicy.Rules;

        /// <summary>Invalidates the email's open set-password/reset links and stores a new single-use 72h token.</summary>
        public static async Task<Models.PasswordResetToken> IssueSetPasswordTokenAsync(Data.Security_firm_projectContext db, string email)
        {
            var lower = email.Trim().ToLower();
            foreach (var old in db.PasswordResetTokens.Where(t => t.Email.ToLower() == lower && !t.IsUsed).ToList())
                old.IsUsed = true;
            var tok = new Models.PasswordResetToken
            {
                Token = NewToken(), Email = lower,
                CreatedAt = DateTime.UtcNow, ExpiresAt = DateTime.UtcNow + LinkLifetime, IsUsed = false
            };
            db.PasswordResetTokens.Add(tok);
            await db.SaveChangesAsync();
            return tok;
        }

        /// <summary>Cryptographically random, URL-safe token (256 bits).</summary>
        public static string NewToken() =>
            Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)).Replace("+", "-").Replace("/", "_").Replace("=", "");

        /// <summary>Null when the password meets the shared policy (and matches the confirmation), else the first problem.</summary>
        public static string? ValidatePassword(string? password, string? confirm) => PasswordPolicy.Validate(password, confirm, checkConfirm: true);

        /// <summary>Branded email with a button, the plain URL and the expiry. No password is ever included.</summary>
        public static string BuildEmail(string heading, string intro, string buttonText, string link, DateTime expiresUtc, string? senderOrgName = null)
        {
            var url = WebUtility.HtmlEncode(link);
            var eat = expiresUtc.AddHours(3); // EAT = UTC+3, no DST
            return
                "<div style=\"font-family:Arial,Helvetica,sans-serif;max-width:540px;margin:0 auto;color:#222\">" +
                "<div style=\"background:#0f172a;color:#f38b1c;padding:16px 22px;border-radius:8px 8px 0 0;font-size:20px;font-weight:bold;letter-spacing:.5px\">nanosec</div>" +
                "<div style=\"border:1px solid #e5e7eb;border-top:0;padding:22px;border-radius:0 0 8px 8px\">" +
                $"<h2 style=\"margin:0 0 14px;font-size:20px\">{WebUtility.HtmlEncode(heading)}</h2>" +
                (string.IsNullOrWhiteSpace(senderOrgName) ? "" : $"<p style=\"color:#555;font-size:13px;margin:0 0 10px\">From: <strong>{WebUtility.HtmlEncode(senderOrgName)}</strong></p>") +
                "<p>Hello,</p>" +
                $"<p>{WebUtility.HtmlEncode(intro)}</p>" +
                "<p>You will choose your own password on the next page. nanosec will never send you a password by email.</p>" +
                "<p style=\"margin:26px 0\">" +
                $"<a href=\"{url}\" style=\"background:#f38b1c;color:#ffffff;padding:12px 28px;border-radius:6px;text-decoration:none;display:inline-block;font-weight:bold\">{WebUtility.HtmlEncode(buttonText)}</a>" +
                "</p>" +
                $"<p style=\"color:#555;font-size:13px\">This link expires in <strong>{LinkLifetimeText}</strong> (on {eat:dd MMM yyyy HH:mm} EAT) and can only be used once. " +
                "If it has expired, ask your nanosec administrator to resend the invitation.</p>" +
                "<p style=\"color:#555;font-size:13px\">If the button does not work, copy and paste this link into your browser:<br/>" +
                $"<a href=\"{url}\">{url}</a></p>" +
                "<p style=\"color:#888;font-size:12px\">If you were not expecting this email, you can safely ignore it.</p>" +
                "</div></div>";
        }
    }
}
