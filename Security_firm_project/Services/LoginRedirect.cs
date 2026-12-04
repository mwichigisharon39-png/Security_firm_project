using System.Text.Json;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Security_firm_project.Data;
using Security_firm_project.Models;

namespace Security_firm_project.Services
{
    /// <summary>
    /// NAN-24: a valid account used the wrong sign-in page. Only AFTER its details were verified, it is sent (not signed in)
    /// to its own sign-in page with the identifier filled in and a notice. Several verified accounts get a list (/nanosec/choose).
    /// Wrong, unknown, disabled or locked details never reach this class, so nothing here can reveal whether an account exists.
    /// </summary>
    public static class LoginRedirect
    {
        public const string PrefillKey = "LoginPrefill";
        public const string NoticeKey = "LoginNotice";
        public const string ChoicesKey = "LoginChoices";
        public const string ChoosePath = "/nanosec/choose";

        /// <summary>Shown once the account is locked (Sharon, t220u). Attempts before the lock keep the page's generic error.</summary>
        public const string LockedMessage = "Too many failed attempts. Please try again later.";

        public sealed record Destination(string Url, string Label, string? OrgName, string? LogoPath, string Prefill, string Notice);

        public sealed record Choice(string Label, string? OrgName, string? LogoPath, string Token);

        private static string Pick(string? typed, params string?[] own)
        {
            var t = (typed ?? "").Trim();
            if (t.Length > 0 && own.Any(o => string.Equals(o, t, StringComparison.OrdinalIgnoreCase))) return t;
            return own.FirstOrDefault(o => !string.IsNullOrWhiteSpace(o)) ?? "";
        }

        /// <summary>The sign-in page this account must use, the value to fill in, and the notice to show there.</summary>
        public static async Task<Destination> ForAsync(Security_firm_projectContext db, User user, string? typed)
        {
            var role = user.Role ?? string.Empty;
            bool Is(string r) => string.Equals(role, r, StringComparison.OrdinalIgnoreCase);
            var staffId = Pick(typed, user.Email, user.Username);

            if (Is("SuperAdmin"))
                return new Destination(CompanyUrls.SuperAdminLogin, "Nanosec super admin sign-in", null, null, staffId,
                    "This account signs in at a different page. We filled in your email. Enter your password again here.");

            var org = user.OrganizationId is int oid
                ? await db.Organizations.IgnoreQueryFilters().AsNoTracking().FirstOrDefaultAsync(o => o.Id == oid)
                : null;
            var hasSlug = org != null && !string.IsNullOrEmpty(org.Slug);

            if (Is("OpsAdmin"))
            {
                if (hasSlug)
                    return new Destination(CompanyUrls.Login(org!.Slug), $"{org.Name} operations sign-in", org.Name, org.LogoPath, staffId,
                        $"Use the {org.Name} operations sign-in. We filled in your email. Enter your password again to sign in.");
                return Portal(LoginPortals.Ops, staffId, "username");
            }

            if (Is("Admin") || Is("Office"))
                return Portal(LoginPortals.Staff, staffId, "username");

            var guardId = Pick(typed, user.WorkId, user.Username, user.Email);

            // Guard, supervisor, client, property admin: their one property page when it can be worked out.
            if (hasSlug)
            {
                var open = db.Properties.IgnoreQueryFilters().AsNoTracking()
                    .Where(p => p.OrganizationId == org!.Id && p.IsActive && p.IsLoginEnabled && p.Slug != null)
                    .OrderBy(p => p.Name);
                List<Property> props;
                if (Is("Guard"))
                    props = await open.Where(p => p.Id == user.AssignedPropertyId).Take(2).ToListAsync();
                else if (Is("Supervisor"))
                {
                    props = new List<Property>();
                    foreach (var p in await open.ToListAsync())
                    {
                        if (await SupervisorScope.CoversPropertyAsync(db, user, p)) props.Add(p);
                        if (props.Count > 1) break;
                    }
                }
                else if (Is("Client"))
                    props = await open.Where(p => p.ClientUserId == user.Id).Take(2).ToListAsync();
                else
                    props = await open.Where(p => db.PropertyAdmins.IgnoreQueryFilters().Any(a => a.PropertyId == p.Id && a.UserId == user.Id))
                        .Take(2).ToListAsync();

                // NAN12: several properties (a supervisor covering more than one, a client owning more than one) used to fall through
                // to the old /supervisor/login and /client/login addresses, which end on /nanosec. Use the first property's page;
                // the property switcher is there after sign-in.
                if (props.Count >= 1)
                {
                    var p = props[0];
                    var isGuard = Is("Guard");
                    return new Destination(PropertyPortal.Url(org!.Slug, p.Slug!), $"{p.Name} sign-in ({org.Name})", org.Name, org.LogoPath,
                        isGuard ? guardId : staffId,
                        isGuard
                            ? $"Use the {p.Name} sign-in at {org.Name}. We filled in your work ID. Enter your phone number in the password box."
                            : $"Use the {p.Name} sign-in at {org.Name}. We filled in your username. Enter your password again to sign in.");
                }

                if (Is("Guard"))
                    return new Destination(CompanyUrls.GuardLogin(org!.Slug), $"{org.Name} guard sign-in", org.Name, org.LogoPath, guardId,
                        $"Use the {org.Name} guard sign-in. We filled in your work ID. Enter your phone number again to sign in.");
            }

            var portal = LoginPortals.ForRole(role);
            return Portal(portal, Is("Guard") ? Pick(typed, user.Username, user.Email) : staffId, "username", org);
        }

