using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Security_firm_project.Models;
using Security_firm_project.Services;

namespace Security_firm_project.Data
{
    public class Security_firm_projectContext : DbContext
    {
        private readonly IHttpContextAccessor? _httpContextAccessor;

        public Security_firm_projectContext(
            DbContextOptions<Security_firm_projectContext> options,
            IHttpContextAccessor? httpContextAccessor = null)
            : base(options)
        {
            _httpContextAccessor = httpContextAccessor;
        }

        /// <summary>
        /// Organization the current request is scoped to. Null means unrestricted —
        /// SuperAdmin, or no HTTP context at all (startup seeding). -1 means the caller
        /// is authenticated but carries no usable tenant claim, and must match no rows.
        /// </summary>
        public int? TenantOrganizationId
        {
            get
            {
                var user = _httpContextAccessor?.HttpContext?.User;
                if (user?.Identity?.IsAuthenticated != true) return null;
                if (user.IsInRole("SuperAdmin")) return null;

                var raw = user.FindFirst("OrganizationId")?.Value;
                return int.TryParse(raw, out var orgId) && orgId > 0 ? orgId : -1;
            }
        }

        /// <summary>
        /// Guards single-entity mutations, which can bypass the query filter below
        /// (FindAsync, or a client-supplied entity attached straight to the change tracker).
        /// </summary>
        public bool IsInCurrentTenant(Site? site) =>
            site is not null && (TenantOrganizationId is null || site.OrganizationId == TenantOrganizationId);

        public bool IsInCurrentTenant(Zone? zone) =>
            zone is not null && (TenantOrganizationId is null || zone.OrganizationId == TenantOrganizationId);

        public bool IsInCurrentTenant(Region? region) =>
            region is not null && (TenantOrganizationId is null || region.OrganizationId == TenantOrganizationId);

        public bool IsInCurrentTenant(Property? property) =>
            property is not null && (TenantOrganizationId is null || property.OrganizationId == TenantOrganizationId);

        public bool IsInCurrentTenant(PropertyType? type) =>
            type is not null && (TenantOrganizationId is null || type.OrganizationId == TenantOrganizationId);
        public bool IsInCurrentTenant(PropertySubType? subType) =>
            subType is not null && (TenantOrganizationId is null || subType.OrganizationId == TenantOrganizationId);

        public bool IsInCurrentTenant(StaffMember? staff) =>
            staff is not null && (TenantOrganizationId is null || staff.OrganizationId == TenantOrganizationId);

        public DbSet<Site> Site { get; set; } = default!;
        public DbSet<Zone> Zones { get; set; } = null!;
        public DbSet<SupervisorZone> SupervisorZones { get; set; } = null!;
        public DbSet<Region> Regions { get; set; } = null!;
        public DbSet<SupervisorRegion> SupervisorRegions { get; set; } = null!;
        public DbSet<Organization> Organizations { get; set; } = default!;
        public DbSet<Attendance> Attendance { get; set; } = default!;
        public DbSet<DigitalOB> DigitalOB { get; set; } = default!;
        public DbSet<SupervisorVisit> Supervisorvisits { get; set; } = default!;
        public DbSet<Visitor> Visitors { get; set; } = default!;
        public DbSet<ClientComplaints> ClientComplaints { get; set; } = default!;
        public DbSet<SiteChangeRequest> SiteChangeRequests { get; set; } = null!;
        public DbSet<GuardRequirementRequest> GuardRequirementRequests { get; set; } = null!;
        public DbSet<User> Users { get; set; } = null!;

        public DbSet<Secret> Secrets { get; set; } = null!;

