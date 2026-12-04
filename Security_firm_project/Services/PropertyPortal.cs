using System.Security.Claims;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using Security_firm_project.Data;
using Security_firm_project.Models;

namespace Security_firm_project.Services
{
    /// <summary>
    /// Per-property portal at /nanosec/{company}/{property}. The property's client owner (Properties.ClientUserId) and the admins linked in
    /// PropertyAdmins sign in to the portal; guards allocated to the property and its supervisors sign in on the same page but land on their normal dashboards. The session carries the property in
    /// the PropertyId / PropertySlug / PropertyPortalRole claims, and every portal request re-checks access.
    /// </summary>
    public static class PropertyPortal
    {
        public const string PropertyIdClaim = "PropertyId";
        public const string PropertySlugClaim = "PropertySlug";
        public const string PortalRoleClaim = "PropertyPortalRole";
        public const string RoleClient = "Client";
        public const string RoleAdmin = "Admin";
        /// <summary>Guards and supervisors also sign in on the property page, but into their normal dashboards (no portal session).</summary>
        public const string RoleGuard = "Guard";
        public const string RoleSupervisor = "Supervisor";
        /// <summary>Set on a guard or supervisor session that started on a property page, so sign-out returns there.</summary>
        public const string LoginViaSlugClaim = "PropertyLoginSlug";
        /// <summary>The company slug that goes with PropertySlug / PropertyLoginSlug (the address is /nanosec/{company}/{property}).</summary>
        public const string CompanySlugClaim = "PropertyCompanySlug";

        /// <summary>Neutral accent used when a property has no brand colour.</summary>
        public const string DefaultColor = "#6b9ac4";

        public const long MaxLogoBytes = 2 * 1024 * 1024;
        public const string LogoFolder = "properties";

        /// <summary>Words that cannot be used as a slug because they read like system pages.</summary>
        private static readonly HashSet<string> Reserved = new(StringComparer.OrdinalIgnoreCase)
        {
            "login", "logout", "admin", "ops", "api", "new", "dashboard", "portal", "account", "uploads",
            // fixed segments under /nanosec/{company}/ and neighbouring role portals
            "guard", "supervisor", "client", "staff", "nanosec", "org", "p"
        };

        private static readonly Regex SlugPattern = new("^[a-z0-9]+(?:-[a-z0-9]+)*$", RegexOptions.Compiled);
        private static readonly Regex ColorPattern = new("^#[0-9a-fA-F]{6}$", RegexOptions.Compiled);

        private static string Key(string? s) => (s ?? "").Trim().Trim('/').ToLowerInvariant();

        /// <summary>
        /// The property page and sign-in: /nanosec/{company}/{property} (e.g. /nanosec/demo-security/beven). When the company is not
        /// known the old /p/{slug} address is returned; it redirects (301) to the right page.
        /// </summary>
        public static string Url(string? companySlug, string? slug) =>
            Key(companySlug).Length == 0 ? "/p/" + Key(slug) : "/nanosec/" + Key(companySlug) + "/" + Key(slug);
        public static string Url(Property p) => Url(p.Organization?.Slug, p.Slug);
        /// <summary>The sign-in is the property page itself.</summary>
        public static string LoginUrl(string? companySlug, string? slug) => Url(companySlug, slug);
        public static string LoginUrl(Property p) => Url(p);
        public static string DashboardUrl(string? companySlug, string? slug) => Url(companySlug, slug) + "/dashboard";
        public static string DashboardUrl(Property p) => Url(p) + "/dashboard";

        /// <summary>Lower-case, spaces and symbols to single hyphens (e.g. "Riverside Towers" -> "riverside-towers").</summary>
        public static string Normalize(string? raw)
        {
            var s = (raw ?? "").Trim().ToLowerInvariant();
            s = Regex.Replace(s, "[^a-z0-9]+", "-").Trim('-');
            return s.Length > 80 ? s[..80].Trim('-') : s;
        }

        /// <returns>An error message, or null when the (already normalized) slug is acceptable.</returns>
        public static string? SlugError(string slug)
        {
            if (slug.Length < 3) return "The link name needs at least 3 letters or numbers.";
            if (slug.Length > 80) return "The link name can be at most 80 characters.";
            if (!SlugPattern.IsMatch(slug)) return "Use only lower-case letters, numbers and single hyphens.";
            if (Reserved.Contains(slug)) return $"'{slug}' is reserved. Choose another link name.";
            return null;
        }