        private static Destination Portal(LoginPortals.Portal portal, string prefill, string what, Organization? org = null) =>
            new(portal.Path, $"{portal.Title} login", org?.Name, org?.LogoPath, prefill,
                $"Use the {portal.Title} login. We filled in your {what}. Enter your password again to sign in.");

        /// <summary>
        /// Sends verified accounts that do not belong on this page to their own sign-in page (prefilled, NOT signed in) and audits
        /// "Wrong Page Login" per account. One destination: straight there. Several: the /nanosec/choose list.
        /// </summary>
        public static async Task<IActionResult> SendAsync(Controller c, Security_firm_projectContext db, IReadOnlyList<User> users, string typed,
            string triedPage, string auditAction = "Wrong Page Login", string auditStatus = "Failed")
        {
            var list = new List<(User U, Destination D)>();
            foreach (var u in users)
            {
                var d = await ForAsync(db, u, typed);
                if (!list.Any(x => x.D.Url == d.Url && string.Equals(x.D.Prefill, d.Prefill, StringComparison.OrdinalIgnoreCase)))
                    list.Add((u, d));
            }

            var ip = ClientIp(c.HttpContext);
            foreach (var (u, d) in list)
                AuditTrail.Add(db, AuditTrail.Security, auditAction, u.Username ?? u.Email ?? typed,
                    $"Credential: {typed} | Role: {u.Role} | Tried: {triedPage} | Sent to: {d.Label} | Not signed in | IP: {ip}",
                    auditStatus, u.OrganizationId);
            try { await db.SaveChangesAsync(); } catch { /* audit must never block sign-in */ }

            if (list.Count == 1)
            {
                c.TempData[PrefillKey] = list[0].D.Prefill;
                c.TempData[NoticeKey] = list[0].D.Notice;
                return c.Redirect(list[0].D.Url);
            }

            var protector = Protector(c.HttpContext);
            var choices = list.Select(x => new Choice(x.D.Label, x.D.OrgName, x.D.LogoPath,
                protector.Protect(JsonSerializer.Serialize(x.D), TimeSpan.FromMinutes(5)))).ToList();
            c.TempData[ChoicesKey] = JsonSerializer.Serialize(choices);
            return c.Redirect(ChoosePath);
        }

        /// <summary>Reads a choice link from /nanosec/choose. Null when it is expired or tampered with.</summary>
        public static Destination? OpenChoice(HttpContext ctx, string? token)
        {
            if (string.IsNullOrWhiteSpace(token)) return null;
            try
            {
                var d = JsonSerializer.Deserialize<Destination>(Protector(ctx).Unprotect(token));
                return d != null && d.Url.StartsWith("/", StringComparison.Ordinal) && !d.Url.StartsWith("//", StringComparison.Ordinal) ? d : null;
            }
            catch { return null; }
        }

        private static ITimeLimitedDataProtector Protector(HttpContext ctx) =>
            ctx.RequestServices.GetRequiredService<IDataProtectionProvider>().CreateProtector("Nanosec.LoginRedirect.Choice.v1").ToTimeLimitedDataProtector();

        /// <summary>Audits accounts this attempt locked: "Account Locked" with the account's company.</summary>
        public static async Task AuditLocksAsync(Controller c, Security_firm_projectContext db, LoginCheck check, string page)
        {
            if (check.NewlyLocked.Count == 0) return;
            var ip = ClientIp(c.HttpContext);
            foreach (var u in check.NewlyLocked)
                AuditTrail.Add(db, AuditTrail.Security, "Account Locked", u.Username ?? u.Email ?? "unknown",
                    $"{u.Role} locked after too many failed sign-in attempts | Until: {u.LockoutEndUtc?.AddHours(3):dd MMM HH:mm} EAT | Page: {page} | IP: {ip}",
                    "Failed", u.OrganizationId);
            try { await db.SaveChangesAsync(); } catch { }
        }

        /// <summary>Puts the prefill value and notice from a redirect on the sign-in page's ViewBag.</summary>
        public static void ApplyTo(Controller c)
        {
            if (c.TempData[PrefillKey] is string pf && pf.Length > 0) c.ViewBag.Prefill = pf;
            if (c.TempData[NoticeKey] is string n && n.Length > 0) c.ViewBag.LoginNotice = n;
        }

        public static string ClientIp(HttpContext ctx)
        {
            var forwarded = ctx.Request.Headers["X-Forwarded-For"].FirstOrDefault();
            if (!string.IsNullOrEmpty(forwarded)) return forwarded.Split(',')[0].Trim();
            return ctx.Connection.RemoteIpAddress?.ToString() ?? "127.0.0.1";
        }
    }
}
