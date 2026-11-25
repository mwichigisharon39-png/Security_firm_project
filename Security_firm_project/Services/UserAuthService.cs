using Microsoft.EntityFrameworkCore;
using Microsoft.AspNetCore.Identity;
using Security_firm_project.Data;
using Security_firm_project.Models;
using Security_firm_project.Controllers;
using System.Threading.Tasks;
using System.Linq;
using System.Collections.Concurrent;

namespace Security_firm_project.Services
{
    public class UserAuthService : IUserAuthService
    {
        private readonly Security_firm_projectContext _context;
        private readonly PasswordHasher<User> _passwordHasher;
        private readonly IConfiguration? _config;

        public UserAuthService(Security_firm_projectContext context)
        {
            _context = context;
            _passwordHasher = new PasswordHasher<User>();
        }

        [ActivatorUtilitiesConstructor]
        public UserAuthService(Security_firm_projectContext context, IConfiguration config) : this(context)
        {
            _config = config;
        }

        public static string NormalizePhoneNumber(string? phone)
        {
            if (string.IsNullOrWhiteSpace(phone)) return string.Empty;
            var digits = new string(phone.Where(char.IsDigit).ToArray());
            if (digits.StartsWith("254") && digits.Length == 12)
                digits = "0" + digits.Substring(3);
            return digits;
        }

        public async Task<User?> ValidateGuardAsync(string username, string phoneNumber)
        {
            if (string.IsNullOrWhiteSpace(username) || string.IsNullOrWhiteSpace(phoneNumber))
                return null;

            var uNameClean = username.Trim().ToLower();
            var phoneClean = NormalizePhoneNumber(phoneNumber);
            var guardKey = uNameClean.Contains("@") ? uNameClean.Split('@')[0] : uNameClean;

            // 1. Search existing user in DB
            var dbUser = await _context.Users.FirstOrDefaultAsync(u =>
                u.Role == "Guard" && (
                    (u.Username != null && u.Username.ToLower() == uNameClean) ||
                    (u.Username != null && u.Username.ToLower() == guardKey) ||
                    (u.Email != null && u.Email.ToLower() == uNameClean) ||
                    (u.Email != null && u.Email.ToLower() == guardKey + "@security.com")
                )
            );

            if (dbUser != null && IsBlocked(dbUser))
                return null;

            if (dbUser != null)
            {
                if (!string.IsNullOrEmpty(dbUser.PhoneNumber) && NormalizePhoneNumber(dbUser.PhoneNumber) == phoneClean)
                {
                    if (dbUser.OrganizationId.HasValue && !string.IsNullOrEmpty(dbUser.Email))
                        AccountController.UserOrganizations[dbUser.Email] = dbUser.OrganizationId.Value;

                    return dbUser;
                }
            }

            // DEMO_USER_PROVISION_DISABLED: do not re-insert demo guards on login (SuperAdmin uses DB path)
            if (false)
            // 2. Check predefined demo Guards
            if (AccountData.Guards.TryGetValue(guardKey, out var guardCred) ||
                AccountData.Guards.TryGetValue(uNameClean, out guardCred))
            {
                if (NormalizePhoneNumber(guardCred.PhoneNumber) == phoneClean)
                {
                    if (dbUser == null)
                    {
                        dbUser = await _context.Users.FirstOrDefaultAsync(u => u.Email.ToLower() == guardCred.Email.ToLower());
                    }

                    if (dbUser != null)
                    {
                        dbUser.Username = guardCred.Username;
                        dbUser.PhoneNumber = guardCred.PhoneNumber;
                        if (!dbUser.OrganizationId.HasValue) dbUser.OrganizationId = 2;
                        try { await _context.SaveChangesAsync(); } catch { }
                    }
                    else
                    {
                        dbUser = new User
                        {
                            Username = guardCred.Username,
                            PhoneNumber = guardCred.PhoneNumber,
                            Email = guardCred.Email,
                            PasswordHash = _passwordHasher.HashPassword(null!, guardCred.PhoneNumber),
                            Role = "Guard",
                            AssignedProperty = guardCred.AssignedProperty,
                            Region = guardCred.Region,
                            OrganizationId = 2
                        };
                        try
                        {
                            _context.Users.Add(dbUser);
                            await _context.SaveChangesAsync();
                        }
                        catch { }
                    }

                    if (dbUser.OrganizationId.HasValue && !string.IsNullOrEmpty(dbUser.Email))
                        AccountController.UserOrganizations[dbUser.Email] = dbUser.OrganizationId.Value;

                    return dbUser;
                }
            }

            return null;
        }

