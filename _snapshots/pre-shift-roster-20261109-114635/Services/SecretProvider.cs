using Microsoft.EntityFrameworkCore;
using Security_firm_project.Data;
using System.Threading.Tasks;

namespace Security_firm_project.Services
{
    public class SecretProvider : ISecretProvider
    {
        private readonly Security_firm_projectContext _context;

        public SecretProvider(Security_firm_projectContext context)
        {
            _context = context;
        }

        public async Task<string?> GetSecretAsync(string key)
        {
            var secret = await _context.Secrets.FirstOrDefaultAsync(s => s.Key == key);
            return secret?.Value;
        }

        public async Task SetSecretAsync(string key, string value)
        {
            var secret = await _context.Secrets.FirstOrDefaultAsync(s => s.Key == key);
            if (secret == null)
            {
                secret = new Models.Secret { Key = key, Value = value };
                _context.Secrets.Add(secret);
            }
            else
            {
                secret.Value = value;
            }
            await _context.SaveChangesAsync();
        }
    }
}
