using System;

namespace Security_firm_project.Models
{
    public class SupervisorZone
    {
        public int Id { get; set; }

        public int UserId { get; set; }
        public User User { get; set; } = null!;

        public int ZoneId { get; set; }
        public Zone Zone { get; set; } = null!;

        public DateTime AssignedAt { get; set; } = DateTime.UtcNow;
    }
}
