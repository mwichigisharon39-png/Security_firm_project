using System;
using System.ComponentModel.DataAnnotations;

namespace Security_firm_project.Models
{
    public class GuardPhoto
    {
        public int Id { get; set; }

        [Required]
        public string GuardId { get; set; } = string.Empty; // reference to guard's user Id

        [Required]
        public string PhotoPath { get; set; } = string.Empty; // relative path under wwwroot/uploads/guardphotos/

        public DateTime Timestamp { get; set; } = DateTime.UtcNow;
    }
}
