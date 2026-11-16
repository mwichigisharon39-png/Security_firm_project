namespace Security_firm_project.Services
{
    public interface IEmailSender
    {
        bool IsConfigured { get; }

        Task SendAsync(string to, string subject, string htmlBody);
    }
}
