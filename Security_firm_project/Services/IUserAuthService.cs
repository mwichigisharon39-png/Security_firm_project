using Security_firm_project.Models;
using System.Threading.Tasks;

namespace Security_firm_project.Services
{
    public interface IUserAuthService
    {
        Task<User?> ValidateAsync(string email, string password);
        /// <summary>Email and password only. Does not accept a guard work ID and phone.</summary>
        Task<User?> ValidatePasswordAsync(string email, string password);
        Task<User?> ValidateGuardAsync(string username, string phoneNumber);
        /// <summary>Guard in one company, matched by work ID and phone.</summary>
        Task<User?> ValidateCompanyGuardAsync(int organizationId, string workId, string phoneNumber);

        /// <summary>Companies whose guard matches this work ID and phone. Empty when none match.</summary>
        Task<IReadOnlyList<GuardCompanyMatch>> FindGuardCompaniesAsync(string workId, string phoneNumber);

        /// <summary>
        /// Sign-in check with lockout (NAN-24). Email/username + password, across all companies. Every matching account is
        /// checked (not just the first). Disabled accounts and companies that are not active count as wrong details.
        /// </summary>
        Task<LoginCheck> CheckPasswordAsync(string identifier, string password);

        /// <summary>Guard work ID (or username) + phone, with lockout. organizationId null = every company.</summary>
        Task<LoginCheck> CheckGuardAsync(int? organizationId, string workId, string phoneNumber);

        /// <summary>Guard (work ID / username + phone) or password account, one combined check with one lockout result.</summary>
        Task<LoginCheck> CheckAnyAsync(string identifier, string secret, int? guardOrganizationId = null);
    }

    public enum LoginOutcome { Invalid, Locked, Ok }

    /// <summary>Result of a sign-in check. Users = verified accounts (Ok only). NewlyLocked = accounts this attempt locked (for the audit).</summary>
    public sealed record LoginCheck(LoginOutcome Outcome, IReadOnlyList<User> Users, IReadOnlyList<User> NewlyLocked)
    {
        public static readonly LoginCheck Invalid = new(LoginOutcome.Invalid, Array.Empty<User>(), Array.Empty<User>());
    }

    public sealed record GuardCompanyMatch(int OrganizationId, string CompanyName, string Slug, string? LogoPath);
}
