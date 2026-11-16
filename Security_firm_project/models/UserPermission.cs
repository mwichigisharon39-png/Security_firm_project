using System.ComponentModel.DataAnnotations;

namespace Security_firm_project.Models
{
    /// <summary>
    /// Per-user override of a role permission (composite key UserId + PermissionKey).
    /// Granted = true/false overrides the role default for this one user; no row = role default.
    /// </summary>
    public class UserPermission
    {
        public int UserId { get; set; }
        public User? User { get; set; }

        [Required]
        [StringLength(80)]
        public string PermissionKey { get; set; } = string.Empty;

        public bool Granted { get; set; }
    }
}
