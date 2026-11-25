using System.Security.Claims;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Security_firm_project.Data;
using Security_firm_project.Models;

namespace Security_firm_project.Services
{
    /// <summary>
    /// NAN-26: the supervisor's "Viewing: All properties / one property" choice (top-bar switcher). Stored in a cookie, never in the
    /// database. The choice is always checked against the supervisor's allowed properties (<see cref="SupervisorScope.PropertiesAsync"/>):
    /// an unknown or no-longer-allowed id counts as "All properties". Only signed-in supervisors (not admins) are filtered, and only
    /// for their OWN scope: a lookup for another supervisor (e.g. incident notifications) is never narrowed by the caller's cookie.
    /// </summary>
    public static class SupervisorView
    {
        public const string CookieName = "nanosec-sup-view";
        private const string CacheKey = "nan26.supervisor-view";
        private static IHttpContextAccessor? _accessor;

        /// <summary>Called once at start-up (Program.cs) so the static scope helpers can read the current request's cookie.</summary>
        public static void Init(IHttpContextAccessor accessor) => _accessor = accessor;

        /// <summary>Cookie value for "All properties" (a choice was made; the picker is not shown again this session).</summary>
        public const string AllValue = "all";

        /// <summary>The raw property id in the cookie (not yet validated), or null for "All properties" / no choice.</summary>
        public static int? RawSelection(HttpContext? ctx) => RawSelection(ctx, CookieName);

        internal static int? RawSelection(HttpContext? ctx, string cookie) =>
            ctx != null && ctx.Request.Cookies.TryGetValue(cookie, out var v) && int.TryParse(v, out var id) && id > 0 ? id : null;

        /// <summary>True once the supervisor picked a property or "All properties" (cookie present).</summary>
        public static bool HasChoice(HttpContext? ctx) => ctx != null && ctx.Request.Cookies.ContainsKey(CookieName);

        /// <summary>The cookie choice when <paramref name="supervisorName"/> is the signed-in supervisor of this request; otherwise null.</summary>
        public static int? SelectionFor(string? supervisorName)
        {
            var ctx = _accessor?.HttpContext;
            if (ctx?.User == null || !SupervisorScope.IsScoped(ctx.User)) return null;
            var me = ctx.User.FindFirstValue(ClaimTypes.Name) ?? ctx.User.Identity?.Name;
            if (string.IsNullOrWhiteSpace(me) || !string.Equals(me.Trim(), (supervisorName ?? "").Trim(), StringComparison.OrdinalIgnoreCase)) return null;
            return RawSelection(ctx);
        }

        /// <summary>Narrow the supervisor's allowed properties to the chosen one (when it is allowed); otherwise all of them.</summary>
        public static List<Property> Apply(List<Property> allowed, string? supervisorName)
        {
            var sel = SelectionFor(supervisorName);
            return sel is int id && allowed.Any(p => p.Id == id) ? allowed.Where(p => p.Id == id).ToList() : allowed;
        }

        /// <summary>Store the choice: a property id, or null for "All properties".</summary>
        public static void Write(HttpResponse response, int? propertyId) =>
            response.Cookies.Append(CookieName, propertyId?.ToString() ?? AllValue, Options(response.HttpContext));

        /// <summary>
        /// NAN-27: narrow an already-scoped id list (synchronous callers such as the emergency-exit scope) to the current supervisor's
        /// choice. Only for the signed-in supervisor of this request; an id that is not in <paramref name="ids"/> is ignored.
        /// </summary>
        public static List<int> FilterIds(List<int> ids, ClaimsPrincipal u)
        {
            var ctx = _accessor?.HttpContext;
            if (ctx?.User == null || !SupervisorScope.IsScoped(u) || !ReferenceEquals(ctx.User, u)) return ids;
            return RawSelection(ctx) is int sel && ids.Contains(sel) ? new List<int> { sel } : ids;
        }

        /// <summary>
        /// NAN-27: notifications carry no property id (no schema change), only text such as "... late at Beven ...". With one property
        /// chosen, hide a text that names another of the viewer's properties and does not name the chosen one. Texts naming no
        /// property (general notices) always stay.
        /// </summary>
        public static bool HiddenByView(string? text, Info info)
        {
            if (info.Selected is not int sel || string.IsNullOrWhiteSpace(text) || !info.Names.TryGetValue(sel, out var selName)) return false;
            if (Mentions(text, selName)) return false;
            return info.Names.Any(kv => kv.Key != sel && Mentions(text, kv.Value));
        }