        public async Task<User?> ValidateCompanyGuardAsync(int organizationId, string workId, string phoneNumber)
        {
            if (organizationId <= 0 || string.IsNullOrWhiteSpace(workId) || string.IsNullOrWhiteSpace(phoneNumber))
                return null;

            var wid = workId.Trim().ToLowerInvariant();
            var phoneClean = NormalizePhoneNumber(phoneNumber);
            if (wid.Length == 0 || phoneClean.Length == 0)
                return null;

            var suffix = "." + wid;
            var guards = await _context.Users.Where(u =>
                u.Role == "Guard"
                && u.OrganizationId == organizationId
                && ((u.WorkId != null && u.WorkId.ToLower() == wid)
                    || (u.Username != null && (u.Username.ToLower() == wid || u.Username.ToLower().EndsWith(suffix)))))
                .ToListAsync();

            var match = guards.FirstOrDefault(u => !IsBlocked(u) &&
                !string.IsNullOrEmpty(u.PhoneNumber) && NormalizePhoneNumber(u.PhoneNumber) == phoneClean);
            if (match?.OrganizationId is int orgId)
            {
                if (!string.IsNullOrEmpty(match.Email))
                    AccountController.UserOrganizations[match.Email] = orgId;
                if (!string.IsNullOrEmpty(match.Username))
                    AccountController.UserOrganizations[match.Username] = orgId;
            }
            return match;
        }

        public async Task<IReadOnlyList<GuardCompanyMatch>> FindGuardCompaniesAsync(string workId, string phoneNumber)
        {
            if (string.IsNullOrWhiteSpace(workId) || string.IsNullOrWhiteSpace(phoneNumber))
                return Array.Empty<GuardCompanyMatch>();

            var wid = workId.Trim().ToLowerInvariant();
            var phoneClean = NormalizePhoneNumber(phoneNumber);
            if (wid.Length == 0 || phoneClean.Length == 0)
                return Array.Empty<GuardCompanyMatch>();

            var suffix = "." + wid;
            var guards = await _context.Users.AsNoTracking()
                .Where(u => u.Role == "Guard"
                    && u.OrganizationId != null
                    && ((u.WorkId != null && u.WorkId.ToLower() == wid)
                        || (u.Username != null && (u.Username.ToLower() == wid || u.Username.ToLower().EndsWith(suffix)))))
                .Select(u => new { u.OrganizationId, u.PhoneNumber })
                .ToListAsync();

            var orgIds = guards
                .Where(u => !string.IsNullOrEmpty(u.PhoneNumber) && NormalizePhoneNumber(u.PhoneNumber) == phoneClean)
                .Select(u => u.OrganizationId!.Value)
                .Distinct()
                .ToList();
            if (orgIds.Count == 0)
                return Array.Empty<GuardCompanyMatch>();

            var orgs = await _context.Organizations.AsNoTracking()
                .Where(o => orgIds.Contains(o.Id))
                .Select(o => new { o.Id, o.Name, o.Slug, o.LogoPath })
                .ToListAsync();

            return orgs
                .Where(o => !string.IsNullOrWhiteSpace(o.Slug))
                .Select(o => new GuardCompanyMatch(o.Id, o.Name, o.Slug, o.LogoPath))
                .OrderBy(o => o.CompanyName)
                .ToList();
        }

        public Task<User?> ValidatePasswordAsync(string email, string password) =>
            ValidatePasswordCoreAsync(email, password);

        public async Task<User?> ValidateAsync(string email, string password)
        {
            if (string.IsNullOrWhiteSpace(email) || string.IsNullOrWhiteSpace(password))
                return null;

            // Shared portals still accept a guard username and phone in the password field.
            var guardAttempt = await ValidateGuardAsync(email, password);
            if (guardAttempt != null)
                return guardAttempt;

            return await ValidatePasswordCoreAsync(email, password);
        }