        /// <summary>
        /// Link name built from the property name (e.g. "Riverside Towers" -> "riverside-towers"), used when Ops leave
        /// the link name blank. Unique across all organisations: -2, -3 ... is added while the name is taken. Max 80.
        /// </summary>
        public static async Task<string> UniqueSlugFromNameAsync(Security_firm_projectContext db, Property p)
        {
            var root = Normalize(p.Name);
            if (SlugError(root) != null) root = Normalize($"{root} property");   // too short or reserved, e.g. "login-property"
            if (SlugError(root) != null) root = $"property-{p.Id}";
            for (var n = 1; ; n++)
            {
                var suffix = n == 1 ? "" : "-" + n;
                var stem = root.Length + suffix.Length > 80 ? root[..(80 - suffix.Length)].TrimEnd('-') : root;
                var candidate = stem + suffix;
                if (!await db.Properties.IgnoreQueryFilters().AnyAsync(x => x.Id != p.Id && x.Slug == candidate))
                    return candidate;
            }
        }

        /// <summary>
        /// Gives a saved property its generated link name when it has none, and saves it. An existing link name is
        /// never changed (renames keep the link, so shared links and signed-in portal sessions keep working).
        /// </summary>
        public static async Task EnsureSlugAsync(Security_firm_projectContext db, Property p)
        {
            if (!string.IsNullOrEmpty(p.Slug)) return;
            for (var attempt = 0; attempt < 3; attempt++)
            {
                p.Slug = await UniqueSlugFromNameAsync(db, p);
                try { await db.SaveChangesAsync(); return; }
                catch (DbUpdateException) { /* another property took it at the same moment; try the next one */ }
            }
            p.Slug = null;   // leave it blank; the sign-in settings page generates one on its next save
            await db.SaveChangesAsync();
        }

        /// <summary>
        /// Called from the context's SaveChanges: every property being added without a link name gets one generated from its
        /// name (unique across all companies, also against other properties added in the same save), so the sign-in page
        /// /p/{slug} exists for every new property however it was created (Ops form, Admin zones page, property pages).
        /// </summary>
        public static async Task AssignSlugsToNewPropertiesAsync(Security_firm_projectContext db, CancellationToken ct = default)
        {
            var added = db.ChangeTracker.Entries<Property>()
                .Where(e => e.State == EntityState.Added && string.IsNullOrEmpty(e.Entity.Slug))
                .Select(e => e.Entity).ToList();
            if (added.Count == 0) return;
            var taken = new HashSet<string>(StringComparer.Ordinal);
            foreach (var p in added)
            {
                var root = Normalize(p.Name);
                if (SlugError(root) != null) root = Normalize($"{root} property");   // too short or reserved
                if (SlugError(root) != null) root = "property-" + Guid.NewGuid().ToString("N")[..8];
                for (var n = 1; ; n++)
                {
                    var suffix = n == 1 ? "" : "-" + n;
                    var stem = root.Length + suffix.Length > 80 ? root[..(80 - suffix.Length)].TrimEnd('-') : root;
                    var candidate = stem + suffix;
                    if (taken.Contains(candidate)) continue;
                    if (await db.Properties.IgnoreQueryFilters().AnyAsync(x => x.Slug == candidate, ct)) continue;
                    p.Slug = candidate;
                    taken.Add(candidate);
                    break;
                }
            }
        }

        /// <summary>#RRGGBB in lower case, or null if empty. Invalid input returns null and sets <paramref name="error"/>.</summary>
        public static string? NormalizeColor(string? raw, out string? error)
        {
            error = null;
            var s = (raw ?? "").Trim();
            if (s.Length == 0) return null;
            if (!s.StartsWith('#')) s = "#" + s;
            if (!ColorPattern.IsMatch(s))
            {
                error = "Brand colour must look like #1A2B3C.";
                return null;
            }
            return s.ToLowerInvariant();
        }

        /// <summary>Safe colour for inline CSS (falls back to the neutral default).</summary>
        public static string Color(Property? p) =>
            p?.BrandColor is { } c && ColorPattern.IsMatch(c) ? c : DefaultColor;

        /// <summary>Colours used for client property cards when BrandColor is not set, in list order.</summary>
        public static readonly string[] CardPalette =
        {
            "#1f6aa5", "#c05612", "#157a4c", "#6b2fa0", "#8a3a4a", "#2f6f6a"
        };

        /// <summary>Card accent: BrandColor when set, otherwise a palette colour by the property's index in the list.</summary>
        public static string CardColor(Property? p, int index)
        {
            if (p?.BrandColor is { } c && ColorPattern.IsMatch(c)) return c;
            if (index < 0) index = 0;
            return CardPalette[index % CardPalette.Length];
        }