        /// <summary>NAN-27: unread notifications for the current view (all when "All properties"), newest first.</summary>
        public static async Task<List<UserNotification>> UnreadInViewAsync(Security_firm_projectContext db, HttpContext ctx, int userId, int? take = null)
        {
            var info = await ForRequestAsync(db, ctx);
            var q = db.UserNotifications.AsNoTracking().Where(n => n.UserId == userId && n.ReadAt == null).OrderByDescending(n => n.CreatedAt);
            if (info.Selected == null) return take is int t ? await q.Take(t).ToListAsync() : await q.ToListAsync();
            var rows = FilterByView(await q.ToListAsync(), n => n.Message, info);
            return take is int t2 ? rows.Take(t2).ToList() : rows;
        }

        public static async Task<int> UnreadCountInViewAsync(Security_firm_projectContext db, HttpContext ctx, int userId)
        {
            var info = await ForRequestAsync(db, ctx);
            return info.Selected == null
                ? await db.UserNotifications.CountAsync(n => n.UserId == userId && n.ReadAt == null)
                : (await UnreadInViewAsync(db, ctx, userId)).Count;
        }

        public static List<T> FilterByView<T>(IEnumerable<T> items, Func<T, string?> text, Info info) =>
            info.Selected == null ? items.ToList() : items.Where(i => !HiddenByView(text(i), info)).ToList();

        private static bool Mentions(string text, string name) =>
            !string.IsNullOrWhiteSpace(name) && Regex.IsMatch(text, $@"(?<![\w]){Regex.Escape(name.Trim())}(?![\w])", RegexOptions.IgnoreCase);

        /// <summary>Forget the choice (done at every normal sign-in so multi-property users see the picker first).</summary>
        public static void Clear(HttpResponse response) => response.Cookies.Delete(CookieName, Options(response.HttpContext));

        internal static CookieOptions Options(HttpContext ctx) => new()
        {
            HttpOnly = true, IsEssential = true, SameSite = SameSiteMode.Lax, Secure = ctx.Request.IsHttps,
            Path = "/", Expires = DateTimeOffset.UtcNow.AddDays(30)
        };

        /// <summary>What the switcher and the grouped lists need for the current request (cached per request).</summary>
        public sealed class Info
        {
            /// <summary>True for a signed-in supervisor with more than one allowed property (the switcher is shown).</summary>
            public bool ShowSwitcher { get; init; }
            /// <summary>All allowed properties, by name.</summary>
            public List<Property> Allowed { get; init; } = new();
            /// <summary>The validated choice; null = All properties.</summary>
            public int? Selected { get; init; }
            /// <summary>"All properties" with more than one property: lists are grouped by property, never mixed.</summary>
            public bool Grouped => ShowSwitcher && Selected == null;
            public Dictionary<int, string> Names { get; init; } = new();
            public string? SelectedName => Selected is int id && Names.TryGetValue(id, out var n) ? n : null;
        }

        public static async Task<Info> ForRequestAsync(Security_firm_projectContext db, HttpContext ctx)
        {
            if (ctx.Items.TryGetValue(CacheKey, out var cached) && cached is Info hit) return hit;
            var info = new Info();
            if (SupervisorScope.IsScoped(ctx.User))
            {
                var name = ctx.User.FindFirstValue(ClaimTypes.Name) ?? ctx.User.Identity?.Name;
                var allowed = await SupervisorScope.PropertiesAsync(db, await SupervisorScope.FindAsync(db, name));
                var raw = RawSelection(ctx);
                info = new Info
                {
                    ShowSwitcher = allowed.Count > 1,
                    Allowed = allowed,
                    Selected = raw is int id && allowed.Any(p => p.Id == id) ? id : null,
                    Names = allowed.ToDictionary(p => p.Id, p => p.Name ?? ("Property " + p.Id))
                };
            }
            ctx.Items[CacheKey] = info;
            return info;
        }