        private async Task<User?> ValidatePasswordCoreAsync(string email, string password)
        {
            if (string.IsNullOrWhiteSpace(email) || string.IsNullOrWhiteSpace(password))
                return null;

            var emailLower = email.Trim().ToLower();
            var user = await _context.Users
                .FirstOrDefaultAsync(u => u.Email.ToLower() == emailLower ||
                                         (u.Username != null && u.Username.ToLower() == emailLower) ||
                                         (emailLower == "isacaadmin" && (u.Username == "isacaadmin" || u.Email == "adminisaca@gmail.com")));

            if (user != null)
            {
                // Credential check via VerifyCredential (Identity hash or legacy plaintext). Legacy admin-created accounts
                // may still store plaintext; everything else stores an ASP.NET Identity hash.
                if (IsBlocked(user))
                {
                    _passwordHasher.VerifyHashedPassword(user, DummyHash, password); // same work as a real check
                    return null;
                }
                var auth = VerifyCredential(user, password);
                if (auth.Matched)
                {
                    if (auth.NeedsRehash)
                    {
                        user.PasswordHash = _passwordHasher.HashPassword(user, password);
                        try { await _context.SaveChangesAsync(); } catch { }
                    }
                    // Ensure OrganizationId is set in DB if missing
                    if (!user.OrganizationId.HasValue)
                    {
                        if (AccountController.UserOrganizations.TryGetValue(user.Email ?? "", out var mOrg))
                            user.OrganizationId = mOrg;
                        else if (!string.IsNullOrEmpty(user.Username) && AccountController.UserOrganizations.TryGetValue(user.Username, out mOrg))
                            user.OrganizationId = mOrg;
                        else if (emailLower.Contains("isaca"))
                            user.OrganizationId = 1;

                        if (user.OrganizationId.HasValue)
                        {
                            try { await _context.SaveChangesAsync(); } catch { }
                        }
                    }

                    // Sync OrganizationId from DB into the in-memory UserOrganizations map
                    if (user.OrganizationId.HasValue)
                    {
                        if (!string.IsNullOrEmpty(user.Email))
                            AccountController.UserOrganizations[user.Email] = user.OrganizationId.Value;
                        if (!string.IsNullOrEmpty(user.Username))
                            AccountController.UserOrganizations[user.Username] = user.OrganizationId.Value;
                    }

                    return user;
                }

                // A real account must match its own password. Never fall through to the demo
                // credentials below, or a well-known demo password would override the real one.
                return null;
            }

            // DEMO_USER_PROVISION_DISABLED: do not re-insert demo staff on login.
            // SuperAdmin (mwichigish@gmail.com) authenticates via DB PasswordHash only.
            if (false)
            // No account in the DB: allow the built-in demo credentials to provision and sign in.
            if (AccountController.Users.TryGetValue(email.Trim(), out var demoUser)
                && demoUser.Password.Equals(password, System.StringComparison.Ordinal))
            {
                int? orgId = AccountController.UserOrganizations.TryGetValue(email.Trim(), out var oid) ? oid : null;

                user = new User
                {
                    Email = email.Trim(),
                    PasswordHash = _passwordHasher.HashPassword(null!, password),
                    Role = demoUser.Role,
                    AssignedProperty = demoUser.AssignedProperty,
                    Region = demoUser.Region,
                    OrganizationId = orgId
                };
                try
                {
                    _context.Users.Add(user);
                    await _context.SaveChangesAsync();
                }
                catch
                {
                    // Ignore any parallel insert or transient error
                }

                return user;
            }

            return null;
        }

        // ---- NAN-24: sign-in check with lockout -------------------------------------------------------------

        /// <summary>A hash of a random value. Verified against when no usable account exists, so the response takes the same time.</summary>
        private static readonly string DummyHash = new PasswordHasher<User>().HashPassword(new User(), "nanosec-timing-" + Guid.NewGuid().ToString("N"));

        /// <summary>Failed attempts for identifiers with no account, so they lock exactly like a real one (no account enumeration).</summary>
        private static readonly ConcurrentDictionary<string, (int Count, DateTime FirstUtc, DateTime? LockedUntilUtc)> UnknownFailures = new(StringComparer.Ordinal);

        /// <summary>Wrong attempts before the account locks (Auth:LockoutThreshold, default 4).</summary>
        private int LockoutThreshold => Math.Max(1, _config?.GetValue<int?>("Auth:LockoutThreshold") ?? 4);

        /// <summary>How long a lock lasts (Auth:LockoutMinutes, default 15).</summary>
        private int LockoutMinutes => Math.Max(1, _config?.GetValue<int?>("Auth:LockoutMinutes") ?? 15);

        public static bool IsLockedOut(User u) => u.LockoutEndUtc.HasValue && u.LockoutEndUtc.Value > DateTime.UtcNow;

