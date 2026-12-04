using System.Security.Claims;
using Microsoft.EntityFrameworkCore;
using Security_firm_project.Data;
using Security_firm_project.Models;

namespace Security_firm_project.Services
{
    /// <summary>
    /// Site managers: a Supervisor-role account added by a supervisor, limited to some of that supervisor's properties
    /// (covering PropertySupervisors links) and to the actions the supervisor ticked. The ticked actions are stored in the
    /// existing UserPermissions table (no extra columns); Users.ReportsToUserId points at the supervisor who added them.
    /// Site managers never receive alerts (UserNotifications for them are dropped on save) and cannot add guards or managers.
    /// </summary>
    public static class SiteManagers
    {
        /// <summary>UserPermissions marker row: this account is a site manager (kept even if ReportsToUserId is cleared).</summary>
        public const string Marker = "sitemanager";
        /// <summary>UserPermissions row set when the supervisor (or Ops) removed the site manager. The account stays switched off.</summary>
        public const string RemovedKey = "sitemanager.removed";
        public const string Deny = "deny";

        public const string Guards = "sitemanager.guards";
        public const string Attendance = "sitemanager.attendance";
        public const string ObView = "sitemanager.obview";
        public const string HandoversView = "sitemanager.handovers";
        public const string PhotoChecks = "sitemanager.photochecks";
        public const string ObCreate = "sitemanager.obcreate";
        public const string HandoversReview = "sitemanager.handoverreview";
        public const string Roster = "sitemanager.roster";
        public const string Cover = "sitemanager.cover";
        public const string Patrols = "sitemanager.patrols";
        public const string Inspections = "sitemanager.inspections";
        public const string AssistCheckIn = "sitemanager.assistcheckin";

        /// <summary>DefaultOn: pre-ticked on a new site manager even though it is an "Act" item.</summary>
        public sealed record ActionDef(string Key, string Label, bool See, string? NeedsPermission, bool DefaultOn = false);

        /// <summary>The actions a supervisor can tick, in the order shown. "See" ones are pre-ticked on a new site manager.</summary>
        public static readonly ActionDef[] Actions =
        {
            new(Guards, "View guards on duty", true, null),
            new(Attendance, "View attendance", true, null),
            new(ObView, "Read the Digital OB", true, PermissionKeys.ObView),
            new(HandoversView, "See shift handovers", true, null),
            new(PhotoChecks, "See photo checks", true, null),
            new(ObCreate, "Record incidents", false, PermissionKeys.ObCreate),
            new(HandoversReview, "Accept / review handovers", false, null),
            new(Roster, "Assign shifts (roster)", false, PermissionKeys.RosterAssign),
            new(Cover, "Assign a cover guard", false, null),
            new(Patrols, "Manage patrols", false, PermissionKeys.PatrolConfigure),
            new(Inspections, "Do inspections", false, null),
            new(AssistCheckIn, "Assist guard check-in", false, null, true),
        };

        public static string LabelOf(string key) => Actions.FirstOrDefault(a => a.Key == key)?.Label ?? key;

        /// <summary>A site manager as loaded for one request.</summary>
        public sealed class Info
        {
            public int UserId { get; init; }
            public int? ReportsToUserId { get; init; }
            public string SupervisorName { get; init; } = "";
            public bool SupervisorActive { get; init; }
            public bool Removed { get; init; }
            /// <summary>Actions the manager may use now: ticked by the supervisor AND still held by the supervisor.</summary>
            public HashSet<string> Keys { get; init; } = new();
            public bool Allows(string? verdict) => verdict == null || (verdict != Deny && Keys.Contains(verdict));
        }

        // ------------------------------------------------------------------ who is a site manager

        public static async Task<bool> IsSiteManagerAsync(Security_firm_projectContext db, int userId) =>
            await db.UserPermissions.IgnoreQueryFilters().AnyAsync(p => p.UserId == userId && p.PermissionKey == Marker && p.Granted);

        public static async Task<HashSet<int>> SiteManagerIdsAsync(Security_firm_projectContext db, IEnumerable<int> userIds)
        {
            var ids = userIds.Distinct().ToList();
            if (ids.Count == 0) return new();
            var list = await db.UserPermissions.IgnoreQueryFilters().AsNoTracking()
                .Where(p => ids.Contains(p.UserId) && p.PermissionKey == Marker && p.Granted).Select(p => p.UserId).ToListAsync();
            return list.ToHashSet();
        }