        public sealed record GroupHead(int? PropertyId, string Name, int Count);

        /// <summary>
        /// Rows in display order with a heading on the first row of each property when <see cref="Info.Grouped"/>; otherwise the rows
        /// unchanged with no headings. Properties are ordered by name; rows keep their order inside a property.
        /// </summary>
        public static IEnumerable<(T Item, GroupHead? Head)> WithHeads<T>(IEnumerable<T> items, Func<T, int?> propertyId, Info info)
        {
            if (!info.Grouped)
            {
                foreach (var i in items) yield return (i, null);
                yield break;
            }
            string NameOf(int? id) => id is int k && info.Names.TryGetValue(k, out var n) ? n : "Other / unassigned";
            foreach (var g in items.GroupBy(propertyId).OrderBy(g => g.Key is int k && info.Names.ContainsKey(k) ? 0 : 1).ThenBy(g => NameOf(g.Key)))
            {
                var rows = g.ToList();
                for (var i = 0; i < rows.Count; i++)
                    yield return (rows[i], i == 0 ? new GroupHead(g.Key, NameOf(g.Key), rows.Count) : null);
            }
        }
    }

    /// <summary>
    /// NAN-26: the same "Viewing" choice for a CLIENT signed in on the main login (several properties). A property-portal session is
    /// already bound to one property and is never narrowed by this cookie. Always validated against the client's own properties.
    /// </summary>
    public static class ClientView
    {
        public const string CookieName = "nanosec-client-view";
        private const string CacheKey = "nan26.client-view";
        private static IHttpContextAccessor? _accessor;
        public static void Init(IHttpContextAccessor accessor) => _accessor = accessor;

        public static bool HasChoice(HttpContext? ctx) => ctx != null && ctx.Request.Cookies.ContainsKey(CookieName);

        private static bool IsMainClient(ClaimsPrincipal? u) =>
            u?.Identity?.IsAuthenticated == true && u.IsInRole("Client") && PropertyPortal.PortalSessionSlug(u) == null;

        public static int? SelectionFor(string? clientName)
        {
            var ctx = _accessor?.HttpContext;
            if (ctx == null || !IsMainClient(ctx.User)) return null;
            var me = ctx.User.FindFirstValue(ClaimTypes.Name) ?? ctx.User.Identity?.Name;
            if (string.IsNullOrWhiteSpace(me) || !string.Equals(me.Trim(), (clientName ?? "").Trim(), StringComparison.OrdinalIgnoreCase)) return null;
            return SupervisorView.RawSelection(ctx, CookieName);
        }

        public static List<Property> Apply(List<Property> own, string? clientName)
        {
            var sel = SelectionFor(clientName);
            return sel is int id && own.Any(p => p.Id == id) ? own.Where(p => p.Id == id).ToList() : own;
        }

        public static void Write(HttpResponse response, int? propertyId) =>
            response.Cookies.Append(CookieName, propertyId?.ToString() ?? SupervisorView.AllValue, SupervisorView.Options(response.HttpContext));

        public static void Clear(HttpResponse response) => response.Cookies.Delete(CookieName, SupervisorView.Options(response.HttpContext));

        public static async Task<SupervisorView.Info> ForRequestAsync(Security_firm_projectContext db, HttpContext ctx)
        {
            if (ctx.Items.TryGetValue(CacheKey, out var cached) && cached is SupervisorView.Info hit) return hit;
            var info = new SupervisorView.Info();
            if (IsMainClient(ctx.User))
            {
                var name = ctx.User.FindFirstValue(ClaimTypes.Name) ?? ctx.User.Identity?.Name;
                var own = (await ClientScope.ResolveAsync(db, name, applyView: false)).Properties.OrderBy(p => p.Name).ToList();
                var raw = SupervisorView.RawSelection(ctx, CookieName);
                info = new SupervisorView.Info
                {
                    ShowSwitcher = own.Count > 1,
                    Allowed = own,
                    Selected = raw is int id && own.Any(p => p.Id == id) ? id : null,
                    Names = own.ToDictionary(p => p.Id, p => p.Name ?? ("Property " + p.Id))
                };
            }
            ctx.Items[CacheKey] = info;
            return info;
        }
    }
}
