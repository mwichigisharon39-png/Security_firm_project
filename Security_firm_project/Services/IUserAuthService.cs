using Security_firm_project.Models;
using System.Threading.Tasks;

namespace Security_firm_project.Services
{
    public interface IUserAuthService
    {
        Task<User?> ValidateAsync(string email, string password);
        Task<User?> ValidateGuardAsync(string username, string phoneNumber);
    }
}
