namespace Security_firm_project.Models
{
    public class Site
    {
        public int Id { get; set; }
        public string Name { get; set; } = string.Empty;
        public string Address { get; set; } = string.Empty;
        public double Latitude { get; set; }
        public double Longitude { get; set; }

        /// <summary>Base geofence radius (hard boundary). Guards must be within this distance.</summary>
        public double GeofenceRadiusMeters { get; set; } = 100.0;

        /// <summary>Tolerance buffer added on top of the base radius. Check-ins within base+buffer
        /// are flagged as warnings rather than hard failures.</summary>
        public double GeofenceBufferMeters { get; set; } = 50.0;

        /// <summary>Total effective radius = base + buffer. Used for the outermost acceptance boundary.</summary>
        public double EffectiveRadiusMeters => GeofenceRadiusMeters + GeofenceBufferMeters;

        public int ClientUserId { get; set; }

        /// <summary>Guards the client requires on site during the day shift (0-50).</summary>
        [System.ComponentModel.DataAnnotations.Range(0, 50)]
        public int DayGuardsRequired { get; set; } = 1;

        /// <summary>Guards the client requires on site during the night shift (0-50).</summary>
        [System.ComponentModel.DataAnnotations.Range(0, 50)]
        public int NightGuardsRequired { get; set; } = 1;

        // Multi-tenancy: Organization association
        public int? OrganizationId { get; set; }
        public Organization? Organization { get; set; }

        // Zone association: A site can belong to only one zone
        public int? ZoneId { get; set; }
        public Zone? Zone { get; set; }

        // Property association: sites created in the Ops portal sit under a property (null for older sites)
        public int? PropertyId { get; set; }
        public Property? Property { get; set; }

        // Specific supervisor association: A site can have a specific assigned supervisor
        public int? SupervisorUserId { get; set; }
        public User? SupervisorUser { get; set; }
    }
}