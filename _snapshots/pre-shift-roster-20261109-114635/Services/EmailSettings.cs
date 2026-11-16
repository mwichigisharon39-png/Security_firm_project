namespace Security_firm_project.Services
{
    public class EmailSettings
    {
        public const string SectionName = "Email";

        /// <summary>When false, invitations are stored but no message is sent.</summary>
        public bool Enabled { get; set; } = true;

        public string Host { get; set; } = string.Empty;
        public int Port { get; set; } = 587;
        public bool UseSsl { get; set; } = true;
        public string FromName { get; set; } = "Security Firm";
        public string FromAddress { get; set; } = string.Empty;
        public string Username { get; set; } = string.Empty;
        public string Password { get; set; } = string.Empty;

        /// <summary>
        /// Optional development drop folder. When set, messages are written as .eml files
        /// instead of going through SMTP (useful when no mailbox credentials are configured).
        /// </summary>
        public string PickupDirectory { get; set; } = string.Empty;
    }
}
