using System;

namespace Security_firm_project.Models
{
    /// <summary>
    /// Supervisor-to-property link. A property has at most one MAIN supervisor (IsMain) and any number of covering
    /// supervisors; a supervisor can be main on / cover several properties. Properties.SupervisorUserId (main) and
    /// Users.AssignedPropertyId (first covering) are kept as mirrors for one release.
    /// </summary>
    public class PropertySupervisor
    {
        public int Id { get; set; }

        public int PropertyId { get; set; }
        public Property Property { get; set; } = null!;

        public int SupervisorUserId { get; set; }
        public User SupervisorUser { get; set; } = null!;

        public bool IsMain { get; set; }

        public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    }
}
