using System.ComponentModel.DataAnnotations;

namespace Security_firm_project.Models
{
    public class RolePermission
    {
        public int Id { get; set; }

        [Required]
        public int OrganizationId { get; set; }
        public Organization? Organization { get; set; }

        [Required]
        [StringLength(40)]
        public string RoleName { get; set; } = string.Empty;

        [Required]
        [StringLength(80)]
        public string PermissionKey { get; set; } = string.Empty;

        public bool Allowed { get; set; }
    }
}
