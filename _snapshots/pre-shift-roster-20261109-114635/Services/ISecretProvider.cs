using System.Threading.Tasks;

namespace Security_firm_project.Services
{
    public interface ISecretProvider
    {
        Task<string?> GetSecretAsync(string key);
        Task SetSecretAsync(string key, string value);
    }
}