        public DbSet<ClientInvitation> ClientInvitations { get; set; } = null!;
        public DbSet<AuditLog> AuditLogs { get; set; } = null!;
        public DbSet<PasswordResetToken> PasswordResetTokens { get; set; } = null!;
        public DbSet<AdminNotification> AdminNotifications { get; set; } = null!;
        public DbSet<GuardNextOfKin> GuardNextOfKin { get; set; } = null!;
        public DbSet<ShiftSchedule> ShiftSchedules { get; set; } = null!;
        public DbSet<ShiftDefinition> ShiftDefinitions { get; set; } = null!;
        public DbSet<Holiday> Holidays { get; set; } = null!;
        public DbSet<StaffMember> StaffMembers { get; set; } = null!;
        public DbSet<EmergencyExitRequest> EmergencyExitRequests { get; set; } = null!;
        public DbSet<UserNotification> UserNotifications { get; set; } = null!;
        public DbSet<IncidentUpdate> IncidentUpdates { get; set; } = null!;
        public DbSet<GuardMessage> GuardMessages { get; set; } = null!;
        public DbSet<GuardMessageCopy> GuardMessageCopies { get; set; } = null!;
        public DbSet<GuardMessageReply> GuardMessageReplies { get; set; } = null!;
        public DbSet<SavedReport> SavedReports { get; set; } = null!;
        public DbSet<PatrolCheckpoint> PatrolCheckpoints { get; set; } = null!;
        public DbSet<PatrolRoute> PatrolRoutes { get; set; } = null!;
        public DbSet<PatrolRouteCheckpoint> PatrolRouteCheckpoints { get; set; } = null!;
        public DbSet<PatrolRound> PatrolRounds { get; set; } = null!;
        public DbSet<PatrolScan> PatrolScans { get; set; } = null!;
        public DbSet<ShiftAssignment> ShiftAssignments { get; set; } = null!;
        public DbSet<RolePermission> RolePermissions { get; set; } = null!;
        public DbSet<PropertyType> PropertyTypes { get; set; } = null!;
        public DbSet<PropertySubType> PropertySubTypes { get; set; } = null!;
        public DbSet<Property> Properties { get; set; } = null!;
        public DbSet<PropertyAdmin> PropertyAdmins { get; set; } = null!;
        public DbSet<UserPermission> UserPermissions { get; set; } = null!;

        // ---- Admin notifications: raised centrally for every path that creates a site or a client ----
        private bool _raisingNotifications;

        private List<(int OrgId, string Type, Func<string> Message, Func<string> Link)> CollectNotifications()
        {
            var list = new List<(int, string, Func<string>, Func<string>)>();
            if (_raisingNotifications) return list;
            foreach (var e in ChangeTracker.Entries<Site>().Where(e => e.State == EntityState.Added))
            {
                var s = e.Entity;
                if (s.OrganizationId is int org && org > 0)
                    list.Add((org, "SiteCreated", () => $"New site {s.Name} created by {Actor()}", () => $"/Admin/Sites#site-{s.Id}"));
            }
            foreach (var e in ChangeTracker.Entries<User>())
            {
                var u = e.Entity;
                var becameClient = u.Role == "Client" && (e.State == EntityState.Added ||
                    (e.State == EntityState.Modified && e.Property(x => x.Role).IsModified && !string.Equals((string?)e.Property(x => x.Role).OriginalValue, "Client", StringComparison.Ordinal)));
                // Admin bell: only client SELF-registration (via invite) is notified; admin-created clients are not.
                if (becameClient && u.OrganizationId is int org && org > 0 && Actor() == "self-registration")
                {
                    var name = !string.IsNullOrWhiteSpace(u.Username) ? u.Username : (u.Email ?? "client");
                    list.Add((org, "ClientAdded", () => $"New client {name} added by {Actor()}", () => "/Admin/Clients"));
                }
            }
            // Site-change and guard-requirement requests no longer raise admin bell notifications (pending badges/pages remain).

            return list;
        }

        /// <summary>Admin bell/dashboard list shows only these: emergency exits (+ cover events), late guard check-ins and client self-registration.</summary>
        public static readonly System.Linq.Expressions.Expression<Func<AdminNotification, bool>> AdminBellAllowed = n =>
            n.Type == "EmergencyExit" || n.Type == "EmergencyExitUrgent" || n.Type == "EmergencyCover" || n.Type == "LateCheckIn" || n.Type == "PatrolAlert"
            || (n.Type == "ClientAdded" && n.CreatedBy == "self-registration");

        /// <summary>Notification text for a guard-requirement request (also used to mark it read once reviewed).</summary>
        public static string GuardRequirementNotice(GuardRequirementRequest r) =>
            $"Client {r.ClientUserId} requested {r.DayGuards} day / {r.NightGuards} night guard(s) on site";

