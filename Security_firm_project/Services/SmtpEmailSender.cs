using System.Net;
using System.Net.Mail;
using Microsoft.Extensions.Options;

namespace Security_firm_project.Services
{
    public class SmtpEmailSender : IEmailSender
    {
        private readonly EmailSettings _settings;
        private readonly ISecretProvider _secrets;
        private readonly IWebHostEnvironment _env;
        private readonly ILogger<SmtpEmailSender> _logger;

        public SmtpEmailSender(
            IOptions<EmailSettings> settings,
            ISecretProvider secrets,
            IWebHostEnvironment env,
            ILogger<SmtpEmailSender> logger)
        {
            _settings = settings.Value;
            _secrets = secrets;
            _env = env;
            _logger = logger;
        }

        public bool IsConfigured
        {
            get
            {
                if (!_settings.Enabled) return false;
                if (!string.IsNullOrWhiteSpace(_settings.PickupDirectory)) return true;
                return !string.IsNullOrWhiteSpace(_settings.Host)
                    && !string.IsNullOrWhiteSpace(ResolveFromAddress());
            }
        }

        public async Task SendAsync(string to, string subject, string htmlBody)
        {
            if (string.IsNullOrWhiteSpace(to))
                throw new ArgumentException("Recipient is required.", nameof(to));

            if (!IsConfigured)
                throw new InvalidOperationException(
                    "Email is not configured. Set Email:Host, Email:FromAddress, and Email:Username/Password (or Email:PickupDirectory for local testing).");

            var fromAddress = ResolveFromAddress();
            using var message = new MailMessage
            {
                From = new MailAddress(fromAddress, _settings.FromName),
                Subject = subject,
                Body = htmlBody,
                IsBodyHtml = true
            };
            message.To.Add(to);

            using var client = await CreateClientAsync();
            await client.SendMailAsync(message);
            _logger.LogInformation("Invitation email sent to {Recipient}", to);
        }

        private string ResolveFromAddress()
        {
            if (!string.IsNullOrWhiteSpace(_settings.FromAddress))
                return _settings.FromAddress.Trim();
            return _settings.Username?.Trim() ?? string.Empty;
        }

        private async Task<SmtpClient> CreateClientAsync()
        {
            if (!string.IsNullOrWhiteSpace(_settings.PickupDirectory))
            {
                var folder = Path.IsPathRooted(_settings.PickupDirectory)
                    ? _settings.PickupDirectory
                    : Path.Combine(_env.ContentRootPath, _settings.PickupDirectory);
                Directory.CreateDirectory(folder);

                return new SmtpClient
                {
                    DeliveryMethod = SmtpDeliveryMethod.SpecifiedPickupDirectory,
                    PickupDirectoryLocation = folder
                };
            }

            var username = _settings.Username;
            var password = _settings.Password;
            if (string.IsNullOrWhiteSpace(password))
                password = await _secrets.GetSecretAsync("SmtpPassword") ?? string.Empty;

            var client = new SmtpClient(_settings.Host, _settings.Port)
            {
                EnableSsl = _settings.UseSsl,
                DeliveryMethod = SmtpDeliveryMethod.Network
            };

            if (!string.IsNullOrWhiteSpace(username))
                client.Credentials = new NetworkCredential(username, password);

            return client;
        }
    }
}