        /// <summary>Checks extension and the file's first bytes (PNG, JPEG, GIF, WEBP). Max 2 MB.</summary>
        public static async Task<(string? Ext, string? Error)> CheckLogoAsync(IFormFile file)
        {
            if (file.Length <= 0) return (null, "The logo file is empty.");
            if (file.Length > MaxLogoBytes) return (null, "Logo must be 2 MB or smaller.");
            var ext = Path.GetExtension(file.FileName).ToLowerInvariant();
            if (ext == ".jpeg") ext = ".jpg";
            if (ext is not (".png" or ".jpg" or ".gif" or ".webp"))
                return (null, "Logo must be a PNG, JPG, WEBP or GIF image.");

            var head = new byte[12];
            await using (var s = file.OpenReadStream())
            {
                var read = 0;
                while (read < head.Length)
                {
                    var n = await s.ReadAsync(head.AsMemory(read, head.Length - read));
                    if (n == 0) break;
                    read += n;
                }
                if (read < 12) return (null, "The logo file is not a valid image.");
            }
            var ok = ext switch
            {
                ".png" => head[0] == 0x89 && head[1] == 0x50 && head[2] == 0x4E && head[3] == 0x47,
                ".jpg" => head[0] == 0xFF && head[1] == 0xD8 && head[2] == 0xFF,
                ".gif" => head[0] == 0x47 && head[1] == 0x49 && head[2] == 0x46,
                ".webp" => head[0] == 0x52 && head[1] == 0x49 && head[2] == 0x46 && head[3] == 0x46
                           && head[8] == 0x57 && head[9] == 0x45 && head[10] == 0x42 && head[11] == 0x50,
                _ => false
            };
            return ok ? (ext, null) : (null, "The logo file does not match its image type.");
        }

        /// <summary>
        /// The property at /nanosec/{company}/{property}. Null when the property does not exist or belongs to another company, so a
        /// property can never be opened under the wrong company address. The company is matched on its slug.
        /// </summary>
        public static Task<Property?> FindAsync(Security_firm_projectContext db, string? companySlug, string? slug)
        {
            var company = Key(companySlug);
            var key = Normalize(slug);
            if (company.Length == 0 || key.Length == 0) return Task.FromResult<Property?>(null);
            return db.Properties.IgnoreQueryFilters().AsNoTracking()
                .Include(p => p.Organization)
                .Include(p => p.PropertyType)
                .Include(p => p.PropertySubType)
                .Include(p => p.Region)
                .Include(p => p.Zone)
                .FirstOrDefaultAsync(p => p.Slug == key && p.Organization != null && p.Organization.Slug == company);
        }

        /// <summary>Property by slug across all organisations. Only for the old /p/{slug} redirect, which has no company yet.</summary>
        public static Task<Property?> FindBySlugAsync(Security_firm_projectContext db, string? slug)
        {
            var key = Normalize(slug);
            if (key.Length == 0) return Task.FromResult<Property?>(null);
            return db.Properties.IgnoreQueryFilters().AsNoTracking()
                .Include(p => p.Organization)
                .Include(p => p.PropertyType)
                .Include(p => p.PropertySubType)
                .Include(p => p.Region)
                .Include(p => p.Zone)
                .FirstOrDefaultAsync(p => p.Slug == key);
        }

        /// <summary>The page is open only when the property is active, its portal is switched on and its company can sign in.</summary>
        public static bool IsOpen(Property? p) =>
            p != null && p.IsActive && p.IsLoginEnabled && !string.IsNullOrEmpty(p.Slug)
            && (p.Organization == null || p.Organization.CanSignIn);

        /// <summary>
        /// "Client" when the user owns the property, "Admin" when linked in PropertyAdmins, otherwise null.
        /// The user must belong to the property's organisation.
        /// </summary>
        public static async Task<string?> AccessRoleAsync(Security_firm_projectContext db, Property p, User user)
        {
            if (user.OrganizationId != p.OrganizationId) return null;
            if (await db.PropertyAdmins.IgnoreQueryFilters().AnyAsync(a => a.PropertyId == p.Id && a.UserId == user.Id))
                return RoleAdmin;
            if (p.ClientUserId == user.Id && string.Equals(user.Role, "Client", StringComparison.OrdinalIgnoreCase))
                return RoleClient;
            return null;
        }

