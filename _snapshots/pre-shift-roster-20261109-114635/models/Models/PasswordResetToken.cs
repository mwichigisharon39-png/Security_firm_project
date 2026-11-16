using System;
using System.ComponentModel.DataAnnotations;

namespace Security_firm_project.Models
{
    public class PasswordResetToken
    {
        public int Id { get; set; }

        [Required]
        public string Token { get; set; } = null!;

        [Required, EmailAddress]
        public string Email { get; set; } = null!;

        public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

        public DateTime ExpiresAt { get; set; } = DateTime.UtcNow.AddHours(1);

        public bool IsUsed { get; set; } = false;
    }
}
