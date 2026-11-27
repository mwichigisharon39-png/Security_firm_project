using System.ComponentModel.DataAnnotations;
using System.Security.Cryptography;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Security_firm_project.Controllers;
using Security_firm_project.Data;
using Security_firm_project.Models;

namespace Security_firm_project.Services
{
    /// <summary>Data the shared supervisor edit form needs (phone, email, next of kin, properties in charge).</summary>
    public class SupervisorEditVm
    {
        public User User { get; set; } = null!;
        public string? Phone { get; set; }
        public string? Email { get; set; }
        public NextOfKinInput Nok { get; set; } = new();
        /// <summary>Saved national ID, masked. The full ID is never written into the page.</summary>
        public string? NokIdMasked { get; set; }
        public bool HasKin { get; set; }
        public List<string> Errors { get; set; } = new();
        public List<(Property Property, bool Main)> InCharge { get; set; } = new();
        /// <summary>Form targets, so the same partial serves Ops and Admin.</summary>
        public string EditUrl { get; set; } = "";
        public string ResetUrl { get; set; } = "";
        public string RemoveUrl { get; set; } = "";
        public string ReturnUrl { get; set; } = "";
        public string DisplayName => !string.IsNullOrWhiteSpace(User.Username) ? User.Username! : (User.Email ?? "Supervisor " + RefLabels.NoName);
    }

    /// <summary>Options for the shared allocate and edit modals.</summary>
    public class SupervisorModalsVm
    {
        public string AllocateUrl { get; set; } = "";
        public string ReturnUrl { get; set; } = "";
        public List<(int Id, string Name)> Properties { get; set; } = new();
    }

    /// <summary>
    /// Supervisor-to-property allocation and account details, shared by the Ops and Admin portals. Nothing here saves:
    /// callers SaveChanges once. Links live in PropertySupervisors; all supervisors linked to a property are
    /// equal (no main/covering split; the IsMain column is no longer used). Properties.SupervisorUserId and Users.AssignedPropertyId are mirrors kept for one release.
    /// </summary>
    public static class SupervisorManagement
    {
        public const string NotifType = "SupervisorAssignment";
        public const string DashboardLink = "/Supervisor/Dashboard";
        private static readonly PasswordHasher<User> Hasher = new();

        public record Result(bool Ok, string Message);

        private static string Who(User u) => !string.IsNullOrWhiteSpace(u.Username) ? u.Username! : (u.Email ?? RefLabels.NoName);

        /// <summary>
        /// Properties this supervisor is directly in charge of, by name: any PropertySupervisors link or Properties.SupervisorUserId (all equal). Zone/region cover is separate. Pass the links of the organisation's properties (see <see cref="LinksAsync"/>).
        /// </summary>
        public static List<(Property Property, bool Main)> InCharge(User sup, IEnumerable<Property> orgProperties, IEnumerable<PropertySupervisor>? links = null)
        {
            // No main/covering split: every supervisor linked to a property is equal. The bool is kept for callers and is always false.
            var mine = (links ?? Enumerable.Empty<PropertySupervisor>()).Where(l => l.SupervisorUserId == sup.Id)
                .Select(l => l.PropertyId).ToHashSet();
            var list = new List<(Property, bool)>();
            foreach (var p in orgProperties.OrderBy(p => p.Name))
                if (p.SupervisorUserId == sup.Id || mine.Contains(p.Id)) list.Add((p, false));
            return list;
        }

        /// <summary>PropertySupervisors rows of an organisation's properties (read-only, for building lists).</summary>
        public static Task<List<PropertySupervisor>> LinksAsync(Security_firm_projectContext db, int orgId) =>
            db.PropertySupervisors.IgnoreQueryFilters().AsNoTracking().Where(l => l.Property.OrganizationId == orgId).ToListAsync();

        /// <summary>Tracked rows for one property (database rows plus rows added in this unit of work, minus rows being deleted).</summary>
        private static List<PropertySupervisor> RowsOfProperty(Security_firm_projectContext db, int propertyId)
        {
            var rows = db.PropertySupervisors.IgnoreQueryFilters().Where(x => x.PropertyId == propertyId).ToList();
            foreach (var l in db.PropertySupervisors.Local.Where(x => x.PropertyId == propertyId)) if (!rows.Contains(l)) rows.Add(l);
            return rows.Where(x => db.Entry(x).State != EntityState.Deleted).ToList();
        }