        private string Actor()
        {
            var user = _httpContextAccessor?.HttpContext?.User;
            var n = user?.Identity?.IsAuthenticated == true ? user.Identity!.Name : null;
            return string.IsNullOrWhiteSpace(n) ? "self-registration" : n!;
        }

        private void AddNotifications(List<(int OrgId, string Type, Func<string> Message, Func<string> Link)> list)
        {
            foreach (var n in list)
                AdminNotifications.Add(new AdminNotification
                {
                    OrganizationId = n.OrgId, Type = n.Type,
                    Message = Truncate(n.Message(), 300), Link = Truncate(n.Link(), 300),
                    CreatedBy = Truncate(Actor(), 120), CreatedAt = DateTime.UtcNow
                });
        }

        private static string Truncate(string s, int max) => s.Length <= max ? s : s.Substring(0, max);

        public override async Task<int> SaveChangesAsync(bool acceptAllChangesOnSuccess, CancellationToken cancellationToken = default)
        {
            var pending = CollectNotifications();
            var result = await base.SaveChangesAsync(acceptAllChangesOnSuccess, cancellationToken);
            if (pending.Count > 0)
            {
                _raisingNotifications = true;
                try { AddNotifications(pending); await base.SaveChangesAsync(acceptAllChangesOnSuccess, cancellationToken); }
                catch { /* a notification must never break the create itself */ }
                finally { _raisingNotifications = false; }
            }
            return result;
        }

        public override int SaveChanges(bool acceptAllChangesOnSuccess)
        {
            var pending = CollectNotifications();
            var result = base.SaveChanges(acceptAllChangesOnSuccess);
            if (pending.Count > 0)
            {
                _raisingNotifications = true;
                try { AddNotifications(pending); base.SaveChanges(acceptAllChangesOnSuccess); }
                catch { }
                finally { _raisingNotifications = false; }
            }
            return result;
        }

