using System;

namespace Security_firm_project.Models
{
    public class SupervisorRegion
    {
        public int Id { get; set; }

        public int UserId { get; set; }
        public User User { get; set; } = null!;

        public int RegionId { get; set; }
        public Region Region { get; set; } = null!;

        public DateTime AssignedAt { get; set; } = DateTime.UtcNow;
    }
}