        private static List<PropertySupervisor> RowsOfSupervisor(Security_firm_projectContext db, int supervisorId)
        {
            var rows = db.PropertySupervisors.IgnoreQueryFilters().Where(x => x.SupervisorUserId == supervisorId).ToList();
            foreach (var l in db.PropertySupervisors.Local.Where(x => x.SupervisorUserId == supervisorId)) if (!rows.Contains(l)) rows.Add(l);
            return rows.Where(x => db.Entry(x).State != EntityState.Deleted).ToList();
        }

        /// <summary>
        /// Keeps the Users.AssignedPropertyId mirror (kept for one release): the supervisor's first covering property (lowest id); with no covering link
        /// the existing value is kept only while the supervisor is still MAIN there (the provisioning wizard sets it that way), otherwise it is cleared.
        /// </summary>
        public static void SyncAssignedMirror(Security_firm_projectContext db, User sup)
        {
            var rows = RowsOfSupervisor(db, sup.Id);
            // All supervisor links are equal: keep the current mirror while it is still linked, else the lowest linked property.
            int? target = sup.AssignedPropertyId is int cur && rows.Any(r => r.PropertyId == cur)
                ? cur
                : rows.OrderBy(r => r.PropertyId).Select(r => (int?)r.PropertyId).FirstOrDefault();
            if (sup.AssignedPropertyId == target) return;
            if (target == null) { PropertyAllocation.Set(sup, null); return; }
            var prop = db.Properties.IgnoreQueryFilters().FirstOrDefault(x => x.Id == target.Value);
            PropertyAllocation.Set(sup, prop);
        }
        private static void Record(Security_firm_projectContext db, User sup, Property property, string actor, string action, string detail, string message)
        {
            db.AuditLogs.Add(new AuditLog
            {
                Actor = EmergencyExitService.Trunc(actor, 256), Category = "Administration", Action = action, Detail = detail,
                Status = "Success", Timestamp = DateTime.UtcNow, OrganizationId = sup.OrganizationId, PropertyId = property.Id
            });
            db.UserNotifications.Add(new UserNotification
            {
                OrganizationId = sup.OrganizationId ?? 0, UserId = sup.Id, Type = NotifType,
                Message = EmergencyExitService.Trunc(message, 300), Link = DashboardLink
            });
        }

        /// <summary>
        /// Allocates the supervisor to a property as one of its (equal) supervisors; nobody is replaced.
        /// A supervisor may be linked to any number of properties (PropertySupervisors). Properties.SupervisorUserId and
        /// Users.AssignedPropertyId (first covering) are kept in step as mirrors.
        /// </summary>
        public static Task<Result> AllocateAsync(Security_firm_projectContext db, User sup, Property property, string actor)
        {
            if (!string.Equals(sup.Role, "Supervisor", StringComparison.OrdinalIgnoreCase)) return Task.FromResult(new Result(false, $"{Who(sup)} is not a supervisor."));
            if (property.OrganizationId <= 0 || sup.OrganizationId != property.OrganizationId) return Task.FromResult(new Result(false, $"{property.Name}: not in this supervisor's organisation."));
            // No main supervisor: every supervisor linked to a property is equal. Allocating only adds this supervisor's link; nobody else is
            // displaced. Properties.SupervisorUserId is a legacy mirror filled only when it is empty.
            var rows = RowsOfProperty(db, property.Id);
            var mine = rows.FirstOrDefault(r => r.SupervisorUserId == sup.Id);
            if (property.SupervisorUserId == null)
            {
                var trackedMirror = db.Properties.IgnoreQueryFilters().Where(p => p.Id == property.Id).Select(p => p.SupervisorUserId).FirstOrDefault();
                property.SupervisorUserId = trackedMirror ?? sup.Id;
            }
            if (mine != null)
            {
                SyncAssignedMirror(db, sup);
                return Task.FromResult(new Result(true, $"{property.Name}: already a supervisor there."));
            }
            db.PropertySupervisors.Add(new PropertySupervisor { PropertyId = property.Id, SupervisorUserId = sup.Id, IsMain = false });
            SyncAssignedMirror(db, sup);
            Record(db, sup, property, actor, "Supervisor allocated", $"{Who(sup)} is now a supervisor of {property.Name}",
                $"You are now a supervisor at {property.Name} ({actor}).");
            return Task.FromResult(new Result(true, $"{property.Name}: now a supervisor there."));
        }

