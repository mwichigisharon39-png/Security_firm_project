using System.Security.Claims;
using Microsoft.EntityFrameworkCore;
using Security_firm_project.Data;
using Security_firm_project.Models;

namespace Security_firm_project.Services
{
    /// <summary>
    /// Temporary shift cover for a site. Persists as Digital OB "Guard Cover" + audit + notifications.
    /// Never changes User.AssignedSite — cover is for this shift/site only; on-site counts after check-in.
    /// </summary>
    public static class GuardCoverAssignment
    {
        public const string Category = "Guard Cover";

        public sealed class Candidate
        {
            public int UserId { get; set; }
            public string Id { get; set; } = "";
            public string Name { get; set; } = "";
            public string? HomeSite { get; set; }
            public bool SameSite { get; set; }
            /// <summary>Dropdown label (includes "From other site: …" when cross-site).</summary>
            public string Label { get; set; } = "";
            public User User { get; set; } = null!;
        }

        public sealed class MissingGuard
        {
            public int UserId { get; set; }
            public string Id { get; set; } = "";
            public string Name { get; set; } = "";
        }

        public sealed class SiteCoverState
        {
            public Site Site { get; set; } = null!;
            public int Required { get; set; }
            public int OnSiteCount { get; set; }
            public int Missing => Math.Max(0, Required - OnSiteCount);
            public List<Candidate> Candidates { get; set; } = new();
            public List<MissingGuard> NotOnSite { get; set; } = new();
            public List<DigitalOB> Covers { get; set; } = new();
            public string ShiftName { get; set; } = "";
        }

        private static string ActorOf(ClaimsPrincipal u) =>
            u.FindFirstValue(ClaimTypes.Name) ?? u.Identity?.Name ?? "Unknown";