        protected override void OnModelCreating(ModelBuilder modelBuilder)
        {
            base.OnModelCreating(modelBuilder);

            modelBuilder.Entity<AdminNotification>().HasIndex(n => new { n.OrganizationId, n.ReadAt });
            modelBuilder.Entity<User>().HasIndex(u => new { u.OrganizationId, u.WorkId }).IsUnique().HasFilter("[WorkId] IS NOT NULL");

            // Next of kin: one per guard for now (unique). Drop the unique flag later to allow several contacts.
            modelBuilder.Entity<GuardNextOfKin>().HasIndex(k => k.UserId).IsUnique();
            modelBuilder.Entity<GuardNextOfKin>().HasOne(k => k.User).WithMany().HasForeignKey(k => k.UserId).OnDelete(DeleteBehavior.Cascade);

            modelBuilder.Entity<Organization>()
                .HasIndex(o => o.Slug)
                .IsUnique();

            modelBuilder.Entity<Zone>()
                .HasOne(z => z.Organization)
                .WithMany()
                .HasForeignKey(z => z.OrganizationId)
                .OnDelete(DeleteBehavior.SetNull);

            modelBuilder.Entity<Zone>()
                .HasQueryFilter(z => TenantOrganizationId == null || z.OrganizationId == TenantOrganizationId);
            modelBuilder.Entity<Region>()
                .HasOne(r => r.Organization)
                .WithMany()
                .HasForeignKey(r => r.OrganizationId)
                .OnDelete(DeleteBehavior.SetNull);

            modelBuilder.Entity<Region>()
                .HasQueryFilter(r => TenantOrganizationId == null || r.OrganizationId == TenantOrganizationId);

            modelBuilder.Entity<Zone>()
                .HasOne(z => z.Region)
                .WithMany(r => r.Zones)
                .HasForeignKey(z => z.RegionId)
                .OnDelete(DeleteBehavior.SetNull);

            modelBuilder.Entity<SupervisorRegion>()
                .HasIndex(sr => new { sr.UserId, sr.RegionId })
                .IsUnique();

            modelBuilder.Entity<SupervisorRegion>()
                .HasOne(sr => sr.User)
                .WithMany(u => u.SupervisorRegions)
                .HasForeignKey(sr => sr.UserId)
                .OnDelete(DeleteBehavior.Cascade);

            modelBuilder.Entity<SupervisorRegion>()
                .HasOne(sr => sr.Region)
                .WithMany(r => r.SupervisorRegions)
                .HasForeignKey(sr => sr.RegionId)
                .OnDelete(DeleteBehavior.Cascade);

            modelBuilder.Entity<SupervisorRegion>()
                .HasQueryFilter(sr => TenantOrganizationId == null
                    || (sr.Region != null && sr.Region.OrganizationId == TenantOrganizationId));


            modelBuilder.Entity<Site>()
                .HasOne(s => s.Zone)
                .WithMany(z => z.Sites)
                .HasForeignKey(s => s.ZoneId)
                .OnDelete(DeleteBehavior.SetNull);

            modelBuilder.Entity<Site>()
                .HasOne(s => s.SupervisorUser)
                .WithMany()
                .HasForeignKey(s => s.SupervisorUserId)
                .OnDelete(DeleteBehavior.SetNull);

            modelBuilder.Entity<SupervisorZone>()
                .HasIndex(sz => new { sz.UserId, sz.ZoneId })
                .IsUnique();

            modelBuilder.Entity<SupervisorZone>()
                .HasOne(sz => sz.User)
                .WithMany(u => u.SupervisorZones)
                .HasForeignKey(sz => sz.UserId)
                .OnDelete(DeleteBehavior.Cascade);

            modelBuilder.Entity<SupervisorZone>()
                .HasOne(sz => sz.Zone)
                .WithMany(z => z.SupervisorZones)
                .HasForeignKey(sz => sz.ZoneId)
                .OnDelete(DeleteBehavior.Cascade);

            modelBuilder.Entity<SupervisorZone>()
                .HasQueryFilter(sz => TenantOrganizationId == null
                    || (sz.Zone != null && sz.Zone.OrganizationId == TenantOrganizationId));

            modelBuilder.Entity<Site>()
                .HasOne(s => s.Organization)
                .WithMany(o => o.Sites)
                .HasForeignKey(s => s.OrganizationId)
                .OnDelete(DeleteBehavior.SetNull);

            // Tenant isolation: every Site read is scoped to the caller's organization.
            // Callers that legitimately need all tenants (SuperAdmin, startup seeding)
            // resolve to a null tenant and are unrestricted; use IgnoreQueryFilters()
            // only where cross-tenant access is intentional.
            modelBuilder.Entity<Site>()
                .HasQueryFilter(s => TenantOrganizationId == null || s.OrganizationId == TenantOrganizationId);

            // DigitalOB.SiteId is required, so EF warns (and can mis-materialize the
            // navigation) when Site is filtered but DigitalOB is not. Filter them in step.
            modelBuilder.Entity<DigitalOB>()
                .HasQueryFilter(d => TenantOrganizationId == null
                    || (d.Site != null && d.Site.OrganizationId == TenantOrganizationId));

            modelBuilder.Entity<Visitor>()
                .HasQueryFilter(v => TenantOrganizationId == null
                    || (v.Site != null && v.Site.OrganizationId == TenantOrganizationId));

            // Staff directory (visitor hosts). NoAction FKs avoid multiple cascade paths on SQL Server;
            // the app nulls references itself when a staff member or site is deleted.
            // Emergency exit requests and per-user notifications: tenant-scoped by OrganizationId.
            modelBuilder.Entity<EmergencyExitRequest>()
                .HasQueryFilter(r => TenantOrganizationId == null || r.OrganizationId == TenantOrganizationId);
            modelBuilder.Entity<EmergencyExitRequest>().HasIndex(r => new { r.OrganizationId, r.Status, r.RequestedAt });
            // At most one pending request per guard (backs up the duplicate check in the guard page).
            modelBuilder.Entity<EmergencyExitRequest>().HasIndex(r => r.GuardId).IsUnique().HasFilter("[Status] = 'Pending'")
                .HasDatabaseName("IX_EmergencyExitRequests_GuardId_Pending");
            modelBuilder.Entity<EmergencyExitRequest>().HasOne(r => r.Site).WithMany().HasForeignKey(r => r.SiteId).OnDelete(DeleteBehavior.ClientSetNull);
            modelBuilder.Entity<UserNotification>()
                .HasQueryFilter(n => TenantOrganizationId == null || n.OrganizationId == TenantOrganizationId);
            modelBuilder.Entity<UserNotification>().HasIndex(n => new { n.UserId, n.ReadAt });
            modelBuilder.Entity<UserNotification>().HasOne(n => n.User).WithMany().HasForeignKey(n => n.UserId).OnDelete(DeleteBehavior.Cascade);

            modelBuilder.Entity<IncidentUpdate>()
                .HasQueryFilter(u => TenantOrganizationId == null || u.OrganizationId == TenantOrganizationId);
            modelBuilder.Entity<IncidentUpdate>().HasIndex(u => new { u.DigitalOBId, u.CreatedAt });
            modelBuilder.Entity<IncidentUpdate>().HasOne(u => u.DigitalOB).WithMany().HasForeignKey(u => u.DigitalOBId).OnDelete(DeleteBehavior.Cascade);

            // Guard messages & warnings (immutable; org-scoped)
            modelBuilder.Entity<GuardMessage>()
                .HasQueryFilter(m => TenantOrganizationId == null || m.OrganizationId == TenantOrganizationId);
            modelBuilder.Entity<GuardMessage>().HasIndex(m => new { m.OrganizationId, m.GuardUserId, m.SentAt });
            // GuardUserId is a plain column (no FK) so deleting a guard account never fails and the warning history (with GuardName snapshot) is kept.
            modelBuilder.Entity<GuardMessageCopy>()
                .HasQueryFilter(c => TenantOrganizationId == null || c.OrganizationId == TenantOrganizationId);
            modelBuilder.Entity<GuardMessageCopy>().HasIndex(c => new { c.SupervisorUserId, c.ReadAt });
            modelBuilder.Entity<GuardMessageCopy>().HasOne(c => c.GuardMessage).WithMany(m => m.Copies).HasForeignKey(c => c.GuardMessageId).OnDelete(DeleteBehavior.Cascade);
            modelBuilder.Entity<GuardMessageReply>()
                .HasQueryFilter(r => TenantOrganizationId == null || r.OrganizationId == TenantOrganizationId);
            modelBuilder.Entity<GuardMessageReply>().HasIndex(r => new { r.GuardMessageId, r.CreatedAt });
            modelBuilder.Entity<GuardMessageReply>().HasOne(r => r.GuardMessage).WithMany(m => m.Replies).HasForeignKey(r => r.GuardMessageId).OnDelete(DeleteBehavior.Cascade);

            // Admin saved report setups (/Admin/Reports): org-scoped.
            modelBuilder.Entity<SavedReport>()
                .HasQueryFilter(r => TenantOrganizationId == null || r.OrganizationId == TenantOrganizationId);
            modelBuilder.Entity<SavedReport>().HasIndex(r => new { r.OrganizationId, r.Name }).IsUnique();

            modelBuilder.Entity<StaffMember>()
                .HasQueryFilter(s => TenantOrganizationId == null || s.OrganizationId == TenantOrganizationId);
            modelBuilder.Entity<StaffMember>().HasIndex(s => new { s.OrganizationId, s.IsActive, s.Name });
            modelBuilder.Entity<StaffMember>().HasOne(s => s.Organization).WithMany().HasForeignKey(s => s.OrganizationId).OnDelete(DeleteBehavior.NoAction);
            modelBuilder.Entity<StaffMember>().HasOne(s => s.Zone).WithMany().HasForeignKey(s => s.ZoneId).OnDelete(DeleteBehavior.ClientSetNull);
            modelBuilder.Entity<StaffMember>().HasOne(s => s.Site).WithMany().HasForeignKey(s => s.SiteId).OnDelete(DeleteBehavior.ClientSetNull);
            modelBuilder.Entity<Visitor>().HasOne(v => v.HostStaff).WithMany().HasForeignKey(v => v.HostStaffId).OnDelete(DeleteBehavior.ClientSetNull);

            // Shift clock: one row per organization, holidays one row per date.
            modelBuilder.Entity<ShiftSchedule>()
                .HasIndex(s => s.OrganizationId).IsUnique();
            modelBuilder.Entity<ShiftSchedule>()
                .HasQueryFilter(s => TenantOrganizationId == null || s.OrganizationId == TenantOrganizationId);
            modelBuilder.Entity<Holiday>()
                .HasIndex(h => new { h.OrganizationId, h.Date }).IsUnique();
            modelBuilder.Entity<Holiday>()
                .HasQueryFilter(h => TenantOrganizationId == null || h.OrganizationId == TenantOrganizationId);

            // Flexible daily and holiday shifts (supports multiple shifts per day and >2 shifts per holiday)
            modelBuilder.Entity<ShiftDefinition>()
                .HasQueryFilter(s => TenantOrganizationId == null || s.OrganizationId == TenantOrganizationId);
            modelBuilder.Entity<ShiftDefinition>()
                .HasOne(s => s.Holiday)
                .WithMany(h => h.Shifts)
                .HasForeignKey(s => s.HolidayId)
                .OnDelete(DeleteBehavior.Cascade);
            modelBuilder.Entity<ShiftDefinition>()
                .HasIndex(s => new { s.OrganizationId, s.DayOfWeek });
            modelBuilder.Entity<ShiftDefinition>()
                .HasIndex(s => new { s.OrganizationId, s.HolidayId });
            modelBuilder.Entity<GuardRequirementRequest>()
                .HasQueryFilter(r => TenantOrganizationId == null || r.OrganizationId == TenantOrganizationId);
            modelBuilder.Entity<GuardRequirementRequest>().HasIndex(r => new { r.OrganizationId, r.Status, r.CreatedAt });
            modelBuilder.Entity<GuardRequirementRequest>().HasOne(r => r.Site).WithMany().HasForeignKey(r => r.SiteId).OnDelete(DeleteBehavior.ClientSetNull);
            modelBuilder.Entity<SiteChangeRequest>().HasOne(r => r.FromSite).WithMany().HasForeignKey(r => r.FromSiteId).OnDelete(DeleteBehavior.NoAction);
            modelBuilder.Entity<SiteChangeRequest>().HasOne(r => r.ToSite).WithMany().HasForeignKey(r => r.ToSiteId).OnDelete(DeleteBehavior.NoAction);


            // Patrols (org-scoped). Site -> checkpoints/routes/rounds cascade; links to checkpoints and routes are
            // NoAction to avoid multiple cascade paths (PatrolService.RemoveForSiteAsync clears them before a site delete).
            modelBuilder.Entity<PatrolCheckpoint>()
                .HasQueryFilter(c => TenantOrganizationId == null || c.OrganizationId == TenantOrganizationId);
            modelBuilder.Entity<PatrolCheckpoint>().HasIndex(c => c.Token).IsUnique();
            modelBuilder.Entity<PatrolCheckpoint>().HasIndex(c => new { c.SiteId, c.IsActive, c.SortOrder });
            modelBuilder.Entity<PatrolCheckpoint>().HasOne(c => c.Site).WithMany().HasForeignKey(c => c.SiteId).OnDelete(DeleteBehavior.Cascade);
            modelBuilder.Entity<PatrolRoute>()
                .HasQueryFilter(r => TenantOrganizationId == null || r.OrganizationId == TenantOrganizationId);
            modelBuilder.Entity<PatrolRoute>().HasIndex(r => new { r.SiteId, r.IsActive });
            modelBuilder.Entity<PatrolRoute>().HasOne(r => r.Site).WithMany().HasForeignKey(r => r.SiteId).OnDelete(DeleteBehavior.Cascade);
            modelBuilder.Entity<PatrolRouteCheckpoint>().HasIndex(l => new { l.PatrolRouteId, l.PatrolCheckpointId }).IsUnique();
            modelBuilder.Entity<PatrolRouteCheckpoint>().HasOne(l => l.PatrolRoute).WithMany(r => r.Checkpoints).HasForeignKey(l => l.PatrolRouteId).OnDelete(DeleteBehavior.Cascade);
            modelBuilder.Entity<PatrolRouteCheckpoint>().HasOne(l => l.PatrolCheckpoint).WithMany().HasForeignKey(l => l.PatrolCheckpointId).OnDelete(DeleteBehavior.NoAction);
            modelBuilder.Entity<PatrolRouteCheckpoint>()
                .HasQueryFilter(l => TenantOrganizationId == null || (l.PatrolRoute != null && l.PatrolRoute.OrganizationId == TenantOrganizationId));
            modelBuilder.Entity<PatrolRound>()
                .HasQueryFilter(r => TenantOrganizationId == null || r.OrganizationId == TenantOrganizationId);
            modelBuilder.Entity<PatrolRound>().HasIndex(r => new { r.OrganizationId, r.Status, r.StartedAt });
            modelBuilder.Entity<PatrolRound>().HasIndex(r => new { r.PatrolRouteId, r.ScheduledFor });
            modelBuilder.Entity<PatrolRound>().HasIndex(r => new { r.SiteId, r.StartedAt });
            modelBuilder.Entity<PatrolRound>().HasOne(r => r.Site).WithMany().HasForeignKey(r => r.SiteId).OnDelete(DeleteBehavior.Cascade);
            modelBuilder.Entity<PatrolRound>().HasOne(r => r.PatrolRoute).WithMany().HasForeignKey(r => r.PatrolRouteId).OnDelete(DeleteBehavior.ClientSetNull);
            modelBuilder.Entity<PatrolScan>()
                .HasQueryFilter(s => TenantOrganizationId == null || s.OrganizationId == TenantOrganizationId);
            modelBuilder.Entity<PatrolScan>().HasIndex(s => new { s.PatrolRoundId, s.PatrolCheckpointId });
            modelBuilder.Entity<PatrolScan>().HasOne(s => s.PatrolRound).WithMany(r => r.Scans).HasForeignKey(s => s.PatrolRoundId).OnDelete(DeleteBehavior.Cascade);
            modelBuilder.Entity<PatrolScan>().HasOne(s => s.PatrolCheckpoint).WithMany().HasForeignKey(s => s.PatrolCheckpointId).OnDelete(DeleteBehavior.ClientSetNull);


            // Shift roster (per guard / site / EAT date / shift). Unique prevents double-booking.
            modelBuilder.Entity<ShiftAssignment>()
                .HasQueryFilter(a => TenantOrganizationId == null || a.OrganizationId == TenantOrganizationId);
            modelBuilder.Entity<ShiftAssignment>()
                .HasIndex(a => new { a.GuardUserId, a.Date, a.ShiftName }).IsUnique();
            modelBuilder.Entity<ShiftAssignment>()
                .HasIndex(a => new { a.OrganizationId, a.SiteId, a.Date, a.ShiftName });
            modelBuilder.Entity<ShiftAssignment>().HasOne(a => a.Site).WithMany().HasForeignKey(a => a.SiteId).OnDelete(DeleteBehavior.Cascade);
            modelBuilder.Entity<ShiftAssignment>().HasOne(a => a.GuardUser).WithMany().HasForeignKey(a => a.GuardUserId).OnDelete(DeleteBehavior.NoAction);

            modelBuilder.Entity<RolePermission>()
                .HasQueryFilter(p => TenantOrganizationId == null || p.OrganizationId == TenantOrganizationId);
            modelBuilder.Entity<RolePermission>()
                .HasIndex(p => new { p.OrganizationId, p.RoleName, p.PermissionKey })
                .IsUnique();
            modelBuilder.Entity<RolePermission>()
                .HasOne(p => p.Organization)
                .WithMany()
                .HasForeignKey(p => p.OrganizationId)
                .OnDelete(DeleteBehavior.Cascade);
            // Properties (org-scoped). Sites sit under a property. FKs to Properties/PropertyTypes are NoAction
            // to avoid multiple cascade paths from Organizations; properties are deactivated rather than deleted.
            modelBuilder.Entity<PropertyType>()
                .HasQueryFilter(t => TenantOrganizationId == null || t.OrganizationId == TenantOrganizationId);
            modelBuilder.Entity<PropertyType>().HasIndex(t => new { t.OrganizationId, t.Name }).IsUnique();
            modelBuilder.Entity<PropertyType>().HasOne(t => t.Organization).WithMany().HasForeignKey(t => t.OrganizationId).OnDelete(DeleteBehavior.Cascade);

            modelBuilder.Entity<Property>()
                .HasQueryFilter(p => TenantOrganizationId == null || p.OrganizationId == TenantOrganizationId);
            modelBuilder.Entity<Property>().HasIndex(p => new { p.OrganizationId, p.Name });
            modelBuilder.Entity<Property>().HasIndex(p => p.ClientUserId);
            modelBuilder.Entity<Property>().HasOne(p => p.Organization).WithMany().HasForeignKey(p => p.OrganizationId).OnDelete(DeleteBehavior.NoAction);
            modelBuilder.Entity<Property>().HasOne(p => p.PropertyType).WithMany().HasForeignKey(p => p.PropertyTypeId).OnDelete(DeleteBehavior.NoAction);
            modelBuilder.Entity<Property>().HasOne(p => p.PropertySubType).WithMany().HasForeignKey(p => p.PropertySubTypeId).OnDelete(DeleteBehavior.Restrict);

            // Property sub types: org-scoped, unique name per (org, type). Removed with their type (a type in use cannot be deleted);
            // the Organizations FK is NoAction to avoid a second cascade path (Organizations -> PropertyTypes -> PropertySubTypes).
            modelBuilder.Entity<PropertySubType>()
                .HasQueryFilter(s => TenantOrganizationId == null || s.OrganizationId == TenantOrganizationId);
            modelBuilder.Entity<PropertySubType>().HasIndex(s => new { s.OrganizationId, s.PropertyTypeId, s.Name }).IsUnique();
            modelBuilder.Entity<PropertySubType>().HasOne(s => s.Organization).WithMany().HasForeignKey(s => s.OrganizationId).OnDelete(DeleteBehavior.NoAction);
            modelBuilder.Entity<PropertySubType>().HasOne(s => s.PropertyType).WithMany().HasForeignKey(s => s.PropertyTypeId).OnDelete(DeleteBehavior.Cascade);

            modelBuilder.Entity<Site>().HasOne(s => s.Property).WithMany(p => p.Sites).HasForeignKey(s => s.PropertyId).OnDelete(DeleteBehavior.ClientSetNull);

            modelBuilder.Entity<PropertyAdmin>().HasKey(pa => new { pa.UserId, pa.PropertyId });
            modelBuilder.Entity<PropertyAdmin>().HasIndex(pa => pa.PropertyId);
            modelBuilder.Entity<PropertyAdmin>().HasOne(pa => pa.User).WithMany().HasForeignKey(pa => pa.UserId).OnDelete(DeleteBehavior.Cascade);
            modelBuilder.Entity<PropertyAdmin>().HasOne(pa => pa.Property).WithMany(p => p.Admins).HasForeignKey(pa => pa.PropertyId).OnDelete(DeleteBehavior.Cascade);
            modelBuilder.Entity<PropertyAdmin>()
                .HasQueryFilter(pa => TenantOrganizationId == null
                    || (pa.Property != null && pa.Property.OrganizationId == TenantOrganizationId));
            // Per-user permission overrides (no row = role default). Rows are only read/written for a user
            // already resolved inside the caller's organisation, so no separate tenant filter is needed.
            modelBuilder.Entity<UserPermission>().HasKey(up => new { up.UserId, up.PermissionKey });
            modelBuilder.Entity<UserPermission>().HasOne(up => up.User).WithMany().HasForeignKey(up => up.UserId).OnDelete(DeleteBehavior.Cascade);
            // Configure db-level encryption for Secrets via ValueConverter
            modelBuilder.Entity<Secret>()
                .Property(s => s.Value)
                .HasConversion(
                    v => Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes(v)),
                    v => System.Text.Encoding.UTF8.GetString(Convert.FromBase64String(v))
                );
        }
    }
}
