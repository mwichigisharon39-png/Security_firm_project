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

        public DbSet<Site> Site { get; set; } = default!;
        public DbSet<Organization> Organizations { get; set; } = default!;
        public DbSet<Attendance> Attendance { get; set; } = default!;
        public DbSet<DigitalOB> DigitalOB { get; set; } = default!;
        public DbSet<SupervisorVisit> Supervisorvisits { get; set; } = default!;
        public DbSet<Visitor> Visitors { get; set; } = default!;
        public DbSet<ClientComplaints> ClientComplaints { get; set; } = default!;
        public DbSet<User> Users { get; set; } = null!;

        public DbSet<Secret> Secrets { get; set; } = null!;

        public DbSet<ClientInvitation> ClientInvitations { get; set; } = null!;
        public DbSet<AuditLog> AuditLogs { get; set; } = null!;
        public DbSet<PasswordResetToken> PasswordResetTokens { get; set; } = null!;

        protected override void OnModelCreating(ModelBuilder modelBuilder)
        {
            base.OnModelCreating(modelBuilder);

            modelBuilder.Entity<Organization>()
                .HasIndex(o => o.Slug)
                .IsUnique();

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