        /// <summary>
        /// Build cover state for the given sites (already scope-filtered). Same-site candidates preferred;
        /// when <paramref name="allowCrossSite"/> is true, other org guards not checked in anywhere are
        /// appended with a clear label. Never includes anyone with an open check-in.
        /// </summary>
        public static async Task<List<SiteCoverState>> LoadStatesAsync(
            Security_firm_projectContext db,
            ClaimsPrincipal principal,
            IReadOnlyList<Site> sites,
            bool allowCrossSite)
        {
            var result = new List<SiteCoverState>();
            if (sites.Count == 0) return result;

            var orgId = await ShiftResolver.ResolveOrgIdAsync(db, principal);
            var shift = await ShiftResolver.ResolveForOrgAsync(db, orgId);
            var night = shift.Name.Contains("night", StringComparison.OrdinalIgnoreCase);
            var siteIds = sites.Select(s => s.Id).ToList();
            var siteNames = sites.Select(s => (s.Name ?? "").Trim().ToLower()).Where(n => n.Length > 0).ToHashSet();

            var guardsQ = db.Users.Where(u => u.Role == "Guard" && u.OrganizationId == orgId);
            if (!allowCrossSite)
                guardsQ = guardsQ.Where(u => u.AssignedSite != null && siteNames.Contains(u.AssignedSite.Trim().ToLower()));
            var guards = await guardsQ.ToListAsync();

            var open = await db.Attendance.Where(a => a.CheckOutTimestamp == null).ToListAsync();
            var shiftStartUtc = DateTime.UtcNow.AddHours(-16);
            var covers = await db.DigitalOB.Where(o => o.IncidentType == Category && siteIds.Contains(o.SiteId)
                && o.Timestamp >= shiftStartUtc && o.Shift == shift.Name)
                .OrderByDescending(o => o.Timestamp).ToListAsync();
            var coveringIds = covers.Select(c => (c.GuardId ?? "").ToLower()).ToHashSet();

            foreach (var s in sites)
            {
                var required = night ? s.NightGuardsRequired : s.DayGuardsRequired;
                var onSiteOpen = open.Where(a => a.SiteId == s.Id).ToList();
                var onSiteCount = onSiteOpen
                    .Select(a => a.GuardId)
                    .Where(g => !string.IsNullOrWhiteSpace(g))
                    .Distinct(StringComparer.OrdinalIgnoreCase)
                    .Count();

                var siteName = (s.Name ?? "").Trim();
                // Roster overrides home AssignedSite for expected-on-duty math (does not mutate User.AssignedSite).
                var mine = await ShiftRoster.ExpectedGuardsAsync(db, s, KenyaTime.Today(), shift.Name);
                if (mine.Count == 0)
                {
                    mine = guards.Where(g =>
                        string.Equals((g.AssignedSite ?? "").Trim(), siteName, StringComparison.OrdinalIgnoreCase)).ToList();
                }

                var notOnSite = new List<MissingGuard>();
                foreach (var g in mine)
                {
                    var keys = EmergencyExitService.GuardKeys(g);
                    var gOpen = open.Where(a => keys.Contains(a.GuardId.ToLower())).OrderByDescending(a => a.Timestamp).FirstOrDefault();
                    if (gOpen?.SiteId == s.Id) continue;
                    notOnSite.Add(new MissingGuard
                    {
                        UserId = g.Id,
                        Id = GuardIdentity.CanonicalId(g),
                        Name = g.Username ?? g.Email ?? GuardIdentity.CanonicalId(g)
                    });
                }

                var candidates = new List<Candidate>();
                void TryAdd(User g, bool sameSite)
                {
                    var keys = EmergencyExitService.GuardKeys(g);
                    var gOpen = open.Where(a => keys.Contains(a.GuardId.ToLower())).OrderByDescending(a => a.Timestamp).FirstOrDefault();
                    // Never offer anyone currently checked in (anywhere).
                    if (gOpen != null) return;
                    var cid = GuardIdentity.CanonicalId(g);
                    if (coveringIds.Contains(cid.ToLower())) return;
                    if (candidates.Any(c => c.UserId == g.Id)) return;
                    var name = g.Username ?? g.Email ?? cid;
                    var home = string.IsNullOrWhiteSpace(g.AssignedSite) ? null : g.AssignedSite.Trim();
                    var label = sameSite
                        ? name
                        : (home == null ? $"{name} (unassigned — temp cover only)" : $"{name} (from {home} — temp cover only)");
                    candidates.Add(new Candidate
                    {
                        UserId = g.Id,
                        Id = cid,
                        Name = name,
                        HomeSite = home,
                        SameSite = sameSite,
                        Label = label,
                        User = g
                    });
                }

                foreach (var g in mine) TryAdd(g, sameSite: true);
                if (allowCrossSite)
                {
                    foreach (var g in guards.Where(g =>
                        !string.Equals((g.AssignedSite ?? "").Trim(), siteName, StringComparison.OrdinalIgnoreCase)))
                        TryAdd(g, sameSite: false);
                }

                result.Add(new SiteCoverState
                {
                    Site = s,
                    Required = required,
                    OnSiteCount = onSiteCount,
                    Candidates = candidates,
                    NotOnSite = notOnSite,
                    Covers = covers.Where(c => c.SiteId == s.Id).ToList(),
                    ShiftName = shift.Name
                });
            }

            return result;
        }