        /// <summary>
        /// Who may sign in on this property's page: its client owner and property admins (see <see cref="AccessRoleAsync"/>), plus
        /// guards allocated to it (Users.AssignedPropertyId) and supervisors who cover it (<see cref="SupervisorScope.CoversPropertyAsync"/>).
        /// Returns RoleClient / RoleAdmin / RoleGuard / RoleSupervisor, or null. Guards and supervisors must belong to the
        /// property's organisation; an unallocated guard or a guard of another property gets null.
        /// </summary>
        public static async Task<string?> LoginRoleAsync(Security_firm_projectContext db, Property p, User user)
        {
            if (user.OrganizationId != p.OrganizationId) return null;
            var owner = await AccessRoleAsync(db, p, user);
            if (owner != null) return owner;
            if (string.Equals(user.Role, "Guard", StringComparison.OrdinalIgnoreCase))
                return user.AssignedPropertyId == p.Id ? RoleGuard : null;
            if (string.Equals(user.Role, "Supervisor", StringComparison.OrdinalIgnoreCase))
                return await SupervisorScope.CoversPropertyAsync(db, user, p) ? RoleSupervisor : null;
            return null;
        }

        /// <summary>Day requirement applies 06:00 to 17:59 EAT, night otherwise (same split the dashboards show).</summary>
        public static bool IsDayNow()
        {
            var h = KenyaTime.Now().Hour;
            return h >= 6 && h < 18;
        }

        /// <summary>
        /// The slug of a restricted portal session (signed in on a property page), or null for a normal sign-in.
        /// </summary>
        public static string? PortalSessionSlug(ClaimsPrincipal? user) =>
            user?.Identity?.IsAuthenticated == true && user.FindFirst(PropertySlugClaim)?.Value is { Length: > 0 } s ? s : null;

        /// <summary>The company slug stored with a portal session, or null for a session opened before the new addresses existed.</summary>
        public static string? PortalSessionCompany(ClaimsPrincipal? user) =>
            user?.Identity?.IsAuthenticated == true && user.FindFirst(CompanySlugClaim)?.Value is { Length: > 0 } c ? c : null;

        /// <summary>
        /// Paths a restricted portal session may open: its own /nanosec/{company}/{property} pages (matched on whole
        /// path segments, so /nanosec/a/beven2 is not /nanosec/a/beven), sign-out, change-password and error
        /// pages. Static files and /uploads are served before this check runs. Everything else goes to the dashboard.
        /// </summary>
        public static bool IsAllowedInPortalSession(PathString path, string company, string slug, bool isClient = false)
        {
            if (Key(company).Length == 0 || Key(slug).Length == 0) return false;
            if (path.StartsWithSegments(Url(company, slug), StringComparison.OrdinalIgnoreCase)) return true;
            var p = path.Value ?? "";
            // NAN-40: a client with several properties moves between their own property addresses of the same company
            // (the controller 404s any property that is not theirs). Their guard-change request page opens inside the shell.
            if (isClient && path.StartsWithSegments("/nanosec/" + Key(company), StringComparison.OrdinalIgnoreCase)) return true;
            if (isClient && p.Equals("/Client/GuardRequirements", StringComparison.OrdinalIgnoreCase))
                return true;
            return p.Equals("/Account/ChangePassword", StringComparison.OrdinalIgnoreCase)
                || p.Equals("/Account/Logout", StringComparison.OrdinalIgnoreCase)
                || p.Equals("/Logout", StringComparison.OrdinalIgnoreCase)
                || p.Equals("/Account/AccessDenied", StringComparison.OrdinalIgnoreCase)
                || path.StartsWithSegments("/Error", StringComparison.OrdinalIgnoreCase)
                || p.Equals("/favicon.ico", StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>
        /// NAN-37: HttpContext.Items key set when an operations admin opens a property's admin area with their own (normal Ops) login.
        /// There is no portal session and no other account: the request runs as the operations admin.
        /// </summary>
        public const string OpsViewItem = "PortalOpsView";
        /// <summary>HttpContext.Items key: (Id, Name) of the company's properties for the operations admin's property switcher.</summary>
        public const string OpsPropertiesItem = "PortalOpsProperties";

        /// <summary>True when this request is an operations admin inside a property's admin area (see <see cref="OpsViewItem"/>).</summary>
        public static bool IsOpsView(HttpContext? ctx) => ctx?.Items[OpsViewItem] is true;

        /// <summary>Where the operations admin enters a property's admin area (OpsPropertiesController.OpenPropertyAdmin).</summary>
        public static string OpsOpenUrl(int propertyId) => "/Ops/Properties/" + propertyId + "/PropertyAdmin";

        public static int UserId(ClaimsPrincipal user) =>
            int.TryParse(user.FindFirstValue(ClaimTypes.NameIdentifier), out var id) ? id : 0;

        public static int SessionPropertyId(ClaimsPrincipal user) =>
            int.TryParse(user.FindFirst(PropertyIdClaim)?.Value, out var id) ? id : 0;
    }
}