        /// <summary>Loads the site manager details for a user, or null when the user is not a site manager.</summary>
        public static async Task<Info?> LoadAsync(Security_firm_projectContext db, int userId)
        {
            var rows = await db.UserPermissions.IgnoreQueryFilters().AsNoTracking().Where(p => p.UserId == userId).ToListAsync();
            if (!rows.Any(r => r.PermissionKey == Marker && r.Granted)) return null;
            var me = await db.Users.IgnoreQueryFilters().AsNoTracking().Where(u => u.Id == userId)
                .Select(u => new { u.ReportsToUserId }).FirstOrDefaultAsync();
            var ticked = rows.Where(r => r.Granted && Actions.Any(a => a.Key == r.PermissionKey)).Select(r => r.PermissionKey).ToHashSet();
            User? sup = null;
            if (me?.ReportsToUserId is int sid)
                sup = await db.Users.IgnoreQueryFilters().AsNoTracking().FirstOrDefaultAsync(u => u.Id == sid);
            var supActive = sup != null && !sup.IsDisabled && sup.Role == "Supervisor";
            if (sup != null)
            {
                // The supervisor can only pass on rights they still have.
                var supRights = await SupervisorRightsAsync(db, sup.Id);
                ticked.RemoveWhere(k => Actions.First(a => a.Key == k).NeedsPermission is string need && !supRights.Contains(need));
            }
            return new Info
            {
                UserId = userId,
                ReportsToUserId = me?.ReportsToUserId,
                SupervisorName = sup == null ? "" : Display(sup),
                SupervisorActive = supActive,
                Removed = rows.Any(r => r.PermissionKey == RemovedKey && r.Granted),
                Keys = ticked
            };
        }

        /// <summary>The signed-in supervisor's site manager details (cached per request), or null.</summary>
        public static async Task<Info?> ForPrincipalAsync(Security_firm_projectContext db, HttpContext ctx)
        {
            const string itemKey = "__siteManagerInfo";
            if (ctx.Items.TryGetValue(itemKey, out var cached)) return cached as Info;
            Info? info = null;
            if (ctx.User?.Identity?.IsAuthenticated == true && ctx.User.IsInRole("Supervisor"))
            {
                var me = await SupervisorScope.FindAsync(db, ctx.User.FindFirstValue(ClaimTypes.Name) ?? ctx.User.Identity?.Name);
                if (me != null) info = await LoadAsync(db, me.Id);
            }
            ctx.Items[itemKey] = info;
            return info;
        }

        /// <summary>Permission keys (PermissionKeys) the supervisor holds: no override row = allowed (supervisor default).</summary>
        public static async Task<HashSet<string>> SupervisorRightsAsync(Security_firm_projectContext db, int supervisorId)
        {
            var overrides = await db.UserPermissions.IgnoreQueryFilters().AsNoTracking()
                .Where(p => p.UserId == supervisorId).ToListAsync();
            var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var k in PermissionKeys.All)
            {
                var row = overrides.FirstOrDefault(o => string.Equals(o.PermissionKey, k, StringComparison.OrdinalIgnoreCase));
                if (row == null || row.Granted) set.Add(k);
            }
            return set;
        }

        /// <summary>Actions this supervisor may hand to a site manager (limited to the supervisor's own rights).</summary>
        public static async Task<List<ActionDef>> OfferedActionsAsync(Security_firm_projectContext db, int supervisorId)
        {
            var rights = await SupervisorRightsAsync(db, supervisorId);
            return Actions.Where(a => a.NeedsPermission == null || rights.Contains(a.NeedsPermission)).ToList();
        }

        /// <summary>Properties the supervisor covers (ignores tenant filters so it also works outside a request).</summary>
        public static async Task<List<Property>> SupervisorPropertiesAsync(Security_firm_projectContext db, User sup)
        {
            if (sup.OrganizationId is not int org) return new();
            var all = await db.Properties.IgnoreQueryFilters().AsNoTracking().Where(p => p.OrganizationId == org).OrderBy(p => p.Name).ToListAsync();
            var list = new List<Property>();
            foreach (var p in all)
                if (await SupervisorScope.CoversPropertyAsync(db, sup, p)) list.Add(p);
            return list;
        }

