using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Options;
using Security_firm_project.Data;
using Security_firm_project.Models;
using Security_firm_project.Services;

public partial class Program
{
    private static async Task Main(string[] args)
    {
        var builder = WebApplication.CreateBuilder(args);

        // The Demo launch profile is a local run environment, not Production.
        // CreateBuilder only auto-loads user secrets and static web assets in Development.
        if (builder.Environment.IsEnvironment("Demo"))
        {
            builder.Configuration.AddUserSecrets(typeof(Program).Assembly, optional: true);
            builder.WebHost.UseStaticWebAssets();
        }

        // 1. Register DbContext
        // The context resolves the caller's tenant from HttpContext, so the accessor
        // must be available for the per-organization Property query filter to work.
        builder.Services.AddHttpContextAccessor();
        builder.Services.AddDbContext<Security_firm_projectContext>(options =>
            options.UseSqlServer(builder.Configuration.GetConnectionString("Security_firm_projectContext")
                ?? throw new InvalidOperationException("Connection string 'Security_firm_projectContext' not found.")));

        // 2. Register Geofence, Auth, Secret, and Email services
        builder.Services.AddScoped<IGeofenceService, GeofenceService>();
        builder.Services.AddScoped<IUserAuthService, UserAuthService>();
        builder.Services.AddScoped<ISecretProvider, SecretProvider>();
        builder.Services.Configure<EmailSettings>(builder.Configuration.GetSection(EmailSettings.SectionName));
        builder.Services.AddScoped<IEmailSender, SmtpEmailSender>();
        builder.Services.AddScoped<IPermissionService, PermissionService>();
        builder.Services.AddScoped<IUserProvisioningService, UserProvisioningService>();
        builder.Services.AddScoped<OfficePermissionFilter>();
        builder.Services.AddScoped<Microsoft.AspNetCore.Authorization.IAuthorizationHandler, PermissionAuthorizationHandler>();
        builder.Services.AddAuthorization(o =>
        {
            foreach (var key in PermissionKeys.All)
                o.AddPolicy("Perm:" + key, p => p.Requirements.Add(new PermissionRequirement(key)));
        });
        builder.Services.AddSingleton<IUploadStorage, UploadStorage>();
        builder.Services.AddScoped<IWebPushSender, WebPushSender>();
        // Patrol: missed / late round alerts (every Patrol:CheckMinutes, default 5).
        builder.Services.AddHostedService<PatrolMonitor>();
        builder.Services.AddHostedService<HandoverMonitor>();
        builder.Services.AddHostedService<TemporaryGuardMonitor>();
        // Photo files older than each property's retention (PhotoRetention:CheckHours, default 24).
        builder.Services.AddHostedService<PhotoRetentionMonitor>();

        // 3. Configure Cookie Authentication
        builder.Services.AddAuthentication(CookieAuthenticationDefaults.AuthenticationScheme)
            .AddCookie(options =>
            {
                options.LoginPath = "/Account/Login";
                options.LogoutPath = "/Account/Logout";
                options.AccessDeniedPath = "/Account/AccessDenied";
                options.ExpireTimeSpan = TimeSpan.FromHours(8);
                options.SlidingExpiration = true;
                // Signed-out visitors go to the matching role login (/guard/login, /supervisor/login, /client/login,
                // /staff/login, /ops/login) by area, else to the /portal chooser. AJAX/API calls keep getting 401.
                options.Events.OnRedirectToLogin = async ctx =>
                {
                    var req = ctx.Request;
                    if (string.Equals(req.Headers["X-Requested-With"], "XMLHttpRequest", StringComparison.Ordinal) || req.Path.StartsWithSegments("/api"))
                    {
                        ctx.Response.StatusCode = StatusCodes.Status401Unauthorized;
                        return;
                    }
                    var target = LoginPortals.LoginPathFor(req.Path.Value);
                    // NAN-38: the old /portal chooser and the guard / supervisor / client sign-in pages are gone. Signed-out visitors go to
                    // the branded entry: the company page (guards: the company guard sign-in), or /nanosec when there is no single company.
                    var legacyKey = target == LoginPortals.Guard.Path ? "guard" : target == LoginPortals.Supervisor.Path ? "supervisor"
                        : target == LoginPortals.Client.Path ? "client" : target == LoginPortals.ChooserPath || !req.Path.HasValue || req.Path.Value == "/" ? "portal" : null;
                    if (legacyKey != null)
                    {
                        var rootDb = ctx.HttpContext.RequestServices.GetRequiredService<Security_firm_projectContext>();
                        target = await BrandedEntry.LegacyLoginAsync(rootDb, legacyKey);
                    }
                    var back = req.PathBase + req.Path + req.QueryString;
                    var url = back == "/" || string.IsNullOrEmpty(back) ? target : target + "?returnUrl=" + Uri.EscapeDataString(back);
                    ctx.Response.Redirect(req.PathBase + url);
                };
            });

        // 4. Enable Controllers with Views and Razor Pages
        builder.Services.AddControllersWithViews(o => o.Filters.Add<AntiforgeryFailureRedirectFilter>());
        builder.Services.AddRazorPages();

        var app = builder.Build();
        // NAN-26: property "Viewing" switcher (supervisors / multi-property clients) reads its cookie through the request context.
        Security_firm_project.Services.SupervisorView.Init(app.Services.GetRequiredService<Microsoft.AspNetCore.Http.IHttpContextAccessor>());
        Security_firm_project.Services.ClientView.Init(app.Services.GetRequiredService<Microsoft.AspNetCore.Http.IHttpContextAccessor>());
        // NAN12: remember the company from /nanosec/{company}/... so signed-out fallbacks return to it instead of /nanosec.
        Security_firm_project.Services.BrandedEntry.Init(app.Services.GetRequiredService<Microsoft.AspNetCore.Http.IHttpContextAccessor>());
        app.Use(async (ctx, next) =>
        {
            if (ctx.Request.Path.StartsWithSegments("/nanosec", StringComparison.OrdinalIgnoreCase))
                Security_firm_project.Services.BrandedEntry.RememberCompany(ctx);
            await next();
        });

        // Warn at startup if Email is turned on but credentials are missing, instead of
        // throwing InvalidOperationException on the first send attempt.
        using (var scope = app.Services.CreateScope())
        {
            var emailSettings = scope.ServiceProvider.GetRequiredService<IOptions<EmailSettings>>().Value;
            var emailSender = scope.ServiceProvider.GetRequiredService<IEmailSender>();
            if (emailSettings.Enabled && !emailSender.IsConfigured)
            {
                app.Logger.LogWarning(
                    "Email is Enabled but not configured. Provide Email:FromAddress and Email:Username/Password " +
                    "(via user-secrets or Email__* environment variables), or set Email:PickupDirectory for local testing.");
            }
        }

        // 5. Seed demo data
        await SeedDemoDataAsync(app);

        // 6. Configure the HTTP request pipeline
        // Treat the local Demo profile like Development (developer exception page, no HSTS).
        var isDevLike = app.Environment.IsDevelopment() || app.Environment.IsEnvironment("Demo");
        if (!isDevLike)
        {
            app.UseExceptionHandler("/Error");
            app.UseHsts();
        }
        app.UseHttpsRedirection();
        // Voice notes are OB evidence: require sign-in, and a guard-only user may fetch only notes on entries
        // they reported or are assigned to (same rule as GuardIncidentScope). Runs before static files.
        // /uploads contains shift photos and OB voice notes. Require authentication for the whole tree.
        // Audio keeps the tighter guard/client scope rules; attendance photos are Admin/Supervisor
        // (or the owning guard, matched by filename prefix "guard_{username}_").
        app.Use(async (ctx, next) =>
        {
            if (ctx.Request.Path.StartsWithSegments("/uploads", StringComparison.OrdinalIgnoreCase))
            {
                // Company logos are shown on the public company page and its sign-in.
                // Property logos are shown on the public property sign-in page (/nanosec/{company}/{property}).
                if (ctx.Request.Path.StartsWithSegments("/uploads/company-logos", StringComparison.OrdinalIgnoreCase)
                    || ctx.Request.Path.StartsWithSegments("/uploads/properties", StringComparison.OrdinalIgnoreCase))
                {
                    await next();
                    return;
                }
                var auth = await Microsoft.AspNetCore.Authentication.AuthenticationHttpContextExtensions.AuthenticateAsync(ctx);
                if (!auth.Succeeded || auth.Principal == null) { ctx.Response.StatusCode = StatusCodes.Status401Unauthorized; return; }
                ctx.User = auth.Principal;

                if (ctx.Request.Path.StartsWithSegments("/uploads/audio", StringComparison.OrdinalIgnoreCase))
                {
                    if (GuardIncidentScope.IsClientOnly(ctx.User)) { ctx.Response.StatusCode = StatusCodes.Status404NotFound; return; }
                    if (GuardIncidentScope.IsGuardOnly(ctx.User))
                    {
                        var db = ctx.RequestServices.GetRequiredService<Security_firm_projectContext>();
                        var rel = "uploads/audio/" + Path.GetFileName(ctx.Request.Path.Value ?? "");
                        var keys = await GuardIncidentScope.KeysAsync(db, ctx.User);
                        var ok = await GuardIncidentScope.Visible(db.DigitalOB, keys).AnyAsync(d => d.VoiceNotePath == rel || d.VoiceNotePath == "/" + rel);
                        if (!ok) { ctx.Response.StatusCode = StatusCodes.Status404NotFound; return; }
                    }
                }
                else if (ctx.Request.Path.StartsWithSegments("/uploads/patrol", StringComparison.OrdinalIgnoreCase))
                {
                    // Patrol checkpoint photos: admins and supervisors only.
                    if (GuardIncidentScope.IsClientOnly(ctx.User) || GuardIncidentScope.IsGuardOnly(ctx.User)) { ctx.Response.StatusCode = StatusCodes.Status404NotFound; return; }
                }
                else if (ctx.Request.Path.StartsWithSegments("/uploads/attendance", StringComparison.OrdinalIgnoreCase))
                {
                    // Clients must not pull shift verification photos. Guards may only fetch their own.
                    if (GuardIncidentScope.IsClientOnly(ctx.User)) { ctx.Response.StatusCode = StatusCodes.Status404NotFound; return; }
                    if (GuardIncidentScope.IsGuardOnly(ctx.User))
                    {
                        var file = Path.GetFileName(ctx.Request.Path.Value ?? "");
                        var uname = ctx.User.FindFirst("Username")?.Value
                            ?? ctx.User.Identity?.Name
                            ?? string.Empty;
                        var allowed = !string.IsNullOrEmpty(uname)
                            && file.StartsWith("guard_" + uname + "_", StringComparison.OrdinalIgnoreCase);
                        if (!allowed) { ctx.Response.StatusCode = StatusCodes.Status404NotFound; return; }
                    }
                    else if (!ctx.User.IsInRole("SuperAdmin"))
                    {
                        // Guard photos: staff see check-in photos of their own company only (property's company, else the guard's).
                        var file = Path.GetFileName(ctx.Request.Path.Value ?? "");
                        var myOrg = OpsAccess.OrgId(ctx.User);
                        var db = ctx.RequestServices.GetRequiredService<Security_firm_projectContext>();
                        var p1 = "/uploads/attendance/" + file;
                        var p2 = "uploads/attendance/" + file;
                        var row = await db.Attendance.IgnoreQueryFilters().AsNoTracking()
                            .Where(a => a.PhotoPath == p1 || a.PhotoPath == p2 || a.CheckOutPhotoPath == p1 || a.CheckOutPhotoPath == p2)
                            .Select(a => new { a.GuardId, PropOrg = a.Property != null ? (int?)a.Property.OrganizationId : null })
                            .FirstOrDefaultAsync();
                        int? photoOrg = row?.PropOrg;
                        if (row != null && photoOrg == null)
                            photoOrg = await db.Users.IgnoreQueryFilters().AsNoTracking()
                                .Where(u => u.Role == "Guard" && u.Username == row.GuardId).Select(u => u.OrganizationId).FirstOrDefaultAsync();
                        if (myOrg <= 0 || photoOrg == null || photoOrg != myOrg) { ctx.Response.StatusCode = StatusCodes.Status404NotFound; return; }
                    }
                }
            }
            await next();
        });
        // Resolution proof photos are private: never served as static files, only via
        // /Incidents/Verify?handler=Photo (checks the viewer can see the incident).
        app.Use(async (ctx, next) =>
        {
            // Guard photos: registered guard photos are served only through access-checked routes (GuardPhotosController, property portal).
            if (ctx.Request.Path.StartsWithSegments(IncidentVerification.PhotoWebDir, StringComparison.OrdinalIgnoreCase)
                || ctx.Request.Path.StartsWithSegments(GuardProfilePhotos.WebDir, StringComparison.OrdinalIgnoreCase))
            {
                ctx.Response.StatusCode = StatusCodes.Status404NotFound;
                return;
            }
            await next();
        });
        app.Use(async (ctx, next) =>
        {
            if (ctx.Request.Path.Equals("/sw.js", StringComparison.OrdinalIgnoreCase))
                ctx.Response.Headers.CacheControl = "no-cache";
            await next();
        });
        var staticTypes = new Microsoft.AspNetCore.StaticFiles.FileExtensionContentTypeProvider();
        staticTypes.Mappings[".webmanifest"] = "application/manifest+json";
        // Prefixed guard addresses (/nanosec/{company}/Guard/..., and the same with a property)
        // are rewritten here so static files and Razor Pages see the original /Guard or /css path.
        app.Use(GuardSlugMiddleware.RewritePrefixedAsync);
        app.UseStaticFiles(new StaticFileOptions { ContentTypeProvider = staticTypes });
        // Canonical /uploads tree — always the project wwwroot/uploads, even when the
        // process ContentRoot is bin/Debug/netX.0 (see UploadStorage).
        var uploadsRoot = app.Services.GetRequiredService<IUploadStorage>().UploadsRoot;
        app.UseStaticFiles(new StaticFileOptions
        {
            FileProvider = new PhysicalFileProvider(uploadsRoot),
            RequestPath = "/uploads"
        });
        app.Logger.LogInformation("Serving /uploads from {UploadsRoot}", uploadsRoot);
        app.Use(async (ctx, next) =>
        {
            var path = ctx.Request.Path.Value;
            if (!string.IsNullOrEmpty(path) && path.Length > 1 && path.EndsWith('/'))
                ctx.Request.Path = path.TrimEnd('/');
            await next();
        });
        app.UseRouting();
        app.UseAuthentication();
        // Old unprefixed /Guard/... bookmarks go to the slugged address instead of 404.
        app.Use(GuardSlugMiddleware.RedirectBareAsync);
        app.UseAuthorization();
        // Site managers: block pages and posts their supervisor did not tick (server-side, whatever the UI shows).
        app.Use(SiteManagers.GateAsync);
        // Force password change: signed-in users with MustChangePassword claim may only hit ChangePassword / Logout.
        app.Use(async (ctx, next) =>
        {
            if (ctx.User?.Identity?.IsAuthenticated == true &&
                ctx.User.HasClaim("MustChangePassword", "true"))
            {
                var path = ctx.Request.Path.Value ?? "";
                var ok =
                    path.Equals("/Account/ChangePassword", StringComparison.OrdinalIgnoreCase) ||
                    path.Equals("/Account/Logout", StringComparison.OrdinalIgnoreCase) ||
                    path.Equals("/Logout", StringComparison.OrdinalIgnoreCase) ||
                    path.EndsWith("/logout", StringComparison.OrdinalIgnoreCase);
                if (!ok)
                {
                    ctx.Response.Redirect("/Account/ChangePassword");
                    return;
                }
            }
            await next();
        });

        // NAN-38: a signed-in client without a property portal session (older cookie) that opens an old /Client/* page is sent to
        // their branded property page. Register and SetPassword (emailed links, anonymous) are not touched.
        app.Use(async (ctx, next) =>
        {
            if (ctx.User?.Identity?.IsAuthenticated == true && ctx.User.IsInRole("Client") && PropertyPortal.PortalSessionSlug(ctx.User) == null
                && ctx.Request.Path.StartsWithSegments("/Client", StringComparison.OrdinalIgnoreCase)
                && !ctx.Request.Path.StartsWithSegments("/Client/Register", StringComparison.OrdinalIgnoreCase)
                && !ctx.Request.Path.StartsWithSegments("/Client/SetPassword", StringComparison.OrdinalIgnoreCase))
            {
                var db = ctx.RequestServices.GetRequiredService<Security_firm_projectContext>();
                ctx.Response.Redirect(await BrandedEntry.ForUserIdAsync(db, PropertyPortal.UserId(ctx.User)));
                return;
            }
            await next();
        });

        // Property portal sessions (signed in at /nanosec/{company}/{property}) are locked to that property's pages.
        // Normal sign-ins carry no portal claim and are not affected. Full staff access needs a normal sign-in.
        // A portal session without a company claim was opened before the 3-level addresses existed: it is signed out
        // (fail closed) and sent to the old /p/{slug} address, which redirects to the new sign-in page.
        app.Use(async (ctx, next) =>
        {
            var portalSlug = PropertyPortal.PortalSessionSlug(ctx.User);
            if (portalSlug != null)
            {
                var portalCompany = PropertyPortal.PortalSessionCompany(ctx.User);
                if (portalCompany == null)
                {
                    await Microsoft.AspNetCore.Authentication.AuthenticationHttpContextExtensions.SignOutAsync(ctx);
                    ctx.Response.Redirect("/p/" + Uri.EscapeDataString(portalSlug));
                    return;
                }
                if (!PropertyPortal.IsAllowedInPortalSession(ctx.Request.Path, portalCompany, portalSlug, ctx.User.IsInRole("Client")))
                {
                    ctx.Response.Redirect(PropertyPortal.DashboardUrl(portalCompany, portalSlug));
                    return;
                }
            }
            await next();
        });

        // NAN-24: a disabled account cannot keep using a session opened before it was disabled.
        app.Use(async (ctx, next) =>
        {
            if (ctx.User?.Identity?.IsAuthenticated == true
                && int.TryParse(ctx.User.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)?.Value, out var signedInUserId) && signedInUserId > 0
                && !(ctx.Request.Path.Value ?? "").Equals("/Account/Logout", StringComparison.OrdinalIgnoreCase))
            {
                var db = ctx.RequestServices.GetRequiredService<Security_firm_projectContext>();
                var disabled = await db.Users.IgnoreQueryFilters().AsNoTracking()
                    .Where(u => u.Id == signedInUserId).Select(u => u.IsDisabled).FirstOrDefaultAsync();
                if (disabled)
                {
                    await Microsoft.AspNetCore.Authentication.AuthenticationHttpContextExtensions.SignOutAsync(ctx);
                    ctx.Response.Redirect(LoginPortals.ChooserPath);
                    return;
                }
            }
            await next();
        });

