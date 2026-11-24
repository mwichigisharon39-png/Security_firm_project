using System;
using System.ComponentModel.DataAnnotations;

namespace Security_firm_project.Models
{
    public class ClientInvitation
    {
        public int Id { get; set; }

        [Required]
        public string Token { get; set; } = null!;

        [Required, EmailAddress]
        public string InvitedEmail { get; set; } = null!;

        public string SentByEmail { get; set; } = string.Empty;

        public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

        public DateTime ExpiresAt { get; set; } = DateTime.UtcNow.AddDays(7);

        public bool IsUsed { get; set; } = false;

        /// <summary>Admin's suggested guards on site (day / night); the client confirms or changes them when registering.</summary>
        [Range(0, 50)] public int DayGuardsRequired { get; set; } = 1;
        [Range(0, 50)] public int NightGuardsRequired { get; set; } = 1;

        /// <summary>Organization of the admin who sent the invite. The client always joins this org.</summary>
        public int? OrganizationId { get; set; }

        /// <summary>Optional property the admin pre-selected; the client confirms or picks another free property of the org.</summary>
        public int? PropertyId { get; set; }
    }
}
