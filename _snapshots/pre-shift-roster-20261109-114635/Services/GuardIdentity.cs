using System;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using Security_firm_project.Data;
using Security_firm_project.Models;

namespace Security_firm_project.Services
{
    /// <summary>
    /// One guard = one stable id. Prefer Username, then email local-part.
    /// Email, username, and phone all resolve to the same User row / GuardId.
    /// </summary>
    public static class GuardIdentity
    {
        public static string CanonicalId(User user)
        {
            if (user == null) return "Unknown";
            if (!string.IsNullOrWhiteSpace(user.Username))
                return user.Username.Trim();
            if (!string.IsNullOrWhiteSpace(user.Email))
            {
                var email = user.Email.Trim();
                var at = email.IndexOf('@');
                return at > 0 ? email.Substring(0, at) : email;
            }
            return user.Id.ToString();
        }

        public static async Task<User?> FindGuardAsync(Security_firm_projectContext db, string? credential)
        {
            if (string.IsNullOrWhiteSpace(credential)) return null;
            var key = credential.Trim().ToLowerInvariant();
            var phone = UserAuthService.NormalizePhoneNumber(credential);
            var local = key.Contains('@') ? key.Split('@')[0] : key;

            // SQL-translatable lookup first (no NormalizePhoneNumber in expression tree).
            var user = await db.Users.FirstOrDefaultAsync(u =>
                u.Role == "Guard" && (
                    (u.Username != null && u.Username.ToLower() == key) ||
                    (u.Username != null && u.Username.ToLower() == local) ||
                    (u.Email != null && u.Email.ToLower() == key) ||
                    (u.Email != null && u.Email.ToLower() == local + "@security.com")
                ));

            if (user != null) return user;

            // Phone match in memory (normalization is not EF-translatable).
            if (!string.IsNullOrEmpty(phone))
            {
                var guards = await db.Users.Where(u => u.Role == "Guard" && u.PhoneNumber != null).ToListAsync();
                return guards.FirstOrDefault(u =>
                    UserAuthService.NormalizePhoneNumber(u.PhoneNumber) == phone);
            }

            return null;
        }

        public static async Task<string> ResolveCanonicalGuardIdAsync(Security_firm_projectContext db, string? raw)
        {
            var user = await FindGuardAsync(db, raw);
            return user != null ? CanonicalId(user) : (raw?.Trim() ?? "Unknown");
        }
    }
}