        /// <summary>Removes the supervisor's main and/or covering link to the property. Zone or region cover is not touched.</summary>
        public static Result Remove(Security_firm_projectContext db, User sup, Property property, string actor)
        {
            if (sup.OrganizationId != property.OrganizationId) return new(false, $"{property.Name}: not in this supervisor's organisation.");
            var was = new List<string>();
            var rows = RowsOfProperty(db, property.Id);
            var mine = rows.FirstOrDefault(r => r.SupervisorUserId == sup.Id);
            if (mine != null) db.PropertySupervisors.Remove(mine);
            if (mine != null || property.SupervisorUserId == sup.Id) was.Add("supervisor");
            if (property.SupervisorUserId == sup.Id)
                // Legacy mirror: hand it to another supervisor still linked there (all are equal), or clear it.
                property.SupervisorUserId = rows.Where(r => r.SupervisorUserId != sup.Id).OrderBy(r => r.Id).Select(r => (int?)r.SupervisorUserId).FirstOrDefault();
            if (was.Count == 0) return new(false, $"{Who(sup)} is not directly in charge of {property.Name} (zone or region cover is managed on the zone or region).");
            SyncAssignedMirror(db, sup);
            Record(db, sup, property, actor, "Supervisor removed from property", $"{Who(sup)} removed as {string.Join(" and ", was)} of {property.Name}",
                $"You are no longer {string.Join(" and ", was)} at {property.Name} ({actor}).");
            return new(true, $"{property.Name}: removed ({string.Join(" and ", was)}).");
        }
        // ---------------------------------------------------------------- account details
        private static void MoveCacheKey(string? oldKey, string? newKey)
        {
            if (string.IsNullOrEmpty(oldKey) || string.IsNullOrEmpty(newKey) || string.Equals(oldKey, newKey, StringComparison.OrdinalIgnoreCase)) return;
            if (AccountController.Users.TryGetValue(oldKey, out var v)) { AccountController.Users.Remove(oldKey); AccountController.Users[newKey] = v; }
            if (AccountController.UserOrganizations.TryGetValue(oldKey, out var o)) { AccountController.UserOrganizations.Remove(oldKey); AccountController.UserOrganizations[newKey] = o; }
        }

        /// <summary>Validates and applies phone (PhoneNumbers.ValidateAsync: format + unique) and email (required, unique). Returns errors, or the names of fields changed.</summary>
        public static async Task<(List<string> Errors, List<string> Changed)> UpdateContactAsync(Security_firm_projectContext db, User sup, string? phone, string? email)
        {
            var errors = new List<string>();
            var changed = new List<string>();

            // One shared phone rule (format + no duplicates across all users), same as every other create/edit path.
            var (newPhone, phoneError) = await PhoneNumbers.ValidateAsync(db, phone, sup.Id);
            if (phoneError != null) errors.Add(phoneError);

            var mail = (email ?? "").Trim().ToLowerInvariant();
            if (mail.Length == 0) errors.Add("Email is required (it is the supervisor's sign-in).");
            else if (mail.Length > 150 || !new EmailAddressAttribute().IsValid(mail)) errors.Add("Enter a valid email address.");
            else if (!string.Equals(mail, sup.Email ?? "", StringComparison.OrdinalIgnoreCase)
                     && await db.Users.IgnoreQueryFilters().AnyAsync(u => u.Id != sup.Id && u.Email != null && u.Email.ToLower() == mail))
                errors.Add("Another user already has this email.");

            if (errors.Count > 0) return (errors, changed);

            if (!string.Equals(sup.PhoneNumber ?? "", newPhone ?? "", StringComparison.Ordinal)) { sup.PhoneNumber = newPhone; changed.Add("phone"); }
            if (!string.Equals(sup.Email ?? "", mail, StringComparison.Ordinal))
            {
                var old = sup.Email;
                sup.Email = mail;
                MoveCacheKey(old, mail);
                changed.Add("email");
            }
            return (errors, changed);
        }

