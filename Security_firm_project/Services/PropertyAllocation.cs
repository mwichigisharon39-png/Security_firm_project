using Microsoft.EntityFrameworkCore;
using Security_firm_project.Controllers;
using Security_firm_project.Data;
using Security_firm_project.Models;

namespace Security_firm_project.Services
{
    /// <summary>
    /// Allocation of a user (guard) to a property. The real link is User.AssignedPropertyId (FK); User.AssignedProperty is a display mirror
    /// that is always written together with it. Nothing here saves: callers SaveChanges once after one or many allocations.
    /// </summary>
    public static class PropertyAllocation
    {
        /// <summary>Guards allocated (by id) to any of these properties.</summary>
        public static IQueryable<User> AllocatedTo(IQueryable<User> users, IEnumerable<int> propertyIds)
        {
            var ids = propertyIds.ToList();
            return users.Where(u => u.AssignedPropertyId != null && ids.Contains(u.AssignedPropertyId.Value));
        }

        /// <summary>Sets/clears both the id and the mirror text on a user (no audit, no notification, no save). Use for create flows.</summary>
        public static void Set(User u, Property? p)
        {
            u.AssignedPropertyId = p?.Id;
            u.AssignedProperty = p?.Name;
            RefreshCache(u);
        }

        /// <summary>Keeps the legacy in-memory credential dictionary (keyed by username and email) in step with the database.</summary>
        public static void RefreshCache(User u)
        {
            foreach (var key in new[] { u.Username?.Trim().ToLower(), u.Email?.Trim().ToLower() })
            {
                if (!string.IsNullOrEmpty(key) && AccountController.Users.TryGetValue(key, out var existing))
                    AccountController.Users[key] = (existing.Password, existing.Role, u.AssignedProperty ?? string.Empty, existing.Region);
            }
        }

        /// <summary>
        /// Allocates <paramref name="user"/> to <paramref name="property"/> (null = remove the allocation): writes id + mirror, queues the guard
        /// notification (PropertyAssignment) and an audit row, refreshes the cache. The org of the property must equal the user's org.
        /// Returns false (and changes nothing) for a cross-org attempt or when nothing changes.
        /// </summary>
        public static bool Apply(Security_firm_projectContext db, User user, Property? property, string actor)
        {
            if (property != null && (property.OrganizationId <= 0 || user.OrganizationId != property.OrganizationId)) return false;
            if (user.AssignedPropertyId == property?.Id && (property == null ? user.AssignedPropertyId == null : string.Equals(user.AssignedProperty, property.Name, StringComparison.Ordinal)))
                return false;
            var before = user.AssignedProperty;
            var changedLink = user.AssignedPropertyId != property?.Id;
            Set(user, property);
            if (changedLink)
            {
                if (property != null)
                    GuardNotifications.Add(db, user, GuardNotifications.PropertyAssignment,
                        $"You have been assigned to property {property.Name} by {actor}.", "/Guard/Dashboard");
                else
                    GuardNotifications.Add(db, user, GuardNotifications.PropertyAssignment,
                        $"You are no longer allocated to a property ({(string.IsNullOrWhiteSpace(before) ? "previous property" : before)}) - {actor}.", "/Guard/Dashboard");
                var who = !string.IsNullOrWhiteSpace(user.Username) ? user.Username : user.Email;
                db.AuditLogs.Add(new AuditLog
                {
                    Actor = EmergencyExitService.Trunc(actor, 256), Category = "Administration",
                    Action = property != null ? "Guard allocated" : "Guard allocation removed",
                    Detail = property != null ? $"User {who} assigned to {property.Name}" : $"User {who} removed from {before ?? "property"}",
                    Status = "Success", Timestamp = DateTime.UtcNow,
                    OrganizationId = user.OrganizationId, PropertyId = property?.Id
                });
            }
            return true;
        }

        /// <summary>Display name of the allocated property, or null when unallocated (a stale mirror text without an id counts as unallocated).</summary>
        public static string? HomeName(User u) =>
            u.AssignedPropertyId != null && !string.IsNullOrWhiteSpace(u.AssignedProperty) ? u.AssignedProperty.Trim() : null;

        /// <summary>Property a user is allocated to, resolved by id (same-org properties only).</summary>
        public static Task<Property?> PropertyOfAsync(Security_firm_projectContext db, User u) =>
            u.AssignedPropertyId is int id
                ? db.Properties.FirstOrDefaultAsync(p => p.Id == id && p.OrganizationId == u.OrganizationId)
                : Task.FromResult<Property?>(null);
    }
}