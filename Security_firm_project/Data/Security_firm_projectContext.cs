using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Security_firm_project.Models;
using Security_firm_project.Services;

namespace Security_firm_project.Data
{
    public class Security_firm_projectContext : DbContext
    {
        private readonly IHttpContextAccessor? _httpContextAccessor;
        private readonly IWebPushSender? _push;

        public Security_firm_projectContext(
            DbContextOptions<Security_firm_projectContext> options,
            IHttpContextAccessor? httpContextAccessor = null,
            IWebPushSender? push = null)
            : base(options)
        {
            _httpContextAccessor = httpContextAccessor;
            _push = push;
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

        public DbSet<Zone> Zones { get; set; } = null!;
        public DbSet<SupervisorZone> SupervisorZones { get; set; } = null!;
        public DbSet<PropertySupervisor> PropertySupervisors { get; set; } = null!;
        public DbSet<Region> Regions { get; set; } = null!;
        public DbSet<SupervisorRegion> SupervisorRegions { get; set; } = null!;
        public DbSet<Organization> Organizations { get; set; } = default!;
        public DbSet<Attendance> Attendance { get; set; } = default!;
        public DbSet<DigitalOB> DigitalOB { get; set; } = default!;
        public DbSet<SupervisorVisit> Supervisorvisits { get; set; } = default!;
        public DbSet<Visitor> Visitors { get; set; } = default!;
        public DbSet<ClientComplaints> ClientComplaints { get; set; } = default!;
        public DbSet<PropertyChangeRequest> PropertyChangeRequests { get; set; } = null!;
        public DbSet<GuardRequirementRequest> GuardRequirementRequests { get; set; } = null!;
        public DbSet<PropertyShiftRequirement> PropertyShiftRequirements { get; set; } = null!;
        public DbSet<GuardShiftRequest> GuardShiftRequests { get; set; } = null!;
        public DbSet<GuardShiftRequestGuard> GuardShiftRequestGuards { get; set; } = null!;
        public DbSet<User> Users { get; set; } = null!;

        public DbSet<Secret> Secrets { get; set; } = null!;

        public DbSet<ClientInvitation> ClientInvitations { get; set; } = null!;
        public DbSet<AuditLog> AuditLogs { get; set; } = null!;
        public DbSet<PasswordResetToken> PasswordResetTokens { get; set; } = null!;
        public DbSet<AdminNotification> AdminNotifications { get; set; } = null!;
        public DbSet<GuardNextOfKin> GuardNextOfKin { get; set; } = null!;
        public DbSet<ClientContact> ClientContacts { get; set; } = null!;
        public DbSet<ShiftSchedule> ShiftSchedules { get; set; } = null!;
        public DbSet<ShiftDefinition> ShiftDefinitions { get; set; } = null!;
        public DbSet<Holiday> Holidays { get; set; } = null!;
        public DbSet<StaffMember> StaffMembers { get; set; } = null!;
        public DbSet<EmergencyExitRequest> EmergencyExitRequests { get; set; } = null!;
        public DbSet<UserNotification> UserNotifications { get; set; } = null!;
        public DbSet<PushSubscription> PushSubscriptions { get; set; } = null!;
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
        public DbSet<PhotoDeletionLog> PhotoDeletionLogs { get; set; } = null!;
        public DbSet<PhotoRetentionNotice> PhotoRetentionNotices { get; set; } = null!;
        public DbSet<PhotoDownloadLog> PhotoDownloadLogs { get; set; } = null!;
        public DbSet<RfidTag> RfidTags { get; set; } = null!;
        public DbSet<ShiftAssignment> ShiftAssignments { get; set; } = null!;
        public DbSet<RolePermission> RolePermissions { get; set; } = null!;
        public DbSet<PropertyType> PropertyTypes { get; set; } = null!;
        public DbSet<PropertySubType> PropertySubTypes { get; set; } = null!;
        public DbSet<Property> Properties { get; set; } = null!;
        public DbSet<PropertyAdmin> PropertyAdmins { get; set; } = null!;
        public DbSet<UserPermission> UserPermissions { get; set; } = null!;
        public DbSet<ShiftHandover> ShiftHandovers { get; set; } = null!;
        public DbSet<PropertyHandoverItem> PropertyHandoverItems { get; set; } = null!;
        public DbSet<SecurityPost> SecurityPosts { get; set; } = null!;
        public DbSet<SecurityPostGuard> SecurityPostGuards { get; set; } = null!;
        public DbSet<PatrolRouteGuard> PatrolRouteGuards { get; set; } = null!;
        public DbSet<Announcement> Announcements { get; set; } = null!;
        public DbSet<AnnouncementRead> AnnouncementReads { get; set; } = null!;
        public DbSet<HandoverTask> HandoverTasks { get; set; } = null!;
        public DbSet<HandoverIncidentAck> HandoverIncidentAcks { get; set; } = null!;
        public DbSet<PropertyInspectionItem> PropertyInspectionItems { get; set; } = null!;
        public DbSet<GuardTimeOff> GuardTimeOffs { get; set; } = null!;

        // ---- Admin notifications: raised centrally for every path that creates a property or a client ----
        private bool _raisingNotifications;
        // Site managers: set while the after-save tidy-up of site managers runs, so it does not start itself again.
        private bool _siteManagerReconciling;
        /// <summary>NAN-47: true while the "new property in a covered zone" Ops prompts are being saved (stops re-entry).</summary>
        private bool _zonePrompting;

        private List<(int OrgId, string Type, Func<string> Message, Func<string> Link)> CollectNotifications()
        {
            var list = new List<(int, string, Func<string>, Func<string>)>();
            if (_raisingNotifications) return list;
            foreach (var e in ChangeTracker.Entries<Property>().Where(e => e.State == EntityState.Added))
            {
                var s = e.Entity;
                if (s.OrganizationId is int org && org > 0)
                    list.Add((org, "PropertyCreated", () => $"New property {s.Name} created by {Actor()}", () => $"/Admin/Properties#site-{s.Id}"));
            }
            foreach (var e in ChangeTracker.Entries<ClientComplaints>().Where(e => e.State == EntityState.Added))
            {
                var c = e.Entity;
                var org = c.Property?.OrganizationId
                    ?? (c.PropertyId is int pid ? Properties.IgnoreQueryFilters().Where(p => p.Id == pid).Select(p => (int?)p.OrganizationId).FirstOrDefault() : null);
                if (org is int oid && oid > 0)
                    list.Add((oid, "ClientComplaint", () => $"New client complaint: {c.Subject}", () => "/Ops/Complaints"));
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
            // Property-change and guard-requirement requests no longer raise admin bell notifications (pending badges/pages remain).

            return list;
        }

        /// <summary>Admin bell/dashboard list shows only these: emergency exits (+ cover events), late guard check-ins and client self-registration.</summary>
        public static readonly System.Linq.Expressions.Expression<Func<AdminNotification, bool>> AdminBellAllowed = n =>
            n.Type == "EmergencyExit" || n.Type == "GuardShiftRequested" || n.Type == "EmergencyExitUrgent" || n.Type == "EmergencyCover" || n.Type == "LateCheckIn" || n.Type == "PatrolAlert"
            || n.Type == "ClientComplaint"
            || n.Type == SiteManagers.AlertType
            || n.Type == ZoneCoverage.PromptType   // NAN-47: new property in a covered zone, Ops picks who gets it
            || n.Type == "PhotoRetention" || n.Type == "PhotoRetentionReview" || n.Type == "PhotoStorage80" || n.Type == "PhotoStorage100"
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

        /// <summary>When a property is renamed, refresh the display-mirror text (User.AssignedProperty) of everyone allocated to it (by id), in the same save.</summary>
        private async Task SyncRenamedPropertyMirrorsAsync(CancellationToken ct)
        {
            if (_raisingNotifications) return;
            var renamed = ChangeTracker.Entries<Property>()
                .Where(e => e.State == EntityState.Modified && e.Property(x => x.Name).IsModified
                    && !string.Equals((string?)e.Property(x => x.Name).OriginalValue, e.Entity.Name, StringComparison.Ordinal))
                .Select(e => (e.Entity.Id, e.Entity.Name)).ToList();
            foreach (var (id, name) in renamed)
            {
                if (id <= 0) continue;
                var users = await Users.IgnoreQueryFilters().Where(u => u.AssignedPropertyId == id && u.AssignedProperty != name).ToListAsync(ct);
                foreach (var u in users) { u.AssignedProperty = name; Security_firm_project.Services.PropertyAllocation.RefreshCache(u); }
            }
        }
        private static string Truncate(string s, int max) => s.Length <= max ? s : s.Substring(0, max);

        /// <summary>
        /// Keeps PropertySupervisors in step with the two legacy columns, in the same save, whoever writes them (property forms, the
        /// provisioning wizard, ...): setting/changing Properties.SupervisorUserId adds a link for that supervisor (all supervisors are equal;
        /// nobody is replaced), and a supervisor user given Users.AssignedPropertyId gets at least a
        /// covering link there. Idempotent when SupervisorManagement already wrote the rows (it does the same thing explicitly).
        /// </summary>
        private async Task SyncPropertySupervisorsAsync(CancellationToken ct)
        {
            if (_raisingNotifications) return;
            ChangeTracker.DetectChanges();

            var propEntries = ChangeTracker.Entries<Property>().Where(e => e.State == EntityState.Added
                    || (e.State == EntityState.Modified && e.Property(x => x.SupervisorUserId).IsModified
                        && !Equals(e.Property(x => x.SupervisorUserId).OriginalValue, e.Entity.SupervisorUserId)))
                .Where(e => e.State != EntityState.Added || e.Entity.SupervisorUserId != null).ToList();
            foreach (var e in propEntries)
            {
                var prop = e.Entity;
                var desired = prop.SupervisorUserId;
                var rows = new List<PropertySupervisor>();
                if (e.State != EntityState.Added && prop.Id > 0)
                    rows.AddRange(await PropertySupervisors.IgnoreQueryFilters().Where(x => x.PropertyId == prop.Id).ToListAsync(ct));
                foreach (var l in PropertySupervisors.Local.Where(x => ReferenceEquals(x.Property, prop) || (prop.Id > 0 && x.PropertyId == prop.Id)))
                    if (!rows.Contains(l)) rows.Add(l);
                rows = rows.Where(x => Entry(x).State != EntityState.Deleted).ToList();
                // No main supervisor: the legacy column only ever ADDS a link for the supervisor it names. Other supervisors' links are never
                // removed or demoted here (removal is explicit, via SupervisorManagement.Remove).
                if (desired != null)
                {
                    var mine = rows.FirstOrDefault(x => x.SupervisorUserId == desired && Entry(x).State != EntityState.Deleted);
                    if (mine == null)
                    {
                        var link = new PropertySupervisor { SupervisorUserId = desired.Value, IsMain = false };
                        if (prop.Id > 0) link.PropertyId = prop.Id; else link.Property = prop;
                        PropertySupervisors.Add(link);
                    }
                }
            }

            var userEntries = ChangeTracker.Entries<User>().Where(e => (e.State == EntityState.Added
                    || (e.State == EntityState.Modified && e.Property(x => x.AssignedPropertyId).IsModified
                        && !Equals(e.Property(x => x.AssignedPropertyId).OriginalValue, e.Entity.AssignedPropertyId)))
                && e.Entity.AssignedPropertyId != null && string.Equals(e.Entity.Role, "Supervisor", StringComparison.OrdinalIgnoreCase)).ToList();
            foreach (var e in userEntries)
            {
                var u = e.Entity;
                var pid = u.AssignedPropertyId!.Value;
                if (u.Id <= 0)
                {
                    PropertySupervisors.Add(new PropertySupervisor { PropertyId = pid, SupervisorUser = u, IsMain = false });
                    continue;
                }
                var existing = await PropertySupervisors.IgnoreQueryFilters().Where(x => x.PropertyId == pid && x.SupervisorUserId == u.Id).ToListAsync(ct);
                foreach (var l in PropertySupervisors.Local.Where(x => x.PropertyId == pid && x.SupervisorUserId == u.Id)) if (!existing.Contains(l)) existing.Add(l);
                var exists = existing.Any(x => Entry(x).State != EntityState.Deleted);
                if (!exists) PropertySupervisors.Add(new PropertySupervisor { PropertyId = pid, SupervisorUserId = u.Id, IsMain = false });
            }
        }

        public override async Task<int> SaveChangesAsync(bool acceptAllChangesOnSuccess, CancellationToken cancellationToken = default)
        {
            // Site managers never get alerts; also collects supervisors whose properties or status change (tidied up after the save).
            var siteManagerSupervisors = await SiteManagers.BeforeSaveAsync(this, !_raisingNotifications && !_siteManagerReconciling, cancellationToken);
            // NAN-47: properties arriving in a zone; after the save Ops is asked which zone supervisors get them.
            var zoneArrivals = _raisingNotifications || _siteManagerReconciling || _zonePrompting ? new List<Property>() : ZoneCoverage.CaptureZoneArrivals(this);
            var pending = CollectNotifications();
            var userNotes = Added<UserNotification>();
            var adminNotes = Added<AdminNotification>();
            var announcements = Added<Announcement>();
            await Security_firm_project.Services.AuditScope.FillAsync(this, cancellationToken); // NAN-25
            await SyncRenamedPropertyMirrorsAsync(cancellationToken);
            await SyncPropertySupervisorsAsync(cancellationToken);
            if (!_raisingNotifications) await Security_firm_project.Services.PropertyPortal.AssignSlugsToNewPropertiesAsync(this, cancellationToken);
            var result = await base.SaveChangesAsync(acceptAllChangesOnSuccess, cancellationToken);
            if (pending.Count > 0)
            {
                _raisingNotifications = true;
                try
                {
                    AddNotifications(pending);
                    var extraAdmin = Added<AdminNotification>();
                    await base.SaveChangesAsync(acceptAllChangesOnSuccess, cancellationToken);
                    adminNotes.AddRange(extraAdmin);
                }
                catch { /* a notification must never break the create itself */ }
                finally { _raisingNotifications = false; }
            }
            if (siteManagerSupervisors.Count > 0)
            {
                _siteManagerReconciling = true;
                try { await SiteManagers.ReconcileAsync(this, siteManagerSupervisors, cancellationToken); }
                catch (Exception ex) { Console.Error.WriteLine("Site manager tidy-up failed: " + ex.Message); }
                finally { _siteManagerReconciling = false; }
            }
            if (zoneArrivals.Count > 0)
            {
                _zonePrompting = true;
                try
                {
                    if ((await ZoneCoverage.BuildPromptsAsync(this, zoneArrivals, Actor(), cancellationToken)).Count > 0)
                        await base.SaveChangesAsync(acceptAllChangesOnSuccess, cancellationToken);
                }
                catch (Exception ex) { Console.Error.WriteLine("New-property zone prompt failed: " + ex.Message); }   // never breaks the property save
                finally { _zonePrompting = false; }
            }
            await DispatchPushesAsync(userNotes, adminNotes, announcements, cancellationToken);
            return result;
        }

        public override int SaveChanges(bool acceptAllChangesOnSuccess)
        {
            var siteManagerSupervisors = SiteManagers.BeforeSaveAsync(this, !_raisingNotifications && !_siteManagerReconciling, default).GetAwaiter().GetResult();
            // NAN-47: same new-property zone prompt as the async save.
            var zoneArrivals = _raisingNotifications || _siteManagerReconciling || _zonePrompting ? new List<Property>() : ZoneCoverage.CaptureZoneArrivals(this);
            var pending = CollectNotifications();
            var userNotes = Added<UserNotification>();
            var adminNotes = Added<AdminNotification>();
            var announcements = Added<Announcement>();
            Security_firm_project.Services.AuditScope.FillAsync(this).GetAwaiter().GetResult(); // NAN-25
            SyncRenamedPropertyMirrorsAsync(default).GetAwaiter().GetResult();
            SyncPropertySupervisorsAsync(default).GetAwaiter().GetResult();
            if (!_raisingNotifications) Security_firm_project.Services.PropertyPortal.AssignSlugsToNewPropertiesAsync(this).GetAwaiter().GetResult();
            var result = base.SaveChanges(acceptAllChangesOnSuccess);
            if (pending.Count > 0)
            {
                _raisingNotifications = true;
                try
                {
                    AddNotifications(pending);
                    var extraAdmin = Added<AdminNotification>();
                    base.SaveChanges(acceptAllChangesOnSuccess);
                    adminNotes.AddRange(extraAdmin);
                }
                catch { }
                finally { _raisingNotifications = false; }
            }
            if (siteManagerSupervisors.Count > 0)
            {
                _siteManagerReconciling = true;
                try { SiteManagers.ReconcileAsync(this, siteManagerSupervisors, default).GetAwaiter().GetResult(); }
                catch (Exception ex) { Console.Error.WriteLine("Site manager tidy-up failed: " + ex.Message); }
                finally { _siteManagerReconciling = false; }
            }
            if (zoneArrivals.Count > 0)
            {
                _zonePrompting = true;
                try
                {
                    if (ZoneCoverage.BuildPromptsAsync(this, zoneArrivals, Actor(), default).GetAwaiter().GetResult().Count > 0)
                        base.SaveChanges(acceptAllChangesOnSuccess);
                }
                catch (Exception ex) { Console.Error.WriteLine("New-property zone prompt failed: " + ex.Message); }
                finally { _zonePrompting = false; }
            }
            try { DispatchPushesAsync(userNotes, adminNotes, announcements, default).GetAwaiter().GetResult(); }
            catch { /* a push must never roll back the save */ }
            return result;
        }

        private List<T> Added<T>() where T : class =>
            ChangeTracker.Entries<T>().Where(e => e.State == EntityState.Added).Select(e => e.Entity).ToList();

        /// <summary>Browser push after the notification row is stored. A failure is logged inside the sender and does not roll back the save.</summary>
        private async Task DispatchPushesAsync(List<UserNotification> userNotes, List<AdminNotification> adminNotes, List<Announcement> announcements, CancellationToken cancellationToken)
        {
            if (_push == null || _raisingNotifications) return;
            if (userNotes.Count == 0 && adminNotes.Count == 0 && announcements.Count == 0) return;
            try { await WebPushDispatch.SendNewAsync(this, _push, userNotes, adminNotes, announcements, cancellationToken); }
            catch { /* a push must never roll back the save */ }
        }

        protected override void OnModelCreating(ModelBuilder modelBuilder)
        {
            base.OnModelCreating(modelBuilder);

            modelBuilder.Entity<AdminNotification>().HasIndex(n => new { n.OrganizationId, n.ReadAt });
            modelBuilder.Entity<User>().HasIndex(u => new { u.OrganizationId, u.WorkId }).IsUnique().HasFilter("[WorkId] IS NOT NULL");
            // A user (guard/supervisor/client) is allocated to at most one property; deleting the property unallocates them.
            modelBuilder.Entity<User>().HasIndex(u => u.AssignedPropertyId);
            modelBuilder.Entity<User>().HasOne<Property>().WithMany().HasForeignKey(u => u.AssignedPropertyId).OnDelete(DeleteBehavior.SetNull);
            // Site managers: the supervisor who added them. No cascade; deleting that supervisor clears the link first (SiteManagers.BeforeSaveAsync).
            modelBuilder.Entity<User>().HasOne<User>().WithMany().HasForeignKey(u => u.ReportsToUserId).OnDelete(DeleteBehavior.NoAction);
            // Guard photos: a check-in can point at the Digital OB entry opened for a client identity check. Never cascades.
            modelBuilder.Entity<Attendance>().HasIndex(a => a.IdentityCheckIncidentId);
            modelBuilder.Entity<Attendance>().HasOne<DigitalOB>().WithMany().HasForeignKey(a => a.IdentityCheckIncidentId).OnDelete(DeleteBehavior.NoAction);
            // Assisted check-in / check-out: who helped (no cascade; cleared before a user is deleted, see SiteManagers.BeforeSaveAsync).
            modelBuilder.Entity<Attendance>().HasOne<User>().WithMany().HasForeignKey(a => a.AssistedByUserId).OnDelete(DeleteBehavior.NoAction);
            modelBuilder.Entity<Attendance>().HasOne<User>().WithMany().HasForeignKey(a => a.CheckOutAssistedByUserId).OnDelete(DeleteBehavior.NoAction);

            // Next of kin: one per guard for now (unique). Drop the unique flag later to allow several contacts.
            modelBuilder.Entity<GuardNextOfKin>().HasIndex(k => k.UserId).IsUnique();
            modelBuilder.Entity<GuardNextOfKin>().HasOne(k => k.User).WithMany().HasForeignKey(k => k.UserId).OnDelete(DeleteBehavior.Cascade);

            // NAN6b: client additional contacts (several per client allowed; PropertyId optional, no FK).
            modelBuilder.Entity<ClientContact>()
                .HasQueryFilter(x => TenantOrganizationId == null || x.OrganizationId == TenantOrganizationId);
            modelBuilder.Entity<ClientContact>().HasIndex(x => x.ClientUserId);
            modelBuilder.Entity<ClientContact>().HasOne(x => x.ClientUser).WithMany().HasForeignKey(x => x.ClientUserId).OnDelete(DeleteBehavior.Cascade);

            modelBuilder.Entity<Organization>()
                .HasIndex(o => o.Slug)
                .IsUnique();
            modelBuilder.Entity<Organization>()
                .HasIndex(o => o.CompanyCode)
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

            // NAN-41: a cluster is a zone inside a zone. No database cascade; a zone's clusters are detached in code before it is deleted.
            modelBuilder.Entity<Zone>()
                .HasOne(z => z.ParentZone)
                .WithMany(z => z.Children)
                .HasForeignKey(z => z.ParentZoneId)
                .OnDelete(DeleteBehavior.NoAction);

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


            modelBuilder.Entity<Property>()
                .HasOne(s => s.Zone)
                .WithMany(z => z.Properties)
                .HasForeignKey(s => s.ZoneId)
                .OnDelete(DeleteBehavior.SetNull);

            modelBuilder.Entity<Property>()
                .HasOne(s => s.SupervisorUser)
                .WithMany()
                .HasForeignKey(s => s.SupervisorUserId)
                .OnDelete(DeleteBehavior.SetNull);

            modelBuilder.Entity<PropertySupervisor>(b =>
            {
                b.HasOne(x => x.Property).WithMany().HasForeignKey(x => x.PropertyId).OnDelete(DeleteBehavior.Cascade);
                b.HasOne(x => x.SupervisorUser).WithMany().HasForeignKey(x => x.SupervisorUserId).OnDelete(DeleteBehavior.Cascade);
                b.HasIndex(x => new { x.PropertyId, x.SupervisorUserId }).IsUnique();
                // Legacy: IsMain is no longer written (always false), so this filtered index is inert.
                b.HasIndex(x => x.PropertyId).IsUnique().HasFilter("[IsMain] = 1").HasDatabaseName("IX_PropertySupervisors_PropertyId_Main");
                b.HasQueryFilter(x => TenantOrganizationId == null || (x.Property != null && x.Property.OrganizationId == TenantOrganizationId));
            });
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

            // Tenant isolation: every Property read is scoped to the caller's organization (query filter below).
            // Callers that legitimately need all tenants (SuperAdmin, startup seeding)
            // resolve to a null tenant and are unrestricted; use IgnoreQueryFilters()
            // only where cross-tenant access is intentional.

            // DigitalOB.PropertyId is required, so EF warns (and can mis-materialize the
            // navigation) when Property is filtered but DigitalOB is not. Filter them in step.
            modelBuilder.Entity<DigitalOB>()
                .HasQueryFilter(d => TenantOrganizationId == null
                    || (d.Property != null && d.Property.OrganizationId == TenantOrganizationId));

            modelBuilder.Entity<Visitor>()
                .HasQueryFilter(v => TenantOrganizationId == null
                    || (v.Property != null && v.Property.OrganizationId == TenantOrganizationId));

            // Staff directory (visitor hosts). NoAction FKs avoid multiple cascade paths on SQL Server;
            // the app nulls references itself when a staff member or property is deleted.
            // Emergency exit requests and per-user notifications: tenant-scoped by OrganizationId.
            modelBuilder.Entity<EmergencyExitRequest>()
                .HasQueryFilter(r => TenantOrganizationId == null || r.OrganizationId == TenantOrganizationId);
            modelBuilder.Entity<EmergencyExitRequest>().HasIndex(r => new { r.OrganizationId, r.Status, r.RequestedAt });
            // At most one pending request per guard (backs up the duplicate check in the guard page).
            modelBuilder.Entity<EmergencyExitRequest>().HasIndex(r => r.GuardId).IsUnique().HasFilter("[Status] = 'Pending'")
                .HasDatabaseName("IX_EmergencyExitRequests_GuardId_Pending");
            modelBuilder.Entity<EmergencyExitRequest>().HasOne(r => r.Property).WithMany().HasForeignKey(r => r.PropertyId).OnDelete(DeleteBehavior.ClientSetNull);
            modelBuilder.Entity<UserNotification>()
                .HasQueryFilter(n => TenantOrganizationId == null || n.OrganizationId == TenantOrganizationId);
            modelBuilder.Entity<UserNotification>().HasIndex(n => new { n.UserId, n.ReadAt });
            modelBuilder.Entity<UserNotification>().HasOne(n => n.User).WithMany().HasForeignKey(n => n.UserId).OnDelete(DeleteBehavior.Cascade);

            modelBuilder.Entity<PushSubscription>()
                .HasQueryFilter(s => TenantOrganizationId == null || s.OrganizationId == TenantOrganizationId);
            modelBuilder.Entity<PushSubscription>().HasIndex(s => s.Endpoint).IsUnique();
            modelBuilder.Entity<PushSubscription>().HasIndex(s => new { s.UserId, s.OrganizationId });
            modelBuilder.Entity<PushSubscription>().HasOne(s => s.User).WithMany().HasForeignKey(s => s.UserId).OnDelete(DeleteBehavior.Cascade);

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
            modelBuilder.Entity<StaffMember>().HasOne(s => s.Property).WithMany().HasForeignKey(s => s.PropertyId).OnDelete(DeleteBehavior.ClientSetNull);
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
            modelBuilder.Entity<GuardRequirementRequest>().HasOne(r => r.Property).WithMany().HasForeignKey(r => r.PropertyId).OnDelete(DeleteBehavior.ClientSetNull);
            // Guard allocation: per shift / day type headcount (ops edited) and "request more guards" requests.
            modelBuilder.Entity<PropertyShiftRequirement>().HasQueryFilter(r => TenantOrganizationId == null || r.OrganizationId == TenantOrganizationId);
            modelBuilder.Entity<PropertyShiftRequirement>().HasOne(r => r.Property).WithMany().HasForeignKey(r => r.PropertyId).OnDelete(DeleteBehavior.Cascade);
            modelBuilder.Entity<PropertyShiftRequirement>().HasOne(r => r.Post).WithMany().HasForeignKey(r => r.PostId).OnDelete(DeleteBehavior.NoAction);
            modelBuilder.Entity<PropertyShiftRequirement>().HasIndex(r => new { r.PropertyId, r.ShiftName, r.DayType, r.PostId, r.EffectiveFrom }).IsUnique().HasFilter(null);
            modelBuilder.Entity<PropertyShiftRequirement>().Property(r => r.EffectiveFrom).HasColumnType("date");
            modelBuilder.Entity<PropertyShiftRequirement>().Property(r => r.EffectiveTo).HasColumnType("date");
            modelBuilder.Entity<GuardShiftRequest>().Property(r => r.DateFrom).HasColumnType("date");
            modelBuilder.Entity<GuardShiftRequest>().Property(r => r.DateTo).HasColumnType("date");
            modelBuilder.Entity<GuardShiftRequest>().HasQueryFilter(r => TenantOrganizationId == null || r.OrganizationId == TenantOrganizationId);
            modelBuilder.Entity<GuardShiftRequest>().HasOne(r => r.Property).WithMany().HasForeignKey(r => r.PropertyId).OnDelete(DeleteBehavior.Cascade);
            modelBuilder.Entity<GuardShiftRequest>().HasOne(r => r.Post).WithMany().HasForeignKey(r => r.PostId).OnDelete(DeleteBehavior.NoAction);
            modelBuilder.Entity<GuardShiftRequest>().HasIndex(r => new { r.OrganizationId, r.Status, r.DateFrom });
            modelBuilder.Entity<GuardShiftRequest>().Property(r => r.EndDate).HasColumnType("date");
            modelBuilder.Entity<GuardShiftRequestGuard>().HasOne(x => x.Request).WithMany().HasForeignKey(x => x.RequestId).OnDelete(DeleteBehavior.Cascade);
            modelBuilder.Entity<GuardShiftRequestGuard>().HasQueryFilter(x => TenantOrganizationId == null || (x.Request != null && x.Request.OrganizationId == TenantOrganizationId));
            modelBuilder.Entity<GuardShiftRequestGuard>().HasIndex(x => new { x.RequestId, x.GuardUserId });
            modelBuilder.Entity<GuardShiftRequestGuard>().HasIndex(x => new { x.GuardUserId, x.Decision });
            modelBuilder.Entity<PropertyChangeRequest>().HasOne(r => r.FromProperty).WithMany().HasForeignKey(r => r.FromPropertyId).OnDelete(DeleteBehavior.NoAction);
            modelBuilder.Entity<PropertyChangeRequest>().HasOne(r => r.ToProperty).WithMany().HasForeignKey(r => r.ToPropertyId).OnDelete(DeleteBehavior.NoAction);


            // Patrols (org-scoped). Property -> checkpoints/routes/rounds cascade; links to checkpoints and routes are
            // NoAction to avoid multiple cascade paths (PatrolService.RemoveForPropertyAsync clears them before a property delete).
            modelBuilder.Entity<PatrolCheckpoint>()
                .HasQueryFilter(c => TenantOrganizationId == null || c.OrganizationId == TenantOrganizationId);
            modelBuilder.Entity<PatrolCheckpoint>().HasIndex(c => c.Token).IsUnique();
            modelBuilder.Entity<PatrolCheckpoint>().HasIndex(c => new { c.PropertyId, c.IsActive, c.SortOrder });
            modelBuilder.Entity<PatrolCheckpoint>().HasOne(c => c.Property).WithMany().HasForeignKey(c => c.PropertyId).OnDelete(DeleteBehavior.Cascade);
            modelBuilder.Entity<PatrolRoute>()
                .HasQueryFilter(r => TenantOrganizationId == null || r.OrganizationId == TenantOrganizationId);
            modelBuilder.Entity<PatrolRoute>().HasIndex(r => new { r.PropertyId, r.IsActive });
            modelBuilder.Entity<PatrolRoute>().HasOne(r => r.Property).WithMany().HasForeignKey(r => r.PropertyId).OnDelete(DeleteBehavior.Cascade);
            modelBuilder.Entity<PatrolRouteCheckpoint>().HasIndex(l => new { l.PatrolRouteId, l.PatrolCheckpointId }).IsUnique();
            modelBuilder.Entity<PatrolRouteCheckpoint>().HasOne(l => l.PatrolRoute).WithMany(r => r.Checkpoints).HasForeignKey(l => l.PatrolRouteId).OnDelete(DeleteBehavior.Cascade);
            modelBuilder.Entity<PatrolRouteCheckpoint>().HasOne(l => l.PatrolCheckpoint).WithMany().HasForeignKey(l => l.PatrolCheckpointId).OnDelete(DeleteBehavior.NoAction);
            modelBuilder.Entity<PatrolRouteCheckpoint>()
                .HasQueryFilter(l => TenantOrganizationId == null || (l.PatrolRoute != null && l.PatrolRoute.OrganizationId == TenantOrganizationId));
            modelBuilder.Entity<PatrolRound>()
                .HasQueryFilter(r => TenantOrganizationId == null || r.OrganizationId == TenantOrganizationId);
            modelBuilder.Entity<PatrolRound>().HasIndex(r => new { r.OrganizationId, r.Status, r.StartedAt });
            modelBuilder.Entity<PatrolRound>().HasIndex(r => new { r.PatrolRouteId, r.ScheduledFor });
            modelBuilder.Entity<PatrolRound>().HasIndex(r => new { r.PropertyId, r.StartedAt });
            modelBuilder.Entity<PatrolRound>().HasOne(r => r.Property).WithMany().HasForeignKey(r => r.PropertyId).OnDelete(DeleteBehavior.Cascade);
            modelBuilder.Entity<PatrolRound>().HasOne(r => r.PatrolRoute).WithMany().HasForeignKey(r => r.PatrolRouteId).OnDelete(DeleteBehavior.ClientSetNull);
            modelBuilder.Entity<PatrolScan>()
                .HasQueryFilter(s => TenantOrganizationId == null || s.OrganizationId == TenantOrganizationId);
            modelBuilder.Entity<PatrolScan>().HasIndex(s => new { s.PatrolRoundId, s.PatrolCheckpointId });
            modelBuilder.Entity<PatrolScan>().HasOne(s => s.PatrolRound).WithMany(r => r.Scans).HasForeignKey(s => s.PatrolRoundId).OnDelete(DeleteBehavior.Cascade);
            modelBuilder.Entity<PatrolScan>().HasOne(s => s.PatrolCheckpoint).WithMany().HasForeignKey(s => s.PatrolCheckpointId).OnDelete(DeleteBehavior.ClientSetNull);

            // Cards, fobs and tags linked to checkpoints. A UID can be active only once per company (old rows are kept switched off).
            modelBuilder.Entity<RfidTag>()
                .HasQueryFilter(t => TenantOrganizationId == null || t.OrganizationId == TenantOrganizationId);
            modelBuilder.Entity<RfidTag>().HasIndex(t => new { t.OrganizationId, t.Uid }).IsUnique().HasFilter("[IsActive] = 1")
                .HasDatabaseName("IX_RfidTags_OrganizationId_Uid_Active");
            modelBuilder.Entity<RfidTag>().HasIndex(t => new { t.OrganizationId, t.Technology, t.Uid });
            modelBuilder.Entity<RfidTag>().HasIndex(t => t.PatrolCheckpointId);
            modelBuilder.Entity<RfidTag>().HasOne(t => t.PatrolCheckpoint).WithMany().HasForeignKey(t => t.PatrolCheckpointId).OnDelete(DeleteBehavior.Cascade);


            // Shift roster (per guard / property / EAT date / shift). Unique prevents double-booking.
            modelBuilder.Entity<ShiftAssignment>()
                .HasQueryFilter(a => TenantOrganizationId == null || a.OrganizationId == TenantOrganizationId);
            modelBuilder.Entity<ShiftAssignment>()
                .HasIndex(a => new { a.GuardUserId, a.Date, a.ShiftName }).IsUnique();
            modelBuilder.Entity<ShiftAssignment>()
                .HasIndex(a => new { a.OrganizationId, a.PropertyId, a.Date, a.ShiftName });
            modelBuilder.Entity<ShiftAssignment>().HasOne(a => a.Property).WithMany().HasForeignKey(a => a.PropertyId).OnDelete(DeleteBehavior.Cascade);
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
            // Properties (org-scoped); a property is the guarded location. FKs to Properties/PropertyTypes are NoAction
            // to avoid multiple cascade paths from Organizations; properties are deactivated rather than deleted.
            modelBuilder.Entity<PropertyType>()
                .HasQueryFilter(t => TenantOrganizationId == null || t.OrganizationId == TenantOrganizationId);
            modelBuilder.Entity<PropertyType>().HasIndex(t => new { t.OrganizationId, t.Name }).IsUnique();
            modelBuilder.Entity<PropertyType>().HasOne(t => t.Organization).WithMany().HasForeignKey(t => t.OrganizationId).OnDelete(DeleteBehavior.Cascade);

            modelBuilder.Entity<Property>()
                .HasQueryFilter(p => TenantOrganizationId == null || p.OrganizationId == TenantOrganizationId);
            modelBuilder.Entity<Property>().HasIndex(p => new { p.OrganizationId, p.Name });
            modelBuilder.Entity<Property>().Property(p => p.PhotoRetentionDays).HasDefaultValue(30);
            modelBuilder.Entity<Property>().Property(p => p.PhotoDeletionMode).HasDefaultValue("Auto");
            // Photo deletion controls: deletion log, the open notice per property, and the download log (no FKs; logs outlive the records).
            modelBuilder.Entity<Organization>().Property(o => o.PhotoStorageLimitMb).HasDefaultValue(2048);
            modelBuilder.Entity<PhotoDeletionLog>()
                .HasQueryFilter(l => TenantOrganizationId == null || l.OrganizationId == TenantOrganizationId);
            modelBuilder.Entity<PhotoDeletionLog>().HasIndex(l => new { l.OrganizationId, l.PropertyId, l.DeletedAt });
            modelBuilder.Entity<PhotoRetentionNotice>()
                .HasQueryFilter(n => TenantOrganizationId == null || n.OrganizationId == TenantOrganizationId);
            modelBuilder.Entity<PhotoRetentionNotice>().HasIndex(n => new { n.PropertyId, n.Status });
            modelBuilder.Entity<PhotoDownloadLog>()
                .HasQueryFilter(l => TenantOrganizationId == null || l.OrganizationId == TenantOrganizationId);
            modelBuilder.Entity<PhotoDownloadLog>().HasIndex(l => new { l.OrganizationId, l.PropertyId, l.DownloadedAt });
            modelBuilder.Entity<Property>().HasIndex(p => p.ClientUserId);
            // Property portal (/p/{slug}): slug is unique across all organisations when set.
            modelBuilder.Entity<Property>().HasIndex(p => p.Slug).IsUnique().HasFilter("[Slug] IS NOT NULL");
            modelBuilder.Entity<Property>().HasOne(p => p.Organization).WithMany(o => o.Properties).HasForeignKey(p => p.OrganizationId).OnDelete(DeleteBehavior.NoAction);
            modelBuilder.Entity<Property>().HasOne(p => p.PropertyType).WithMany().HasForeignKey(p => p.PropertyTypeId).OnDelete(DeleteBehavior.NoAction);
            modelBuilder.Entity<Property>().HasOne(p => p.PropertySubType).WithMany().HasForeignKey(p => p.PropertySubTypeId).OnDelete(DeleteBehavior.Restrict);
            // Region / zone of a property (both nullable; cleared if the region or zone is deleted).
            modelBuilder.Entity<Property>().HasIndex(p => p.RegionId);
            modelBuilder.Entity<Property>().HasIndex(p => p.ZoneId);
            modelBuilder.Entity<Property>().HasOne(p => p.Region).WithMany().HasForeignKey(p => p.RegionId).OnDelete(DeleteBehavior.SetNull);

            // Property sub types: org-scoped, unique name per (org, type). Removed with their type (a type in use cannot be deleted);
            // the Organizations FK is NoAction to avoid a second cascade path (Organizations -> PropertyTypes -> PropertySubTypes).
            modelBuilder.Entity<PropertySubType>()
                .HasQueryFilter(s => TenantOrganizationId == null || s.OrganizationId == TenantOrganizationId);
            modelBuilder.Entity<PropertySubType>().HasIndex(s => new { s.OrganizationId, s.PropertyTypeId, s.Name }).IsUnique();
            modelBuilder.Entity<PropertySubType>().HasOne(s => s.Organization).WithMany().HasForeignKey(s => s.OrganizationId).OnDelete(DeleteBehavior.NoAction);
            modelBuilder.Entity<PropertySubType>().HasOne(s => s.PropertyType).WithMany().HasForeignKey(s => s.PropertyTypeId).OnDelete(DeleteBehavior.Cascade);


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
            // Shift handovers (guard-to-guard, per property) and each property's handover checklist (PropertyId null = org default list).
            modelBuilder.Entity<ShiftHandover>()
                .HasQueryFilter(h => TenantOrganizationId == null || h.OrganizationId == TenantOrganizationId);
            modelBuilder.Entity<ShiftHandover>().HasIndex(h => new { h.OrganizationId, h.Status, h.ShiftEndUtc });
            modelBuilder.Entity<ShiftHandover>().HasIndex(h => new { h.PropertyId, h.ShiftEndUtc });
            modelBuilder.Entity<ShiftHandover>().HasIndex(h => h.OutgoingAttendanceId);
            // NAN-21: supervisor-held handovers (type + substitute lookup at check-in) and the per-property leave rules.
            modelBuilder.Entity<ShiftHandover>().Property(h => h.HandoverType).HasDefaultValue("GuardToGuard");
            modelBuilder.Entity<ShiftHandover>().HasIndex(h => new { h.SubstituteGuardUserId, h.Status });
            modelBuilder.Entity<Property>().Property(p => p.LeaveMode).HasDefaultValue("Permission");
            modelBuilder.Entity<Property>().Property(p => p.UncoveredAlertMinutes).HasDefaultValue(30);
            modelBuilder.Entity<ShiftHandover>().HasOne(h => h.Property).WithMany().HasForeignKey(h => h.PropertyId).OnDelete(DeleteBehavior.Cascade);
            modelBuilder.Entity<PropertyHandoverItem>()
                .HasQueryFilter(i => TenantOrganizationId == null || i.OrganizationId == TenantOrganizationId);
            modelBuilder.Entity<PropertyHandoverItem>().HasIndex(i => new { i.OrganizationId, i.PropertyId, i.SortOrder });
            modelBuilder.Entity<PropertyHandoverItem>().HasOne(i => i.Property).WithMany().HasForeignKey(i => i.PropertyId).OnDelete(DeleteBehavior.Cascade);
            // Post-level handovers: a security post can own handovers and its own equipment list. SQL Server rejects SET NULL / CASCADE here
            // (multiple cascade paths via Property), so both are NO ACTION. Posts are never hard-deleted (they are switched off with IsActive).
            modelBuilder.Entity<ShiftHandover>().HasOne(h => h.SecurityPost).WithMany().HasForeignKey(h => h.SecurityPostId).OnDelete(DeleteBehavior.NoAction);
            modelBuilder.Entity<ShiftHandover>().HasIndex(h => h.SecurityPostId);
            modelBuilder.Entity<PropertyHandoverItem>().HasOne(i => i.SecurityPost).WithMany().HasForeignKey(i => i.SecurityPostId).OnDelete(DeleteBehavior.NoAction);
            // Property admin dashboard: property shifts, property inspection checklist items, patrol scheduling dates.
            modelBuilder.Entity<ShiftDefinition>().HasIndex(s => new { s.OrganizationId, s.PropertyId });
            modelBuilder.Entity<PropertyInspectionItem>()
                .HasQueryFilter(i => TenantOrganizationId == null || i.OrganizationId == TenantOrganizationId);
            modelBuilder.Entity<PropertyInspectionItem>().HasIndex(i => new { i.OrganizationId, i.PropertyId, i.SortOrder });
            modelBuilder.Entity<SecurityPost>()
                .HasQueryFilter(p => TenantOrganizationId == null || p.OrganizationId == TenantOrganizationId);
            modelBuilder.Entity<SecurityPost>().HasIndex(p => new { p.PropertyId, p.IsActive, p.SortOrder });
            modelBuilder.Entity<SecurityPost>().HasOne(p => p.Property).WithMany().HasForeignKey(p => p.PropertyId).OnDelete(DeleteBehavior.Cascade);
            // A post can also be a patrol checkpoint: one post per checkpoint. NoAction avoids multiple cascade paths
            // (PatrolService.RemoveForPropertyAsync and the checkpoint delete handlers unlink posts first).
            modelBuilder.Entity<SecurityPost>().HasOne(p => p.PatrolCheckpoint).WithMany().HasForeignKey(p => p.PatrolCheckpointId).OnDelete(DeleteBehavior.NoAction);
            modelBuilder.Entity<SecurityPost>().HasIndex(p => p.PatrolCheckpointId).IsUnique().HasFilter("[PatrolCheckpointId] IS NOT NULL")
                .HasDatabaseName("IX_SecurityPosts_PatrolCheckpointId_Linked");
            // Guards stationed at a post.
            modelBuilder.Entity<SecurityPostGuard>(b =>
            {
                b.HasOne(x => x.SecurityPost).WithMany().HasForeignKey(x => x.SecurityPostId).OnDelete(DeleteBehavior.Cascade);
                b.HasOne(x => x.GuardUser).WithMany().HasForeignKey(x => x.GuardUserId).OnDelete(DeleteBehavior.Cascade);
                b.HasIndex(x => new { x.SecurityPostId, x.GuardUserId, x.Shift }).IsUnique().HasFilter(null);
                b.HasQueryFilter(x => TenantOrganizationId == null || (x.SecurityPost != null && x.SecurityPost.OrganizationId == TenantOrganizationId));
            });
            // Guards allocated to a patrol route.
            modelBuilder.Entity<PatrolRouteGuard>(b =>
            {
                b.HasOne(x => x.PatrolRoute).WithMany(r => r.Guards).HasForeignKey(x => x.PatrolRouteId).OnDelete(DeleteBehavior.Cascade);
                b.HasOne(x => x.GuardUser).WithMany().HasForeignKey(x => x.GuardUserId).OnDelete(DeleteBehavior.Cascade);
                b.HasIndex(x => new { x.PatrolRouteId, x.GuardUserId }).IsUnique();
                b.HasQueryFilter(x => TenantOrganizationId == null || (x.PatrolRoute != null && x.PatrolRoute.OrganizationId == TenantOrganizationId));
            });
            modelBuilder.Entity<Announcement>()
                .HasQueryFilter(a => TenantOrganizationId == null || a.OrganizationId == TenantOrganizationId);
            modelBuilder.Entity<Announcement>().HasIndex(a => new { a.OrganizationId, a.CreatedAt });
            modelBuilder.Entity<Announcement>().HasOne(a => a.Property).WithMany().HasForeignKey(a => a.PropertyId).OnDelete(DeleteBehavior.Cascade);
            modelBuilder.Entity<AnnouncementRead>()
                .HasQueryFilter(r => TenantOrganizationId == null || (r.Announcement != null && r.Announcement.OrganizationId == TenantOrganizationId));
            modelBuilder.Entity<AnnouncementRead>().HasKey(r => new { r.AnnouncementId, r.UserId });
            modelBuilder.Entity<AnnouncementRead>().HasOne(r => r.Announcement).WithMany(a => a.Reads).HasForeignKey(r => r.AnnouncementId).OnDelete(DeleteBehavior.Cascade);
            modelBuilder.Entity<AnnouncementRead>().HasOne(r => r.User).WithMany().HasForeignKey(r => r.UserId).OnDelete(DeleteBehavior.NoAction);
            modelBuilder.Entity<HandoverTask>()
                .HasQueryFilter(t => TenantOrganizationId == null || t.OrganizationId == TenantOrganizationId);
            modelBuilder.Entity<HandoverTask>().HasOne(t => t.ShiftHandover).WithMany().HasForeignKey(t => t.ShiftHandoverId).OnDelete(DeleteBehavior.Cascade);
            modelBuilder.Entity<HandoverIncidentAck>()
                .HasQueryFilter(a => TenantOrganizationId == null || a.OrganizationId == TenantOrganizationId);
            modelBuilder.Entity<HandoverIncidentAck>().HasIndex(a => new { a.ShiftHandoverId, a.DigitalOBId }).IsUnique();
            modelBuilder.Entity<HandoverIncidentAck>().HasOne(a => a.ShiftHandover).WithMany().HasForeignKey(a => a.ShiftHandoverId).OnDelete(DeleteBehavior.Cascade);
            modelBuilder.Entity<HandoverIncidentAck>().HasOne(a => a.DigitalOB).WithMany().HasForeignKey(a => a.DigitalOBId).OnDelete(DeleteBehavior.NoAction);
            modelBuilder.Entity<AuditLog>().HasIndex(a => new { a.OrganizationId, a.Timestamp });
            modelBuilder.Entity<AuditLog>().HasIndex(a => new { a.PropertyId, a.Timestamp });

            // NAN-43: guard leave / time off.
            modelBuilder.Entity<GuardTimeOff>().HasQueryFilter(t => TenantOrganizationId == null || t.OrganizationId == TenantOrganizationId);
            modelBuilder.Entity<GuardTimeOff>().HasOne(t => t.GuardUser).WithMany().HasForeignKey(t => t.GuardUserId).OnDelete(DeleteBehavior.NoAction);
            modelBuilder.Entity<GuardTimeOff>().HasIndex(t => new { t.GuardUserId, t.StartDate, t.EndDate });
            modelBuilder.Entity<GuardTimeOff>().Property(t => t.StartDate).HasColumnType("date");
            modelBuilder.Entity<GuardTimeOff>().Property(t => t.EndDate).HasColumnType("date");

            modelBuilder.Entity<PatrolRoute>().Property(r => r.StartDate).HasColumnType("date");
            modelBuilder.Entity<PatrolRoute>().Property(r => r.EndDate).HasColumnType("date");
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