        // A suspended or deactivated company cannot keep using a session that was opened while it was active.
        app.Use(async (ctx, next) =>
        {
            if (ctx.User?.Identity?.IsAuthenticated == true && !ctx.User.IsInRole("SuperAdmin"))
            {
                var path = ctx.Request.Path.Value ?? "";
                // Company pages (/nanosec, /nanosec/{company}, .../guard, .../login, /nanosec/guard) stay reachable so the
                // company's closed notice can be shown. Property portal pages (/nanosec/{company}/{property}/...) are NOT
                // exempt: a suspended company's portal session is signed out there like on any other page.
                var segs = path.Trim('/').Split('/', StringSplitOptions.RemoveEmptyEntries);
                var onCompanyPage = path.StartsWith("/org/", StringComparison.OrdinalIgnoreCase)
                    || (segs.Length >= 1 && segs[0].Equals("nanosec", StringComparison.OrdinalIgnoreCase)
                        && (segs.Length <= 2
                            || (segs.Length == 3 && (segs[2].Equals("guard", StringComparison.OrdinalIgnoreCase) || segs[2].Equals("login", StringComparison.OrdinalIgnoreCase)))));
                var signingOut = path.Equals("/Account/Logout", StringComparison.OrdinalIgnoreCase)
                    || path.Equals("/Logout", StringComparison.OrdinalIgnoreCase);
                if (!onCompanyPage && !signingOut
                    && int.TryParse(ctx.User.FindFirst("OrganizationId")?.Value, out var orgId) && orgId > 0)
                {
                    var db = ctx.RequestServices.GetRequiredService<Security_firm_projectContext>();
                    var org = await db.Organizations.AsNoTracking()
                        .Where(o => o.Id == orgId)
                        .Select(o => new { o.AccountStatus, o.Slug })
                        .FirstOrDefaultAsync();
                    if (org != null && org.AccountStatus != OrganizationAccountStatus.Active)
                    {
                        await Microsoft.AspNetCore.Authentication.AuthenticationHttpContextExtensions.SignOutAsync(ctx);
                        var target = string.IsNullOrEmpty(org.Slug) ? "/portal" : CompanyUrls.Login(org.Slug);
                        ctx.Response.Redirect(target);
                        return;
                    }
                }
            }
            await next();
        });