        private static bool IsBlocked(User u) => u.IsDisabled || IsLockedOut(u);

        private sealed record Candidate(User User, bool IsPassword);

        public async Task<LoginCheck> CheckPasswordAsync(string identifier, string password)
        {
            var key = (identifier ?? string.Empty).Trim().ToLowerInvariant();
            if (key.Length == 0 || string.IsNullOrEmpty(password)) return LoginCheck.Invalid;
            var cands = (await PasswordCandidatesAsync(key)).Select(u => new Candidate(u, true)).ToList();
            return await EvaluateAsync(key, cands, password);
        }

        public async Task<LoginCheck> CheckGuardAsync(int? organizationId, string workId, string phoneNumber)
        {
            var key = (workId ?? string.Empty).Trim().ToLowerInvariant();
            if (key.Length == 0 || string.IsNullOrWhiteSpace(phoneNumber)) return LoginCheck.Invalid;
            var cands = (await GuardCandidatesAsync(organizationId, key)).Select(u => new Candidate(u, false)).ToList();
            return await EvaluateAsync(key, cands, phoneNumber);
        }

        public async Task<LoginCheck> CheckAnyAsync(string identifier, string secret, int? guardOrganizationId = null)
        {
            var key = (identifier ?? string.Empty).Trim().ToLowerInvariant();
            if (key.Length == 0 || string.IsNullOrEmpty(secret)) return LoginCheck.Invalid;
            var cands = (await PasswordCandidatesAsync(key)).Select(u => new Candidate(u, true)).ToList();
            cands.AddRange((await GuardCandidatesAsync(guardOrganizationId, key)).Select(u => new Candidate(u, false)));
            return await EvaluateAsync(key, cands, secret);
        }

        private Task<List<User>> PasswordCandidatesAsync(string key) =>
            _context.Users.IgnoreQueryFilters()
                .Where(u => (u.Email != null && u.Email.ToLower() == key) || (u.Username != null && u.Username.ToLower() == key))
                .ToListAsync();

        private Task<List<User>> GuardCandidatesAsync(int? organizationId, string key)
        {
            var suffix = "." + key;
            var q = _context.Users.IgnoreQueryFilters().Where(u => u.Role == "Guard");
            q = organizationId is int oid ? q.Where(u => u.OrganizationId == oid) : q.Where(u => u.OrganizationId != null);
            return q.Where(u => (u.WorkId != null && u.WorkId.ToLower() == key)
                                || (u.Email != null && u.Email.ToLower() == key)
                                || (u.Username != null && (u.Username.ToLower() == key || u.Username.ToLower().EndsWith(suffix))))
                .ToListAsync();
        }