        public static async Task<List<int>> LinkedPropertyIdsAsync(Security_firm_projectContext db, int managerId) =>
            await db.PropertySupervisors.IgnoreQueryFilters().Where(x => x.SupervisorUserId == managerId).Select(x => x.PropertyId).Distinct().ToListAsync();

        public static string Display(User u) => !string.IsNullOrWhiteSpace(u.Username) ? u.Username! : (u.Email ?? $"user {u.Id}");

        // ------------------------------------------------------------------ writing a site manager

        /// <summary>
        /// Stores the ticked actions (and matching existing permission overrides) in UserPermissions. Only keys in
        /// <paramref name="offered"/> can be granted. Add/edit pages call this, then SaveChanges.
        /// </summary>
        public static async Task SetActionsAsync(Security_firm_projectContext db, int managerId, IEnumerable<string> ticked, IEnumerable<ActionDef> offered)
        {
            var allowed = offered.Select(a => a.Key).ToHashSet();
            var want = ticked.Where(allowed.Contains).ToHashSet();
            var desired = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase) { [Marker] = true };
            foreach (var a in Actions) desired[a.Key] = want.Contains(a.Key);
            // Existing permission checks ([HasPermission]) follow the ticks too; a site manager never creates users or manages properties.
            desired[PermissionKeys.UsersCreate] = false;
            desired[PermissionKeys.PropertiesManage] = false;
            desired[PermissionKeys.ClientsManage] = false;
            desired[PermissionKeys.SettingsManage] = false;
            desired[PermissionKeys.RosterAssign] = want.Contains(Roster);
            desired[PermissionKeys.PatrolConfigure] = want.Contains(Patrols);
            desired[PermissionKeys.ObView] = want.Contains(ObView) || want.Contains(ObCreate);
            desired[PermissionKeys.ObCreate] = want.Contains(ObCreate);
            desired[PermissionKeys.ReportsView] = want.Contains(Attendance);
            var rows = await db.UserPermissions.IgnoreQueryFilters().Where(p => p.UserId == managerId).ToListAsync();
            foreach (var (key, val) in desired)
            {
                var row = rows.FirstOrDefault(r => string.Equals(r.PermissionKey, key, StringComparison.OrdinalIgnoreCase));
                if (row == null) db.UserPermissions.Add(new UserPermission { UserId = managerId, PermissionKey = key, Granted = val });
                else row.Granted = val;
            }
        }

        public static async Task SetRemovedAsync(Security_firm_projectContext db, int managerId, bool removed)
        {
            var row = await db.UserPermissions.IgnoreQueryFilters().FirstOrDefaultAsync(p => p.UserId == managerId && p.PermissionKey == RemovedKey);
            if (removed && row == null) db.UserPermissions.Add(new UserPermission { UserId = managerId, PermissionKey = RemovedKey, Granted = true });
            else if (row != null) row.Granted = removed;
        }

        /// <summary>Makes the manager's covering links exactly <paramref name="propertyIds"/> (never main, never touches other supervisors).</summary>
        public static async Task<(List<int> Added, List<int> Removed)> SetPropertiesAsync(Security_firm_projectContext db, User manager, IEnumerable<int> propertyIds)
        {
            var want = propertyIds.Distinct().ToHashSet();
            var links = await db.PropertySupervisors.IgnoreQueryFilters().Where(x => x.SupervisorUserId == manager.Id).ToListAsync();
            var removed = new List<int>();
            foreach (var l in links.Where(l => !want.Contains(l.PropertyId)))
            {
                db.PropertySupervisors.Remove(l);
                removed.Add(l.PropertyId);
            }
            var added = new List<int>();
            foreach (var pid in want.Where(p => !links.Any(l => l.PropertyId == p)))
            {
                db.PropertySupervisors.Add(new PropertySupervisor { PropertyId = pid, SupervisorUserId = manager.Id, IsMain = false });
                added.Add(pid);
            }
            // A site manager must never be the legacy "main" mirror of a property.
            var mirrors = await db.Properties.IgnoreQueryFilters().Where(p => p.SupervisorUserId == manager.Id).ToListAsync();
            foreach (var p in mirrors) p.SupervisorUserId = null;
            var first = want.OrderBy(x => x).Select(x => (int?)x).FirstOrDefault();
            if (manager.AssignedPropertyId != first)
            {
                var prop = first == null ? null : await db.Properties.IgnoreQueryFilters().FirstOrDefaultAsync(p => p.Id == first.Value);
                PropertyAllocation.Set(manager, prop);
            }
            return (added, removed);
        }

        public static void Audit(Security_firm_projectContext db, User manager, string actor, string action, string detail, int? propertyId = null) =>
            AuditTrail.Add(db, "Users", action, actor, detail, "Success", manager.OrganizationId, propertyId);

        // ------------------------------------------------------------------ server-side gate

        private sealed record Rule(string Prefix, string? Get, string? Post, Dictionary<string, string?>? Handlers = null);

        private static readonly Rule[] Rules =
        {
            new("/admin", Deny, Deny),
            new("/ops", Deny, Deny),
            new("/supervisor/managers", Deny, Deny),
            new("/supervisor/securityposts", Deny, Deny),
            new("/supervisor/properties", Deny, Deny),
            new("/propertypages", Deny, Deny),
            new("/emergencyexits", Deny, Deny),
            new("/supervisor/dashboard", null, Cover, new() { ["visit"] = Inspections, ["dismisslate"] = Attendance }),
            new("/supervisor/notifications", null, null, new() { ["announce"] = Deny }),
            new("/supervisor/guards", Guards, Roster),
            new("/supervisor/guarddetails", Guards, Roster, new() { ["revealnok"] = Guards }),
            new("/supervisor/shifts", Guards, Roster),
            new("/supervisor/attendance", Attendance, Cover),
            new("/supervisor/assistcheckin", AssistCheckIn, AssistCheckIn),
            // The old company-wide supervisor check-in form: supervisors are sent to Assist check-in; a site manager may never post it.
            new("/attendancepages", AssistCheckIn, Deny),
            new("/supervisor/reports", Attendance, Attendance),
            new("/supervisor/shiftallocation", Roster, Roster),
            new("/supervisor/allocation", Roster, Roster),
            new("/roster", Roster, Roster),
            new("/supervisor/coverage", Cover, Cover),
            new("/shifts/extend", Cover, Cover),
            new("/supervisor/handovers", HandoversView, Deny),
            new("/handovers", HandoversView, HandoversReview),
            new("/supervisor/photochecks", PhotoChecks, PhotoChecks),
            new("/photochecks", PhotoChecks, PhotoChecks),
            new("/guardphotos", Guards, Deny),
            new("/supervisor/digitalob", ObView, ObCreate),
            new("/supervisor/incidents", ObView, ObCreate),
            new("/digitalobpages/create", ObCreate, ObCreate),
            new("/digitalobpages", ObView, ObCreate),
            new("/incidents", ObView, ObCreate),
            new("/supervisor/patrols", Patrols, Patrols),
            new("/patrol", Patrols, Patrols),
            new("/supervisor/inspections", Inspections, Inspections),
            new("/supervisor/bulkinspection", Inspections, Inspections),
            new("/supervisorvisitpages", Inspections, Inspections),
            new("/guard/securityposts", null, Deny),
            new("/guard/announcements", null, Deny),
        };

        private static bool Matches(string path, string prefix) =>
            path.StartsWith(prefix, StringComparison.Ordinal) && (path.Length == prefix.Length || path[prefix.Length] == '/');

        /// <summary>
        /// What a site manager needs for this request: null = always allowed, <see cref="Deny"/> = never, otherwise the action key.
        /// </summary>
        public static string? RequiredKey(string? path, string? method, string? handler)
        {
            var p = (path ?? "").ToLowerInvariant().TrimEnd('/');
            var isGet = HttpMethods.IsGet(method ?? "GET") || HttpMethods.IsHead(method ?? "GET");
            foreach (var r in Rules)
            {
                if (!Matches(p, r.Prefix)) continue;
                if (isGet) return r.Get;
                var h = (handler ?? "").Trim().ToLowerInvariant();
                if (h.Length > 0 && r.Handlers != null && r.Handlers.TryGetValue(h, out var hk)) return hk;
                return r.Post;
            }
            return null;
        }

        /// <summary>True when a site manager may open this link (GET).</summary>
        public static bool CanOpen(Info? info, string href) => info == null || info.Allows(RequiredKey(href.Split('?')[0], "GET", null));

        /// <summary>The gate rules, resolved for this manager, for the page script that greys out links and buttons.</summary>
        public static object ClientRules(Info info) => Rules.Select(r => new
        {
            p = r.Prefix,
            g = info.Allows(r.Get),
            po = info.Allows(r.Post),
            h = r.Handlers?.ToDictionary(kv => kv.Key, kv => info.Allows(kv.Value)) ?? new Dictionary<string, bool>()
        }).ToList();

        /// <summary>Middleware: blocks a site manager from pages and posts their supervisor did not tick. Runs after authorization.</summary>
        public static async Task GateAsync(HttpContext ctx, Func<Task> next)
        {
            var u = ctx.User;
            if (u?.Identity?.IsAuthenticated == true && u.IsInRole("Supervisor") && !u.IsInRole("Admin") && !u.IsInRole("OpsAdmin") && !u.IsInRole("SuperAdmin"))
            {
                var handler = ctx.Request.Query["handler"].FirstOrDefault() ?? ctx.Request.RouteValues["handler"]?.ToString();
                var verdict = RequiredKey(ctx.Request.Path.Value, ctx.Request.Method, handler);
                if (verdict != null)
                {
                    var db = ctx.RequestServices.GetRequiredService<Security_firm_projectContext>();
                    var info = await ForPrincipalAsync(db, ctx);
                    if (info != null && !info.Allows(verdict))
                    {
                        ctx.Response.StatusCode = StatusCodes.Status403Forbidden;
                        ctx.Response.ContentType = "text/html; charset=utf-8";
                        await ctx.Response.WriteAsync("<!doctype html><html><head><meta charset=\"utf-8\"><title>Not allowed</title>" +
                            "<meta name=\"viewport\" content=\"width=device-width, initial-scale=1\"></head>" +
                            "<body style=\"font-family:system-ui,sans-serif;padding:2rem;max-width:560px\" id=\"siteManagerBlocked\">" +
                            "<h1 style=\"font-size:1.4rem\">Not allowed</h1><p>Your supervisor did not give you this action. " +
                            "Ask your supervisor if you need it.</p><p><a href=\"/Supervisor/Dashboard\">Back to the dashboard</a></p></body></html>");
                        return;
                    }
                }
            }
            await next();
        }

        // ------------------------------------------------------------------ alerts and cascade (called from SaveChanges)

        /// <summary>
        /// Before a save: drops new alerts addressed to site managers, frees site managers of a supervisor being deleted (so the
        /// ReportsTo foreign key does not block the delete), and returns the supervisors whose properties/status may have changed.
        /// </summary>
        public static async Task<HashSet<int>> BeforeSaveAsync(Security_firm_projectContext db, bool collect, CancellationToken ct)
        {
            var changed = new HashSet<int>();
            // A deleted user who assisted a check-in or check-out: clear the helper link so the delete is not blocked (rows and log lines stay).
            var goneIds = db.ChangeTracker.Entries<User>().Where(e => e.State == EntityState.Deleted).Select(e => e.Entity.Id).ToList();
            if (goneIds.Count > 0)
            {
                var helped = await db.Attendance.IgnoreQueryFilters()
                    .Where(a => (a.AssistedByUserId != null && goneIds.Contains(a.AssistedByUserId.Value)) || (a.CheckOutAssistedByUserId != null && goneIds.Contains(a.CheckOutAssistedByUserId.Value)))
                    .ToListAsync(ct);
                foreach (var a in helped)
                {
                    if (a.AssistedByUserId is int i && goneIds.Contains(i)) a.AssistedByUserId = null;
                    if (a.CheckOutAssistedByUserId is int o && goneIds.Contains(o)) a.CheckOutAssistedByUserId = null;
                }
            }
            var notes = db.ChangeTracker.Entries<UserNotification>().Where(e => e.State == EntityState.Added).ToList();
            if (notes.Count > 0)
            {
                var managerIds = await SiteManagerIdsAsync(db, notes.Select(n => n.Entity.UserId));
                foreach (var e in notes.Where(e => managerIds.Contains(e.Entity.UserId))) e.State = EntityState.Detached;
            }
            if (!collect) return changed;

            foreach (var e in db.ChangeTracker.Entries<PropertySupervisor>())
                if (e.State is EntityState.Deleted or EntityState.Modified) changed.Add((int)e.OriginalValues[nameof(PropertySupervisor.SupervisorUserId)]!);
            foreach (var e in db.ChangeTracker.Entries<SupervisorZone>().Where(e => e.State == EntityState.Deleted)) changed.Add(e.Entity.UserId);
            foreach (var e in db.ChangeTracker.Entries<SupervisorRegion>().Where(e => e.State == EntityState.Deleted)) changed.Add(e.Entity.UserId);
            foreach (var e in db.ChangeTracker.Entries<Property>().Where(e => e.State == EntityState.Modified && e.Property(p => p.ZoneId).IsModified))
            {
                // A property moved to another zone may leave a zone supervisor's cover.
                if (e.Entity.OrganizationId > 0) foreach (var id in await ZoneSupervisorsOfOrgAsync(db, e.Entity.OrganizationId, ct)) changed.Add(id);
            }
            foreach (var e in db.ChangeTracker.Entries<User>())
            {
                if (e.State == EntityState.Deleted) changed.Add(e.Entity.Id);
                else if (e.State == EntityState.Modified && (e.Property(x => x.IsDisabled).IsModified || e.Property(x => x.Role).IsModified)) changed.Add(e.Entity.Id);
            }
            if (changed.Count == 0) return changed;
            // Only supervisors that have site managers matter.
            var withManagers = await db.Users.IgnoreQueryFilters().Where(u => u.ReportsToUserId != null && changed.Contains(u.ReportsToUserId.Value))
                .Select(u => u.ReportsToUserId!.Value).Distinct().ToListAsync(ct);
            changed.IntersectWith(withManagers);

            var deleted = db.ChangeTracker.Entries<User>().Where(e => e.State == EntityState.Deleted).Select(e => e.Entity.Id).ToHashSet();
            if (deleted.Count > 0)
            {
                var orphans = await db.Users.IgnoreQueryFilters().Where(u => u.ReportsToUserId != null && deleted.Contains(u.ReportsToUserId.Value)).ToListAsync(ct);
                foreach (var m in orphans)
                {
                    m.ReportsToUserId = null;
                    db.AdminNotifications.Add(new AdminNotification
                    {
                        OrganizationId = m.OrganizationId ?? 0, Type = AlertType, CreatedBy = "system", CreatedAt = DateTime.UtcNow,
                        Message = Trunc($"Site manager {Display(m)} needs a supervisor (their supervisor's account was deleted).", 300),
                        Link = "/Ops/Users?tab=supervisors"
                    });
                }
                changed.ExceptWith(deleted);
            }
            return changed;
        }

        public const string AlertType = "SiteManager";

        private static async Task<List<int>> ZoneSupervisorsOfOrgAsync(Security_firm_projectContext db, int orgId, CancellationToken ct)
        {
            var z = await db.SupervisorZones.IgnoreQueryFilters().Select(x => x.UserId).ToListAsync(ct);
            var r = await db.SupervisorRegions.IgnoreQueryFilters().Select(x => x.UserId).ToListAsync(ct);
            return await db.Users.IgnoreQueryFilters().Where(u => u.OrganizationId == orgId && (z.Contains(u.Id) || r.Contains(u.Id))).Select(u => u.Id).ToListAsync(ct);
        }

        /// <summary>
        /// After a save: for each supervisor, site managers lose links to properties the supervisor no longer covers; a manager left
        /// with no property is suspended. If the supervisor is switched off or no longer a supervisor, Ops is told the managers need a
        /// supervisor (the managers keep working so the sites keep running).
        /// </summary>
        public static async Task ReconcileAsync(Security_firm_projectContext db, IEnumerable<int> supervisorIds, CancellationToken ct)
        {
            foreach (var supId in supervisorIds.Distinct().ToList())
            {
                var sup = await db.Users.IgnoreQueryFilters().FirstOrDefaultAsync(u => u.Id == supId, ct);
                var managers = await db.Users.IgnoreQueryFilters().Where(u => u.ReportsToUserId == supId).ToListAsync(ct);
                var markerIds = await SiteManagerIdsAsync(db, managers.Select(m => m.Id));
                managers = managers.Where(m => markerIds.Contains(m.Id)).ToList();
                if (managers.Count == 0) continue;
                if (sup == null || sup.IsDisabled || sup.Role != "Supervisor")
                {
                    foreach (var m in managers.Where(m => !m.IsDisabled))
                        db.AdminNotifications.Add(new AdminNotification
                        {
                            OrganizationId = m.OrganizationId ?? 0, Type = AlertType, CreatedBy = "system", CreatedAt = DateTime.UtcNow,
                            Message = Trunc($"Site manager {Display(m)} needs a supervisor ({(sup == null ? "supervisor not found" : Display(sup) + " is switched off or no longer a supervisor")}).", 300),
                            Link = "/Ops/Users?tab=supervisors"
                        });
                    continue;
                }
                var covered = (await SupervisorPropertiesAsync(db, sup)).ToDictionary(p => p.Id, p => p.Name);
                foreach (var m in managers)
                {
                    var links = await db.PropertySupervisors.IgnoreQueryFilters().Where(x => x.SupervisorUserId == m.Id).ToListAsync(ct);
                    var lost = links.Where(l => !covered.ContainsKey(l.PropertyId)).ToList();
                    if (lost.Count == 0) continue;
                    var names = await db.Properties.IgnoreQueryFilters().Where(p => lost.Select(l => l.PropertyId).Contains(p.Id)).Select(p => p.Name).ToListAsync(ct);
                    await SetPropertiesAsync(db, m, links.Where(l => covered.ContainsKey(l.PropertyId)).Select(l => l.PropertyId).ToList());
                    Audit(db, m, "system", "Site manager properties removed",
                        $"Site manager {Display(m)} lost {string.Join(", ", names)} because supervisor {Display(sup)} no longer covers it");
                    var left = links.Count - lost.Count;
                    var msg = $"Your site manager {Display(m)} no longer has {string.Join(", ", names)} (you no longer cover it).";
                    if (left == 0 && !m.IsDisabled)
                    {
                        m.IsDisabled = true;
                        Audit(db, m, "system", "Site manager suspended", $"Site manager {Display(m)} suspended: no properties left");
                        msg += " They have no property left and were suspended.";
                        db.AdminNotifications.Add(new AdminNotification
                        {
                            OrganizationId = m.OrganizationId ?? 0, Type = AlertType, CreatedBy = "system", CreatedAt = DateTime.UtcNow,
                            Message = Trunc($"Site manager {Display(m)} was suspended: no properties left under {Display(sup)}.", 300),
                            Link = "/Ops/Users?tab=supervisors"
                        });
                    }
                    db.UserNotifications.Add(new UserNotification
                    {
                        OrganizationId = sup.OrganizationId ?? 0, UserId = sup.Id, Type = AlertType,
                        Message = Trunc(msg, 300), Link = "/Supervisor/Managers"
                    });
                }
            }
            await db.SaveChangesAsync(ct);
        }

        private static string Trunc(string s, int n) => s.Length <= n ? s : s[..n];

        // ------------------------------------------------------------------ Ops overview

        public sealed class ManagerRow
        {
            public User User { get; init; } = null!;
            public List<(int Id, string Name)> Properties { get; init; } = new();
            public List<string> ActionLabels { get; init; } = new();
            public bool Removed { get; init; }
        }

        public sealed class SupervisorGroup
        {
            public User Supervisor { get; init; } = null!;
            public bool Active { get; init; }
            public List<ManagerRow> Managers { get; init; } = new();
        }

        public sealed class OpsOverview
        {
            public List<SupervisorGroup> Groups { get; init; } = new();
            public List<(ManagerRow Row, string Reason)> NeedsSupervisor { get; init; } = new();
            /// <summary>For the move dialog: manager id -> supervisors who cover all of the manager's properties.</summary>
            public Dictionary<int, List<(int Id, string Name, List<string> Missing)>> MoveTargets { get; init; } = new();
        }

        public static async Task<OpsOverview> OpsOverviewAsync(Security_firm_projectContext db, int orgId)
        {
            var o = new OpsOverview();
            var markerIds = await db.UserPermissions.IgnoreQueryFilters().AsNoTracking().Where(p => p.PermissionKey == Marker && p.Granted).Select(p => p.UserId).ToListAsync();
            var removedIds = (await db.UserPermissions.IgnoreQueryFilters().AsNoTracking().Where(p => p.PermissionKey == RemovedKey && p.Granted).Select(p => p.UserId).ToListAsync()).ToHashSet();
            var managers = await db.Users.IgnoreQueryFilters().AsNoTracking().Where(u => u.OrganizationId == orgId && markerIds.Contains(u.Id)).OrderBy(u => u.Username).ToListAsync();
            if (managers.Count == 0) return o;
            var props = await db.Properties.IgnoreQueryFilters().AsNoTracking().Where(p => p.OrganizationId == orgId).ToDictionaryAsync(p => p.Id, p => p.Name);
            var ids = managers.Select(m => m.Id).ToList();
            var links = await db.PropertySupervisors.IgnoreQueryFilters().AsNoTracking().Where(x => ids.Contains(x.SupervisorUserId)).ToListAsync();
            var perms = await db.UserPermissions.IgnoreQueryFilters().AsNoTracking().Where(p => ids.Contains(p.UserId) && p.Granted).ToListAsync();
            var supIds = managers.Where(m => m.ReportsToUserId != null).Select(m => m.ReportsToUserId!.Value).Distinct().ToList();
            var sups = await db.Users.IgnoreQueryFilters().AsNoTracking().Where(u => supIds.Contains(u.Id)).ToDictionaryAsync(u => u.Id);
            var allSups = await db.Users.IgnoreQueryFilters().AsNoTracking()
                .Where(u => u.OrganizationId == orgId && u.Role == "Supervisor" && !u.IsDisabled && !markerIds.Contains(u.Id)).OrderBy(u => u.Username).ToListAsync();
            var cover = new Dictionary<int, HashSet<int>>();
            foreach (var s in allSups) cover[s.Id] = (await SupervisorPropertiesAsync(db, s)).Select(p => p.Id).ToHashSet();

            foreach (var m in managers)
            {
                var row = new ManagerRow
                {
                    User = m,
                    Removed = removedIds.Contains(m.Id),
                    Properties = links.Where(l => l.SupervisorUserId == m.Id).Select(l => (l.PropertyId, props.TryGetValue(l.PropertyId, out var n) ? n : $"#{l.PropertyId}")).OrderBy(x => x.Item2).ToList(),
                    ActionLabels = Actions.Where(a => perms.Any(p => p.UserId == m.Id && p.PermissionKey == a.Key)).Select(a => a.Label).ToList()
                };
                if (row.Removed) continue;
                User? sup = m.ReportsToUserId is int sid && sups.TryGetValue(sid, out var s0) ? s0 : null;
                var active = sup != null && !sup.IsDisabled && sup.Role == "Supervisor";
                if (!active)
                    o.NeedsSupervisor.Add((row, sup == null ? "No supervisor" : $"{Display(sup)} is switched off or no longer a supervisor"));
                if (sup != null)
                {
                    var g = o.Groups.FirstOrDefault(x => x.Supervisor.Id == sup.Id);
                    if (g == null) { g = new SupervisorGroup { Supervisor = sup, Active = active }; o.Groups.Add(g); }
                    g.Managers.Add(row);
                }
                var mine = row.Properties.Select(p => p.Id).ToList();
                o.MoveTargets[m.Id] = allSups.Where(s => s.Id != m.ReportsToUserId && mine.Any(pid => cover[s.Id].Contains(pid)))
                    .Select(s => (s.Id, Display(s), row.Properties.Where(p => !cover[s.Id].Contains(p.Id)).Select(p => p.Name).ToList())).ToList();
            }
            o.Groups.Sort((a, b) => string.Compare(Display(a.Supervisor), Display(b.Supervisor), StringComparison.OrdinalIgnoreCase));
            return o;
        }
    }
}