        app.MapControllers();
        app.MapRazorPages();
        app.Run();
        // Demo data seeder
        static async Task SeedDemoDataAsync(WebApplication app)
        {
            using var scope = app.Services.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<Security_firm_projectContext>();

            // Ensure DB schema is up-to-date with migrations before seeding.
            try { await db.Database.MigrateAsync(); }
            catch (Exception ex)
            {
                app.Logger.LogCritical(ex, "Database update failed. The site will not start until the database can be migrated.");
                throw;
            }

            try
            {
                var perms = scope.ServiceProvider.GetRequiredService<IPermissionService>();
                await perms.EnsureDefaultsForAllOrgsAsync();
            }
            catch { /* never block startup if permissions seed fails */ }

            // Keep UserOrganizations in sync with DB even when demo seed is disabled,
            // so any remaining in-memory lookups see real tenant staff (Annex org, etc.).
            try
            {
                var dbUsers = await db.Users.Where(u => u.OrganizationId.HasValue).ToListAsync();
                foreach (var u in dbUsers)
                {
                    if (!string.IsNullOrEmpty(u.Email))
                        Security_firm_project.Controllers.AccountController.UserOrganizations[u.Email] = u.OrganizationId!.Value;
                    if (!string.IsNullOrEmpty(u.Username))
                        Security_firm_project.Controllers.AccountController.UserOrganizations[u.Username] = u.OrganizationId!.Value;
                }
            }
            catch { }

            // SEED_DEMO_DATA_DISABLED: local wipe — do not refill properties/attendance/OB/audit on startup
#if SEED_DEMO_DATA
            try
            {
                var isacaAdmin = await db.Users.FirstOrDefaultAsync(u => u.Email == "adminisaca@gmail.com" || u.Username == "isacaadmin");
                if (isacaAdmin != null)
                {
                    if (isacaAdmin.Username == null) isacaAdmin.Username = "isacaadmin";
                    if (isacaAdmin.OrganizationId == null) isacaAdmin.OrganizationId = 1;
                    await db.SaveChangesAsync();
                }

                var dbUsers = await db.Users.Where(u => u.OrganizationId.HasValue).ToListAsync();
                foreach (var u in dbUsers)
                {
                    if (!string.IsNullOrEmpty(u.Email))
                        Security_firm_project.Controllers.AccountController.UserOrganizations[u.Email] = u.OrganizationId!.Value;
                    if (!string.IsNullOrEmpty(u.Username))
                        Security_firm_project.Controllers.AccountController.UserOrganizations[u.Username] = u.OrganizationId!.Value;
                }
            }
            catch { }
            // The old dev-only sample sites were seeded here with no organisation. A property now always belongs to an
            // organisation (and is the site), so no sample properties are seeded; create them from the Ops portal.

            var properties = await db.Properties.IgnoreQueryFilters().ToListAsync();
            var nairobiAnnex = properties.FirstOrDefault(s => s.Name == "Nairobi Annex");
            var streetPlaza = properties.FirstOrDefault(s => s.Name == "Street Plaza");

            //  2. Guard Attendance
            if (!await db.Attendance.AnyAsync() && nairobiAnnex != null)
            {
                var now = DateTime.UtcNow;
                db.Attendance.AddRange(
                    new Attendance { GuardId = "guard@security.com", PropertyId = nairobiAnnex.Id, Latitude = nairobiAnnex.Latitude + 0.0001, Longitude = nairobiAnnex.Longitude + 0.0001, Timestamp = now.AddHours(-1), IsWithinGeofence = true },
                    new Attendance { GuardId = "guard1@security.com", PropertyId = nairobiAnnex.Id, Latitude = nairobiAnnex.Latitude - 0.0001, Longitude = nairobiAnnex.Longitude - 0.0001, Timestamp = now.AddHours(-2), IsWithinGeofence = true }
                );
                await db.SaveChangesAsync();
            }

            //  3. Digital OB Entries 
            if (!await db.DigitalOB.AnyAsync() && nairobiAnnex != null && streetPlaza != null)
            {
                var now = DateTime.UtcNow;
                db.DigitalOB.AddRange(
                    new DigitalOB { GuardId = "guard@security.com", PropertyId = nairobiAnnex.Id, IncidentType = "Security Breach", Priority = "High", Timestamp = now.AddHours(-2), Description = "Unknown vehicle near perimeter gate 3. Plate noted and reported to management." },
                    new DigitalOB { GuardId = "guard1@security.com", PropertyId = nairobiAnnex.Id, IncidentType = "Routine Log", Priority = "Low", Timestamp = now.AddHours(-3), Description = "End of shift handover complete. All sections secured. No incidents." },
                    new DigitalOB { GuardId = "guard2@security.com", PropertyId = nairobiAnnex.Id, IncidentType = "Visitor", Priority = "Low", Timestamp = now.AddHours(-4), Description = "Authorised client visit — ID verified. Visitor signed out at 14:30." },
                    new DigitalOB { GuardId = "guard3@security.com", PropertyId = streetPlaza.Id, IncidentType = "Maintenance", Priority = "Medium", Timestamp = now.AddHours(-1), Description = "CCTV at north entrance offline. IT notified. Manual patrol increased." },
                    new DigitalOB { GuardId = "guard4@security.com", PropertyId = streetPlaza.Id, IncidentType = "Security Breach", Priority = "Critical", Timestamp = now.AddMinutes(-90), Description = "Attempted forced entry at warehouse loading bay. Police notified. Area secured." },
                    new DigitalOB { GuardId = "guard5@security.com", PropertyId = streetPlaza.Id, IncidentType = "Routine Log", Priority = "Low", Timestamp = now.AddHours(-6), Description = "Perimeter check completed. All gates locked. Lights operational." },
                    new DigitalOB { GuardId = "guard6@security.com", PropertyId = nairobiAnnex.Id, IncidentType = "Visitor", Priority = "Low", Timestamp = now.AddHours(-5), Description = "Delivery personnel escorted to receiving bay. Packages logged." },
                    new DigitalOB { GuardId = "guard7@security.com", PropertyId = nairobiAnnex.Id, IncidentType = "Routine Log", Priority = "Low", Timestamp = now.AddHours(-2), Description = "South gate patrol completed. No suspicious activity observed." },
                    new DigitalOB { GuardId = "guard8@security.com", PropertyId = streetPlaza.Id, IncidentType = "Maintenance", Priority = "Medium", Timestamp = now.AddHours(-3), Description = "Faulty access card reader at west entrance reported to facilities team." },
                    new DigitalOB { GuardId = "guard9@security.com", PropertyId = streetPlaza.Id, IncidentType = "Security Breach", Priority = "High", Timestamp = now.AddHours(-1), Description = "Unauthorized person found in restricted zone. Escorted out. Incident report filed." }
                );
                await db.SaveChangesAsync();
            }

            //  4. Initial Security Authentication Logs 
            if (!await db.AuditLogs.AnyAsync(a => a.Category == "Security"))
            {
                var now = DateTime.UtcNow;
                db.AuditLogs.AddRange(
                    new AuditLog { Timestamp = now.AddHours(-1), Actor = "admin@security.com", Category = "Security", Action = "User Login", Detail = "Credential: admin@security.com | Role: Admin | Login Type: Staff Credentials | IP: 192.168.1.10", Status = "Success" },
                    new AuditLog { Timestamp = now.AddHours(-2), Actor = "guard@security.com", Category = "Security", Action = "Guard Login", Detail = "Credential: guard@security.com | Role: Guard | Phone: +254700000001 | IP: 197.232.14.8", Status = "Success" },
                    new AuditLog { Timestamp = now.AddHours(-3), Actor = "supervisor@security.com", Category = "Security", Action = "User Login", Detail = "Credential: supervisor@security.com | Role: Supervisor | Login Type: Staff Credentials | IP: 192.168.1.25", Status = "Success" },
                    new AuditLog { Timestamp = now.AddHours(-4), Actor = "admin_temp@unknown.net", Category = "Security", Action = "Failed Login Attempt", Detail = "Attempted Credential: 'admin_temp@unknown.net' | Method: Staff Login | IP: 45.33.32.156 | Reason: Invalid email or password", Status = "Failed" },
                    new AuditLog { Timestamp = now.AddHours(-5), Actor = "unauthorized_guard", Category = "Security", Action = "Failed Guard Login", Detail = "Attempted Credential: 'unauthorized_guard' | Phone: '+254799999999' | Method: Guard Login | IP: 102.134.42.10 | Reason: Invalid guard username or phone number", Status = "Failed" },
                    new AuditLog { Timestamp = now.AddHours(-6), Actor = "client@acme.com", Category = "Security", Action = "User Login", Detail = "Credential: client@acme.com | Role: Client | Login Type: Staff Credentials | IP: 196.201.214.5", Status = "Success" },
                    new AuditLog { Timestamp = now.AddHours(-7), Actor = "admin@security.com", Category = "Security", Action = "User Logout", Detail = "Credential: admin@security.com | Role: Admin | IP: 192.168.1.10", Status = "Success" }
                );
                await db.SaveChangesAsync();
            }
#else
            // Default build: demo seeding is not compiled in, so startup can never refill
            // properties/attendance/OB/audit. Define SEED_DEMO_DATA to re-enable the restorer.
            return;
#endif
        }
    }
}

