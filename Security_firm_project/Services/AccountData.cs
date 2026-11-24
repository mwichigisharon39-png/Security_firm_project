using System;
using System.Collections.Generic;

namespace Security_firm_project.Services
{
    public static class AccountData
    {
        public static Dictionary<string, (string Password, string Role, string AssignedProperty, string Region)> Users = new(StringComparer.OrdinalIgnoreCase)
        {
            { "admin@security.com", ("Admin@123", "Admin", "", "") },
            { "supervisor@security.com", ("Super@123", "Supervisor", "", "Nairobi North") },
            { "supervisor1@security.com", ("Super@123", "Supervisor", "", "Nairobi South") },
            { "supervisor2@security.com", ("Super@123", "Supervisor", "", "Mombasa") },
            { "supervisor3@security.com", ("Super@123", "Supervisor", "", "Kisumu") },
            { "guard@security.com", ("Guard@123", "Guard", "Nairobi Annex", "") },
            { "guard1@security.com", ("Guard@123", "Guard", "Nairobi Annex", "") },
            { "guard2@security.com", ("Guard@123", "Guard", "Nairobi Annex", "") },
            { "guard3@security.com", ("Guard@123", "Guard", "Street Plaza", "") },
            { "guard4@security.com", ("Guard@123", "Guard", "Street Plaza", "") },
            { "guard5@security.com", ("Guard@123", "Guard", "Street Plaza", "") },
            { "guard6@security.com", ("Guard@123", "Guard", "Nairobi Annex", "") },
            { "guard7@security.com", ("Guard@123", "Guard", "Nairobi Annex", "") },
            { "guard8@security.com", ("Guard@123", "Guard", "Street Plaza", "") },
            { "guard9@security.com", ("Guard@123", "Guard", "Street Plaza", "") },
            { "client@security.com", ("Client@123", "Client", "Nairobi Annex", "") },
            { "client1@security.com", ("Client@123", "Client", "Street Plaza", "") },
            { "client2@security.com", ("Client@123", "Client", "Nairobi Annex", "") },
            { "client3@security.com", ("Client@123", "Client", "Street Plaza", "") },
            { "client4@security.com", ("Client@123", "Client", "Nairobi Annex", "") },
            { "mwichigish@gmail.com", ("Admin@123", "SuperAdmin", "", "") },
            { "adminisaca@gmail.com", ("Admin@123", "Admin", "", "") },
            { "isacaadmin", ("Admin@123", "Admin", "", "") }
        };

        public class GuardCredential
        {
            public string Username { get; set; } = string.Empty;
            public string PhoneNumber { get; set; } = string.Empty;
            public string Email { get; set; } = string.Empty;
            public string AssignedProperty { get; set; } = string.Empty;
            public string Region { get; set; } = string.Empty;
        }

        public static Dictionary<string, GuardCredential> Guards = new(StringComparer.OrdinalIgnoreCase)
        {
            { "guard", new GuardCredential { Username = "guard", PhoneNumber = "0712345678", Email = "guard@security.com", AssignedProperty = "Nairobi Annex", Region = "Nairobi CBD" } },
            { "guard1", new GuardCredential { Username = "guard1", PhoneNumber = "0712345671", Email = "guard1@security.com", AssignedProperty = "Nairobi Annex", Region = "Nairobi CBD" } },
            { "guard2", new GuardCredential { Username = "guard2", PhoneNumber = "0712345672", Email = "guard2@security.com", AssignedProperty = "Nairobi Annex", Region = "Nairobi CBD" } },
            { "guard3", new GuardCredential { Username = "guard3", PhoneNumber = "0712345673", Email = "guard3@security.com", AssignedProperty = "Street Plaza", Region = "Ruaraka" } },
            { "guard4", new GuardCredential { Username = "guard4", PhoneNumber = "0712345674", Email = "guard4@security.com", AssignedProperty = "Street Plaza", Region = "Ruaraka" } },
            { "guard5", new GuardCredential { Username = "guard5", PhoneNumber = "0712345675", Email = "guard5@security.com", AssignedProperty = "Street Plaza", Region = "Ruaraka" } },
            { "guard6", new GuardCredential { Username = "guard6", PhoneNumber = "0712345676", Email = "guard6@security.com", AssignedProperty = "Nairobi Annex", Region = "Nairobi CBD" } },
            { "guard7", new GuardCredential { Username = "guard7", PhoneNumber = "0712345677", Email = "guard7@security.com", AssignedProperty = "Nairobi Annex", Region = "Nairobi CBD" } },
            { "guard8", new GuardCredential { Username = "guard8", PhoneNumber = "0712345678", Email = "guard8@security.com", AssignedProperty = "Street Plaza", Region = "Ruaraka" } },
            { "guard9", new GuardCredential { Username = "guard9", PhoneNumber = "0712345679", Email = "guard9@security.com", AssignedProperty = "Street Plaza", Region = "Ruaraka" } }
        };
    }
}
