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
    }

    public sealed record GuardCompanyMatch(int OrganizationId, string CompanyName, string Slug, string? LogoPath);
}
