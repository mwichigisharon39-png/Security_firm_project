namespace Security_firm_project.Models
{
    /// <summary>Links a PropertyAdmin-role user to a property they manage (composite key UserId + PropertyId).</summary>
    public class PropertyAdmin
    {
        public int UserId { get; set; }
        public User? User { get; set; }

        public int PropertyId { get; set; }
        public Property? Property { get; set; }
    }
}