        /// <summary>Saves, updates or removes the supervisor's next of kin (an empty form removes it). Values are never written to the audit log.</summary>
        public static async Task<(List<string> Errors, string? Summary)> SaveNextOfKinAsync(Security_firm_projectContext db, User sup, NextOfKinInput nok, string actor)
        {
            nok ??= new NextOfKinInput();
            var kin = await db.GuardNextOfKin.FirstOrDefaultAsync(k => k.UserId == sup.Id);
            var wantsRemove = nok.IsEmpty;
            var errors = nok.Validate();
            if (errors.Count > 0) return (errors, null);
            if (nok.NationalIdNumber == null && !nok.ClearNationalId && kin != null) nok.NationalIdNumber = kin.NationalIdNumber; // blank = keep
            if (wantsRemove)
            {
                if (kin == null) return (errors, null);
                db.GuardNextOfKin.Remove(kin);
                Audit(db, sup, actor, "Supervisor Next of Kin Removed", $"Next of kin removed for supervisor {Who(sup)}", "Warning");
                return (errors, "next of kin removed");
            }
            var isNew = kin == null;
            kin ??= new GuardNextOfKin { UserId = sup.Id, CreatedAt = DateTime.UtcNow };
            var changed = nok.ApplyTo(kin);
            if (isNew) db.GuardNextOfKin.Add(kin);
            if (isNew || changed.Count > 0)
            {
                kin.UpdatedAt = DateTime.UtcNow; kin.UpdatedBy = EmergencyExitService.Trunc(actor, 256);
                Audit(db, sup, actor, isNew ? "Supervisor Next of Kin Added" : "Supervisor Next of Kin Updated",
                    $"Next of kin {(isNew ? "added" : "updated (" + string.Join(", ", changed) + ")")} for supervisor {Who(sup)}");
                return (errors, isNew ? "next of kin added" : "next of kin updated");
            }
            return (errors, null);
        }

        public static void Audit(Security_firm_projectContext db, User sup, string actor, string action, string detail, string status = "Success") =>
            db.AuditLogs.Add(new AuditLog
            {
                Actor = EmergencyExitService.Trunc(actor, 256), Category = "Administration", Action = action, Detail = detail,
                Status = status, Timestamp = DateTime.UtcNow, OrganizationId = sup.OrganizationId
            });

        /// <summary>Sets a new random temporary password (hashed) and forces a change at next sign-in. Returns the plain value to show once; never log it.</summary>
        public static string ResetPassword(User sup)
        {
            const string letters = "abcdefghjkmnpqrstuvwxyzABCDEFGHJKLMNPQRSTUVWXYZ";
            const string digits = "23456789";
            var all = letters + digits;
            string pw;
            do
            {
                var chars = new char[12];
                for (var i = 0; i < chars.Length; i++) chars[i] = all[RandomNumberGenerator.GetInt32(all.Length)];
                chars[RandomNumberGenerator.GetInt32(chars.Length)] = letters[RandomNumberGenerator.GetInt32(letters.Length)];
                var d = RandomNumberGenerator.GetInt32(chars.Length);
                chars[d] = digits[RandomNumberGenerator.GetInt32(digits.Length)];
                pw = new string(chars);
            } while (PasswordPolicy.Validate(pw) != null || PasswordPolicy.IsSharedDefault(pw)
                     || !pw.Any(char.IsLetter) || !pw.Any(char.IsDigit));
            sup.PasswordHash = Hasher.HashPassword(sup, pw);
            sup.MustChangePassword = true;
            return pw;
        }

        /// <summary>Builds the shared edit-form model for one supervisor.</summary>
        public static async Task<SupervisorEditVm> BuildEditVmAsync(Security_firm_projectContext db, User sup, int orgId)
        {
            var kin = await db.GuardNextOfKin.AsNoTracking().FirstOrDefaultAsync(k => k.UserId == sup.Id);
            var props = await db.Properties.AsNoTracking().Where(p => p.OrganizationId == orgId).ToListAsync();
            var nok = NextOfKinInput.From(kin);
            nok.NationalIdNumber = null; // never prefill the full ID
            return new SupervisorEditVm
            {
                User = sup, Phone = sup.PhoneNumber, Email = sup.Email, Nok = nok,
                NokIdMasked = IdMasking.Mask(kin?.NationalIdNumber), HasKin = kin != null,
                InCharge = InCharge(sup, props, await LinksAsync(db, orgId))
            };
        }
    }
}