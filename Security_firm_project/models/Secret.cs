using System.ComponentModel.DataAnnotations;

namespace Security_firm_project.Models
{
    public class Secret
    {
        public int Id { get; set; }

        [Required]
        [MaxLength(255)]
        public string Key { get; set; } = null!;

        [Required]
        public string Value { get; set; } = null!;
    }
}
