using System.ComponentModel.DataAnnotations;

namespace Security_firm_project.Models
{
    /// <summary>A client property (estate, building, compound, office). The property IS the guarded location: it carries the geofence, guards required and supervisor that used to live on a separate Site.</summary>
    public class Property
    {
        public int Id { get; set; }

        [Required]
        public int OrganizationId { get; set; }
        public Organization? Organization { get; set; }

        [Required]
        [StringLength(150)]
        public string Name { get; set; } = string.Empty;

        [Required]
        public int PropertyTypeId { get; set; }
        public PropertyType? PropertyType { get; set; }

        /// <summary>Required sub type; must belong to <see cref="PropertyTypeId"/> and the same organisation (checked in the app).</summary>
        [Required]
        public int PropertySubTypeId { get; set; }
        public PropertySubType? PropertySubType { get; set; }

        [StringLength(300)]
        public string? Address { get; set; }

        /// <summary>Owner: a Client user in the same organisation (optional). Validated in the app, no DB FK.</summary>
        public int? ClientUserId { get; set; }

        [StringLength(150)]
        public string? ContactName { get; set; }

        [StringLength(30)]
        public string? ContactPhone { get; set; }

        [StringLength(150)]
        public string? ContactEmail { get; set; }

        public bool IsActive { get; set; } = true;

        public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

        /// <summary>Public portal key: the property's sign-in page is /nanosec/{company}/{Slug}. Unique across the system when set.</summary>
        [StringLength(80)]
        public string? Slug { get; set; }

        /// <summary>Web path of the uploaded logo (/uploads/properties/...), shown on the property portal.</summary>
        [StringLength(260)]
        public string? LogoPath { get; set; }

        /// <summary>Portal accent colour as #RRGGBB. Empty means the neutral default.</summary>
        [StringLength(7)]
        public string? BrandColor { get; set; }

        /// <summary>When false, /nanosec/{company}/{Slug} shows "not available" and nobody can sign in there.</summary>
        public bool IsLoginEnabled { get; set; } = true;

        /// <summary>Region the property is in. Nullable in the DB so older properties still load; the Ops form requires it.</summary>
        public int? RegionId { get; set; }
        public Region? Region { get; set; }

        /// <summary>Zone the property is in (must sit under <see cref="RegionId"/>; checked in the app). Used as the default zone for new properties.</summary>
        public int? ZoneId { get; set; }
        public Zone? Zone { get; set; }

        // ---- Former Site fields: a property IS the site (geofence, guards required, supervisor) ----

        /// <summary>Map location of the property. Required in the Ops form; 0/0 means "not set yet" for older properties.</summary>
        public double Latitude { get; set; }
        public double Longitude { get; set; }

        /// <summary>Base geofence radius (hard boundary). Guards must be within this distance.</summary>
        public double GeofenceRadiusMeters { get; set; } = 100.0;

        /// <summary>Tolerance buffer added on top of the base radius. Check-ins within base+buffer are flagged as warnings rather than hard failures.</summary>
        public double GeofenceBufferMeters { get; set; } = 50.0;

        /// <summary>Total effective radius = base + buffer. Used for the outermost acceptance boundary.</summary>
        public double EffectiveRadiusMeters => GeofenceRadiusMeters + GeofenceBufferMeters;

        /// <summary>Guards the client requires on the property during the day shift (0-50).</summary>
        [Range(0, 50)]
        public int DayGuardsRequired { get; set; } = 1;

        /// <summary>Guards the client requires on the property during the night shift (0-50).</summary>
        [Range(0, 50)]
        public int NightGuardsRequired { get; set; } = 1;

        /// <summary>Optional direct supervisor (a Supervisor user in the same organisation). Zone supervisors cover the property as well.</summary>
        public int? SupervisorUserId { get; set; }
        public User? SupervisorUser { get; set; }

        /// <summary>How many days check-in, incident, resolution, incident update and patrol photos are kept for this property. 1 to 90. Default 30.</summary>
        public int PhotoRetentionDays { get; set; } = 30;

        /// <summary>
        /// Photo deletion: "Auto" (default) = a notice 3 days ahead, then the nightly cleaner deletes photos past the keep period
        /// unless they are held. "Manual" = the cleaner never deletes; photos past the keep period are due for review and are only
        /// removed after an admin approves the deletion on the final approval screen.
        /// </summary>
        [Required, StringLength(10)]
        public string PhotoDeletionMode { get; set; } = "Auto";

        /// <summary>
        /// NAN-21: when a guard sends the handover to the supervisors because the relief has not checked in.
        /// "Automatic" = the guard may check out straight away; "Permission" (default) = only after a supervisor acknowledges.
        /// </summary>
        [Required, StringLength(20)]
        public string LeaveMode { get; set; } = "Permission";

        /// <summary>NAN-21: minutes after the outgoing guard checked out (supervisor-held handover) before the property's supervisors are alerted that the substitute has not checked in.</summary>
        [Range(5, 1440)]
        public int UncoveredAlertMinutes { get; set; } = 30;

        /// <summary>This property's own patrol scan method ("QR", "NFC" or "RFID"). Null = use the company default.</summary>
        [StringLength(10)]
        public string? ScanMethod { get; set; }

        public ICollection<PropertyAdmin> Admins { get; set; } = new List<PropertyAdmin>();
    }
}
