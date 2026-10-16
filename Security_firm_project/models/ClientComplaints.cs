namespace Security_firm_project.Models
{
    public class ClientComplaints
    {
        public int Id { get; set; }
        public int? SiteId { get; set; }
        public Site? Site { get; set; }
        public string ClientUserId { get; set; } = string.Empty;
        public string Subject { get; set; } = string.Empty;
        public string Description { get; set; } = string.Empty;
        public string Status { get; set; } = "Open";
        public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

        /// <summary>
        /// Set when the client changes away from their default assigned site.
        /// Displayed on the Admin dashboard so the admin knows why the site changed.
        /// </summary>
        public string? SiteChangeReason { get; set; }
    }
}
