namespace Security_firm_project.Models
{
    public class ClientComplaints
    {
        public int Id { get; set; }
        public int? PropertyId { get; set; }
        public Property? Property { get; set; }
        public string ClientUserId { get; set; } = string.Empty;
        public string Subject { get; set; } = string.Empty;
        public string Description { get; set; } = string.Empty;
        public string Status { get; set; } = "Open";
        public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

        /// <summary>
        /// Set when the client changes away from their default assigned property.
        /// Displayed on the Admin dashboard so the admin knows why the property changed.
        /// </summary>
        public string? PropertyChangeReason { get; set; }
    }
}