        /// <summary>
        /// Checks every candidate. Matching, enabled accounts of an active company are returned (counter reset).
        /// A wrong secret counts against the account; at the threshold it locks for LockoutMinutes. A locked account is
        /// refused even with the right secret. Disabled accounts and closed companies look exactly like wrong details.
        /// </summary>
        private async Task<LoginCheck> EvaluateAsync(string key, List<Candidate> cands, string secret)
        {
            var now = DateTime.UtcNow;
            if (cands.Count == 0)
            {
                _passwordHasher.VerifyHashedPassword(new User(), DummyHash, secret);
                return UnknownFailure(key, now);
            }

            var orgIds = cands.Select(c => c.User.OrganizationId).Where(o => o.HasValue).Select(o => o!.Value).Distinct().ToList();
            var closedOrgs = orgIds.Count == 0 ? new List<int>() : await _context.Organizations.IgnoreQueryFilters().AsNoTracking()
                .Where(o => orgIds.Contains(o.Id) && o.AccountStatus != OrganizationAccountStatus.Active)
                .Select(o => o.Id).ToListAsync();

            var ok = new List<User>();
            var newlyLocked = new List<User>();
            var anyLocked = false;
            var dirty = false;
            var phoneClean = NormalizePhoneNumber(secret);

            foreach (var grp in cands.GroupBy(c => c.User.Id))
            {
                var u = grp.First().User;
                if (IsLockedOut(u))
                {
                    anyLocked = true;
                    _passwordHasher.VerifyHashedPassword(u, DummyHash, secret);
                    continue;
                }

                var matched = false;
                var rehash = false;
                foreach (var c in grp)
                {
                    if (c.IsPassword)
                    {
                        var r = VerifyCredential(u, secret);
                        if (r.Matched) { matched = true; rehash |= r.NeedsRehash; }
                    }
                    else if (!string.IsNullOrEmpty(u.PhoneNumber) && phoneClean.Length > 0 && NormalizePhoneNumber(u.PhoneNumber) == phoneClean)
                    {
                        matched = true;
                    }
                }

                if (matched)
                {
                    if (u.IsDisabled || (u.OrganizationId is int o && closedOrgs.Contains(o)))
                        continue;   // same as wrong details
                    if (u.FailedLoginCount != 0 || u.LockoutEndUtc != null)
                    {
                        u.FailedLoginCount = 0;
                        u.LockoutEndUtc = null;
                        dirty = true;
                    }
                    if (rehash)
                    {
                        u.PasswordHash = _passwordHasher.HashPassword(u, secret);
                        dirty = true;
                    }
                    if (u.OrganizationId.HasValue)
                    {
                        if (!string.IsNullOrEmpty(u.Email)) AccountController.UserOrganizations[u.Email] = u.OrganizationId.Value;
                        if (!string.IsNullOrEmpty(u.Username)) AccountController.UserOrganizations[u.Username] = u.OrganizationId.Value;
                    }
                    ok.Add(u);
                }
                else if (!u.IsDisabled)
                {
                    u.FailedLoginCount++;
                    if (u.FailedLoginCount >= LockoutThreshold)
                    {
                        u.LockoutEndUtc = now.AddMinutes(LockoutMinutes);
                        u.FailedLoginCount = 0;
                        newlyLocked.Add(u);
                    }
                    dirty = true;
                }
            }

            if (dirty)
            {
                try { await _context.SaveChangesAsync(); } catch { /* a counter write must never break sign-in */ }
            }

            if (ok.Count > 0) return new LoginCheck(LoginOutcome.Ok, ok, newlyLocked);
            if (newlyLocked.Count > 0 || anyLocked) return new LoginCheck(LoginOutcome.Locked, Array.Empty<User>(), newlyLocked);
            return LoginCheck.Invalid;
        }

        private LoginCheck UnknownFailure(string key, DateTime now)
        {
            var window = TimeSpan.FromMinutes(LockoutMinutes);
            if (UnknownFailures.Count > 20000)
                foreach (var kv in UnknownFailures.Where(kv => (kv.Value.LockedUntilUtc ?? kv.Value.FirstUtc + window) < now).ToList())
                    UnknownFailures.TryRemove(kv.Key, out _);

            var e = UnknownFailures.AddOrUpdate(key,
                _ => (1, now, null),
                (_, v) => v.LockedUntilUtc > now ? v
                    : (v.LockedUntilUtc != null || now - v.FirstUtc > window) ? (1, now, null)
                    : (v.Count + 1, v.FirstUtc, null));
            if (e.LockedUntilUtc > now) return new LoginCheck(LoginOutcome.Locked, Array.Empty<User>(), Array.Empty<User>());
            if (e.Count >= LockoutThreshold)
            {
                UnknownFailures[key] = (0, now, now.Add(window));
                return new LoginCheck(LoginOutcome.Locked, Array.Empty<User>(), Array.Empty<User>());
            }
            return LoginCheck.Invalid;
        }

        private bool VerifyPassword(User user, string password)
        {
            return VerifyCredential(user, password).Matched && LooksLikeIdentityHash(user.PasswordHash);
        }

        private static bool LooksLikeIdentityHash(string? stored)
        {
            return !string.IsNullOrEmpty(stored) && stored.StartsWith("AQ", StringComparison.Ordinal);
        }

        private (bool Matched, bool NeedsRehash) VerifyCredential(User user, string password)
        {
            if (string.IsNullOrEmpty(user.PasswordHash))
                return (false, false);

            if (LooksLikeIdentityHash(user.PasswordHash))
            {
                try
                {
                    var result = _passwordHasher.VerifyHashedPassword(user, user.PasswordHash, password);
                    if (result == PasswordVerificationResult.Success)
                        return (true, false);
                    if (result == PasswordVerificationResult.SuccessRehashNeeded)
                        return (true, true);
                    return (false, false);
                }
                catch
                {
                    return (false, false);
                }
            }

            if (string.Equals(user.PasswordHash, password, StringComparison.Ordinal))
                return (true, true);

            return (false, false);
        }
    }
}