        /// <summary>
        /// Assign temporary cover. Does NOT modify User.AssignedSite.
        /// </summary>
        public static async Task<(bool Ok, string Message)> AssignAsync(
            Security_firm_projectContext db,
            ClaimsPrincipal principal,
            int siteId,
            int coverUserId,
            int? missingUserId,
            string? note,
            bool allowCrossSite,
            bool confirmed)
        {
            if (!confirmed)
                return (false, "Tick the confirm checkbox to assign temporary cover for this shift.");

            if (!await SupervisorScope.CanSeeSiteAsync(db, principal, siteId))
                return (false, "You do not have access to that site.");

            var site = await db.Site.FirstOrDefaultAsync(s => s.Id == siteId);
            if (site == null)
                return (false, "Site not found.");

            var states = await LoadStatesAsync(db, principal, new[] { site }, allowCrossSite);
            var row = states.FirstOrDefault();
            if (row == null)
                return (false, "Site not found in scope.");

            if (row.Missing == 0)
                return (false, $"{row.Site.Name} already has {row.OnSiteCount}/{row.Required} guards on site; no cover needed.");

            var cover = row.Candidates.FirstOrDefault(c => c.UserId == coverUserId);
            if (cover == null)
                return (false, "That guard can't cover: they must not be checked in anywhere, and not already covering this shift.");

            MissingGuard? missing = null;
            if (missingUserId.HasValue)
                missing = row.NotOnSite.FirstOrDefault(m => m.UserId == missingUserId.Value);
            if (missing != null && missing.UserId == cover.UserId)
                return (false, "The cover guard can't be the missing guard.");

            // Re-check open check-in at assign time (race-safe-ish).
            var coverKeys = EmergencyExitService.GuardKeys(cover.User);
            var stillOpen = await db.Attendance.AnyAsync(a =>
                a.CheckOutTimestamp == null && coverKeys.Contains(a.GuardId.ToLower()));
            if (stillOpen)
                return (false, "That guard just checked in and can no longer be assigned as cover.");

            var actor = ActorOf(principal);
            var now = DateTime.UtcNow;
            var shiftName = row.ShiftName;
            var forWhom = missing == null ? "a missing slot" : $"{missing.Name} ({missing.Id})";
            var desc = $"Guard cover: {cover.Name} ({cover.Id}) assigned to cover {forWhom} at {row.Site.Name}, {shiftName} shift. "
                     + $"On site {row.OnSiteCount}/{row.Required} at assignment. Assigned by {actor} at {EmergencyExitService.Eat(now)}."
                     + (string.IsNullOrWhiteSpace(note) ? "" : $" Note: {note.Trim()}");

            var ob = new DigitalOB
            {
                GuardId = cover.Id,
                SiteId = row.Site.Id,
                IncidentType = Category,
                EntryType = "Incident",
                Priority = "Low",
                Shift = shiftName,
                Timestamp = now,
                Status = "Resolved",
                ResolvedAt = now,
                ResolvedBy = EmergencyExitService.Trunc(actor, 120),
                Description = EmergencyExitService.Trunc(desc, 1000),
                AssignedSupervisor = EmergencyExitService.Trunc(actor, 120),
                GuardAssignedBy = EmergencyExitService.Trunc(actor, 120),
                GuardAssignedAt = now,
                ResolutionNotes = EmergencyExitService.Trunc($"Cover:{cover.Id}|For:{missing?.Id ?? "-"}", 1000)
            };
            db.DigitalOB.Add(ob);
            db.AuditLogs.Add(new AuditLog
            {
                Actor = EmergencyExitService.Trunc(actor, 256),
                Category = "Supervision",
                Action = "Guard Cover Assigned",
                Detail = $"Site: {row.Site.Name} | Shift: {shiftName} | Cover: {cover.Id} | For: {missing?.Id ?? "missing slot"} | On site {row.OnSiteCount}/{row.Required} | Permanent site unchanged"
            });
            GuardNotifications.Add(db, cover.User, GuardNotifications.CoverAssigned,
                $"You've been assigned to cover {forWhom} at {row.Site.Name} ({shiftName} shift) by {actor}. Please check in at the site.",
                "/AttendancePages/CheckIn", urgent: true);
            if (missing != null)
            {
                var missingUser = await db.Users.FirstOrDefaultAsync(u => u.Id == missing.UserId);
                if (missingUser != null)
                    GuardNotifications.Add(db, missingUser, GuardNotifications.CoverAssigned,
                        $"{cover.Name} has been assigned to cover your slot at {row.Site.Name} ({shiftName} shift) as you're not checked in.",
                        GuardNotifications.HistoryUrl);
            }
            if (row.Site.OrganizationId is int org)
            {
                db.AdminNotifications.Add(new AdminNotification
                {
                    OrganizationId = org,
                    Type = "GuardCover",
                    CreatedBy = EmergencyExitService.Trunc(actor, 120),
                    Message = EmergencyExitService.Trunc($"{actor} assigned {cover.Name} to cover {forWhom} at {row.Site.Name} ({shiftName}).", 300),
                    Link = "/Supervisor/Coverage"
                });
            }

            // Intentionally do NOT set cover.User.AssignedSite — temporary cover only.
            await db.SaveChangesAsync();
            return (true, $"{cover.Name} assigned to cover {forWhom} at {row.Site.Name}. They've been notified. Permanent site assignment was not changed.");
        }
    }
}