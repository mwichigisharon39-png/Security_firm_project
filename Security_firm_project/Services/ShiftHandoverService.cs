using System.Security.Claims;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Security_firm_project.Data;
using Security_firm_project.Models;

namespace Security_firm_project.Services
{
    /// <summary>
    /// Guard-to-guard shift handover: shift window, auto summary, checklist, submit / takeover,
    /// no-relief handling and the alerts. Reuses Attendance (check-in/out), the roster (ShiftAssignments),
    /// the Digital OB, the patrol alert recipients (property / zone / region supervisors + admin bell) and
    /// the roster cover feature. All times stored in UTC; shown in EAT.
    /// </summary>
    public static class ShiftHandoverService
    {
        public const string NotifType = "ShiftHandover";
        public const string Pending = "Pending", Submitted = "Submitted", Accepted = "Accepted", AcceptedWithIssues = "AcceptedWithIssues",
            NoRelief = "NoRelief", Covered = "Covered",
            /// <summary>A supervisor / operations user released the outgoing guard without the incoming guard accepting (NAN-20).</summary>
            ApprovedBySupervisor = "ApprovedBySupervisor",
            /// <summary>NAN-21: sent to the supervisors (relief not checked in), nobody has acknowledged yet.</summary>
            AwaitingSupervisor = "AwaitingSupervisor",
            /// <summary>NAN-21: a supervisor acknowledged it; waiting for the substitute to check in and verify.</summary>
            HeldBySupervisor = "HeldBySupervisor";
        /// <summary>NAN-21: record types. GuardToGuard = direct handover; ViaSupervisor = held by a supervisor, verified later by a substitute.</summary>
        public const string TypeGuardToGuard = "GuardToGuard", TypeViaSupervisor = "ViaSupervisor";
        /// <summary>NAN-21: Property.LeaveMode values.</summary>
        public const string LeaveAutomatic = "Automatic", LeavePermission = "Permission";
        /// <summary>NAN-21: the substitute's per-item answer against the outgoing guard's tick.</summary>
        public const string Confirmed = "Confirmed", Flagged = "Flagged";
        public static bool IsVia(ShiftHandover? h) => h != null && string.Equals(h.HandoverType, TypeViaSupervisor, StringComparison.OrdinalIgnoreCase);
        public static bool IsHeldStatus(string? s) => s == AwaitingSupervisor || s == HeldBySupervisor;
        public static string TypeLabel(ShiftHandover h) => IsVia(h) ? "Via supervisor" : "Guard to guard";
        /// <summary>Type badge markup (bootstrap-icons); used on lists, detail, history and guard pages.</summary>
        public static string TypeBadgeHtml(ShiftHandover h) => IsVia(h)
            ? "<span class=\"badge rounded-pill\" style=\"background:rgba(167,139,250,.18);color:#c4b5fd;border:1px solid #7c3aed;\" title=\"Sent to the supervisors because the relief had not checked in\"><i class=\"bi bi-person-badge me-1\"></i>Via supervisor</span>"
            : "<span class=\"badge rounded-pill\" style=\"background:rgba(148,163,184,.12);color:#cbd5e1;border:1px solid #475569;\" title=\"Direct handover between guards\"><i class=\"bi bi-people me-1\"></i>Guard to guard</span>";
        public static string NormalizeLeaveMode(string? m) => string.Equals(m, LeaveAutomatic, StringComparison.OrdinalIgnoreCase) ? LeaveAutomatic : LeavePermission;
        public const string Present = "Present", Missing = "Missing", Damaged = "Damaged";
        public static readonly string[] ItemStatuses = { Present, Missing, Damaged };
        public const string ObIncidentType = "Shift Handover";

        /// <summary>Used when neither the property nor the organisation has set up a checklist.</summary>
        public static readonly string[] BuiltInItems = { "Gate keys x2", "Radio", "Torch", "OB book" };

        // ------------------------------------------------------------------ settings (appsettings "Handover")
        public sealed class Settings
        {
            public int CheckMinutes { get; init; } = 5;
            public int NoReliefMinutes { get; init; } = 15;
            public int UrgentMinutes { get; init; } = 120;
            /// <summary>The Hand over button shows this many minutes before the shift ends.</summary>
            public int ShowBeforeEndMinutes { get; init; } = 45;
            /// <summary>A guard must submit the handover before checking out.</summary>
            public bool RequiredBeforeCheckOut { get; init; } = true;
            /// <summary>Outgoing guard cannot check out until the incoming guard accepted the handover (or a supervisor overrides).</summary>
            public bool RequireAcceptedBeforeCheckOut { get; init; } = true;
            /// <summary>Minutes after the relief checked in before the outgoing guard (and supervisor) are reminded to hand over.</summary>
            public int PendingReminderMinutes { get; init; } = 10;
            /// <summary>A check-in this long before the outgoing shift end already counts as the relief.</summary>
            public int EarlyReliefMinutes { get; init; } = 60;
        }

        public static Settings Load(IConfiguration? c) => new()
        {
            CheckMinutes = Math.Clamp(c?.GetValue<int?>("Handover:CheckMinutes") ?? 5, 1, 60),
            NoReliefMinutes = Math.Clamp(c?.GetValue<int?>("Handover:NoReliefMinutes") ?? 15, 1, 720),
            UrgentMinutes = Math.Clamp(c?.GetValue<int?>("Handover:UrgentMinutes") ?? 120, 5, 1440),
            ShowBeforeEndMinutes = Math.Clamp(c?.GetValue<int?>("Handover:ShowBeforeEndMinutes") ?? 45, 5, 240),
            RequiredBeforeCheckOut = c?.GetValue<bool?>("Handover:RequiredBeforeCheckOut") ?? true,
            RequireAcceptedBeforeCheckOut = c?.GetValue<bool?>("Handover:RequireAcceptedBeforeCheckOut") ?? true,
            PendingReminderMinutes = Math.Clamp(c?.GetValue<int?>("Handover:PendingReminderMinutes") ?? 10, 1, 240),
            EarlyReliefMinutes = Math.Clamp(c?.GetValue<int?>("Handover:EarlyReliefMinutes") ?? 60, 0, 240)
        };

        // ------------------------------------------------------------------ DTOs (JSON snapshots)
        public sealed class ChecklistAnswer
        {
            public string Item { get; set; } = "";
            public string Status { get; set; } = Present;
            public string? Note { get; set; }
            /// <summary>NAN-21 (supervisor-held handovers): the substitute's answer, Confirmed or Flagged; null for normal answers.</summary>
            public string? Verdict { get; set; }
        }

        /// <summary>Model for the _HandoverChecklistInputs partial.</summary>
        public sealed class ChecklistVm
        {
            public IReadOnlyList<string> Items { get; set; } = Array.Empty<string>();
            public List<ChecklistAnswer>? Prefill { get; set; }
            public List<ChecklistAnswer>? Outgoing { get; set; }
            /// <summary>NAN-21: render Confirm / Flag against the outgoing tick instead of Present / Missing / Damaged.</summary>
            public bool Verify { get; set; }
        }

        public sealed class ObLine
        {
            public int Id { get; set; }
            public string Time { get; set; } = "";
            public string Type { get; set; } = "";
            public string Priority { get; set; } = "";
            public string Status { get; set; } = "";
            public string Text { get; set; } = "";
        }

        public sealed class PatrolLine
        {
            public int Id { get; set; }
            public string Time { get; set; } = "";
            public string Route { get; set; } = "";
            public string Status { get; set; } = "";
            public int Done { get; set; }
            public int Total { get; set; }
        }

        public sealed class VisitorLine
        {
            public string Name { get; set; } = "";
            public string TimeIn { get; set; } = "";
            public string? Purpose { get; set; }
        }

        public sealed class Summary
        {
            public DateTime GeneratedAtUtc { get; set; } = DateTime.UtcNow;
            public List<ObLine> ObEntries { get; set; } = new();
            public List<ObLine> OpenIncidents { get; set; } = new();
            public List<PatrolLine> Patrols { get; set; } = new();
            public int PatrolsDone { get; set; }
            public int PatrolsMissed { get; set; }
            public List<VisitorLine> VisitorsOnProperty { get; set; } = new();
        }

        private static readonly JsonSerializerOptions Json = new() { PropertyNamingPolicy = JsonNamingPolicy.CamelCase };
        public static string ToJson<T>(T v) => JsonSerializer.Serialize(v, Json);
        public static List<ChecklistAnswer> Answers(string? json)
        {
            if (string.IsNullOrWhiteSpace(json)) return new();
            try { return JsonSerializer.Deserialize<List<ChecklistAnswer>>(json, Json) ?? new(); } catch { return new(); }
        }
        public static Summary? SummaryOf(string? json)
        {
            if (string.IsNullOrWhiteSpace(json)) return null;
            try { return JsonSerializer.Deserialize<Summary>(json, Json); } catch { return null; }
        }

        // ------------------------------------------------------------------ labels
        public static string StatusLabel(string? s) => s switch
        {
            Pending => "Waiting for handover",
            Submitted => "Waiting for relief",
            Accepted => "Accepted",
            AcceptedWithIssues => "Accepted with issues",
            NoRelief => "No relief",
            Covered => "Covered (late relief)",
            ApprovedBySupervisor => "Approved by supervisor",
            AwaitingSupervisor => "Waiting for supervisor",
            HeldBySupervisor => "Held by supervisor",
            _ => s ?? "-"
        };

        /// <summary>
        /// Label for a handover row. Names the incoming guard once they have checked in: a Pending handover reads
        /// "X arrived - waiting for handover", a Submitted one "Waiting for X to accept".
        /// </summary>
        public static string StatusText(ShiftHandover h) => (h.Status, string.IsNullOrWhiteSpace(h.IncomingGuardId)) switch
        {
            (Pending, false) => $"{h.IncomingGuardId} arrived \u2014 waiting for handover",
            (Submitted, false) => $"Waiting for {h.IncomingGuardId} to accept",
            (HeldBySupervisor, false) => $"Held by supervisor \u2014 {h.IncomingGuardId} verifying",
            (HeldBySupervisor, true) when h.SubstituteGuardId != null => $"Held by supervisor \u2014 waiting for {h.SubstituteGuardId}",
            (AwaitingSupervisor, false) => $"Waiting for supervisor \u2014 {h.IncomingGuardId} verifying",
            _ => StatusLabel(h.Status)
        };

        public static string StatusBadge(string? s) => s switch
        {
            Accepted => "bg-success",
            AcceptedWithIssues => "bg-warning text-dark",
            NoRelief => "bg-danger",
            Covered => "bg-info text-dark",
            ApprovedBySupervisor => "bg-info text-dark",
            Pending => "bg-primary",
            AwaitingSupervisor => "bg-warning text-dark",
            HeldBySupervisor => "bg-primary",
            _ => "bg-secondary"
        };

        /// <summary>Ops portal badge classes (ops-portal.css).</summary>
        public static string OpsBadge(string? s) => s switch
        {
            Accepted => "covered",
            AcceptedWithIssues => "short",
            NoRelief => "critical",
            Covered => "short",
            ApprovedBySupervisor => "covered",
            Pending => "short",
            AwaitingSupervisor => "critical",
            HeldBySupervisor => "short",
            _ => ""
        };

        public static bool HasIssues(ShiftHandover h) =>
            h.Status == AcceptedWithIssues || string.Equals(h.PropertyStatus, "Issues", StringComparison.OrdinalIgnoreCase)
            || Answers(h.OutgoingChecklistJson).Any(a => a.Status != Present)
            || Answers(h.IncomingChecklistJson).Any(a => a.Verdict == Flagged);

        public static string Mins(int? m) => m is int x && x > 0 ? (x >= 60 ? $"{x / 60}h {x % 60:00}m" : $"{x}m") : "-";

        public static string Eat(DateTime? utc, string fmt = "dd MMM HH:mm") => PatrolService.Eat(utc, fmt);

        // ------------------------------------------------------------------ shift window
        public sealed record Window(DateTime EatDate, string Name, DateTime StartUtc, DateTime EndUtc);

        /// <summary>
        /// Shift the attendance row belongs to: the guard's roster row first (its own hours), else the organisation's
        /// shift hours for that shift name, picking the occurrence nearest the check-in. Falls back to 12 h.
        /// </summary>
        public static async Task<Window> WindowForAsync(Security_firm_projectContext db, int orgId, Attendance att, int? guardUserId)
        {
            var inEat = PatrolService.ToEat(att.Timestamp);
            var name = string.IsNullOrWhiteSpace(att.Shift) ? "Day" : att.Shift.Trim();
            var candidates = new List<(DateTime Date, string Name, DateTime Start, DateTime End, int Pref)>();

            if (guardUserId is int gid)
            {
                var from = inEat.Date.AddDays(-1); var to = inEat.Date.AddDays(1);
                var rows = await db.ShiftAssignments.IgnoreQueryFilters().AsNoTracking()
                    .Where(a => a.GuardUserId == gid && a.Date >= from && a.Date <= to).ToListAsync();
                foreach (var r in rows)
                {
                    if (r.StartTime == r.EndTime) continue;
                    var (s, e) = ShiftRoster.Interval(r.Date, r.StartTime, r.EndTime);
                    candidates.Add((r.Date.Date, r.ShiftName, s, e, string.Equals(r.ShiftName, name, StringComparison.OrdinalIgnoreCase) ? 0 : 1));
                }
            }
            for (var d = -1; d <= 1; d++)
            {
                var day = inEat.Date.AddDays(d);
                var slots = await ShiftRoster.SlotsForDateAsync(db, orgId, day, att.PropertyId);
                var slot = ShiftRoster.FindSlot(slots, name);
                if (slot == null || slot.Start == slot.End) continue;
                var (s, e) = ShiftRoster.Interval(day, slot.Start, slot.End);
                candidates.Add((day, slot.Name, s, e, 2));
            }

            // The check-in must fall before the end and at most 3 h before the start (early check-in).
            var fit = candidates.Where(c => inEat < c.End && inEat >= c.Start.AddHours(-3))
                .OrderBy(c => c.Pref).ThenBy(c => Math.Abs((inEat - c.Start).TotalMinutes)).FirstOrDefault();
            if (fit.End == default)
                // No matching slot: file the shift under the day it started (a night shift checked in after midnight belongs to the day before).
                return new Window(PatrolService.ShiftStartDay(inEat, ShiftKind.FromName(name) == ShiftKind.Night || OpsSupport.IsNightShift(name)),
                    name, att.Timestamp, att.Timestamp.AddHours(12));
            return new Window(fit.Date, fit.Name, PatrolService.FromEat(fit.Start), PatrolService.FromEat(fit.End));
        }

        /// <summary>Name of the shift that starts when this one ends (for the roster cover link).</summary>
        public static Task<(DateTime EatDate, string Name)> NextShiftAsync(Security_firm_projectContext db, int orgId, ShiftHandover h) =>
            NextShiftAsync(db, orgId, h.PropertyId, h.ShiftEndUtc, h.ShiftName);

        public static async Task<(DateTime EatDate, string Name)> NextShiftAsync(Security_firm_projectContext db, int orgId, int propertyId, DateTime shiftEndUtc, string shiftName)
        {
            var endEat = PatrolService.ToEat(shiftEndUtc);
            var slots = await ShiftRoster.SlotsForDateAsync(db, orgId, endEat.Date, propertyId);
            var next = slots.FirstOrDefault(s => s.Start == endEat.TimeOfDay)
                ?? slots.Where(s => !string.Equals(s.Name, shiftName, StringComparison.OrdinalIgnoreCase))
                        .OrderBy(s => ShiftResolver.UntilStart(endEat.TimeOfDay, s.Start)).FirstOrDefault();
            return (endEat.Date, next?.Name ?? shiftName);
        }

        // ------------------------------------------------------------------ expected relief (NAN-20 shared rule, NAN-21 order)
        /// <summary>The outgoing shift a relief is matched against (property, post, shift times, outgoing guard and check-in, picked substitute).</summary>
        public sealed record ReliefSpec(int OrgId, int PropertyId, int? PostId, DateTime ShiftStartUtc, DateTime ShiftEndUtc, string ShiftName, int? OutgoingGuardUserId, int? OutgoingAttendanceId, int? SubstituteGuardUserId = null);

        public static ReliefSpec SpecOf(ShiftHandover h) =>
            new(h.OrganizationId, h.PropertyId, h.SecurityPostId, h.ShiftStartUtc, h.ShiftEndUtc, h.ShiftName, h.OutgoingGuardUserId, h.OutgoingAttendanceId, h.SubstituteGuardUserId);

        /// <summary>
        /// Guards expected to relieve, in the NAN-21 order:
        ///  "substitute" = the guard a supervisor picked for this (supervisor-held) handover;
        ///  "emergency"  = the replacement picked after the outgoing guard's emergency exit, valid until the next shift starts;
        ///  "roster"     = rostered for the next shift at the property, narrowed to the post when both have posts;
        ///  "fallback"   = the property has no roster and no posts at all: the old timing rule decides (EarlyReliefMinutes);
        ///  "none"       = nobody is expected (no opposite Day/Night post fallback any more).
        /// </summary>
        public sealed record ExpectedRelief(List<int> GuardIds, string Source, DateTime NextDate, string NextShift);

        public static async Task<ExpectedRelief> ExpectedReliefAsync(Security_firm_projectContext db, ReliefSpec s, DateTime? asOfUtc = null)
        {
            var orgId = s.OrgId > 0 ? s.OrgId
                : await db.Properties.IgnoreQueryFilters().AsNoTracking().Where(p => p.Id == s.PropertyId).Select(p => p.OrganizationId).FirstOrDefaultAsync();
            var (nextDate, nextName) = await NextShiftAsync(db, orgId, s.PropertyId, s.ShiftEndUtc, s.ShiftName);
            var asOf = asOfUtc ?? DateTime.UtcNow;

            // 1a. Substitute picked by a supervisor for this handover.
            if (s.SubstituteGuardUserId is int sub && sub != s.OutgoingGuardUserId)
                return new ExpectedRelief(new List<int> { sub }, "substitute", nextDate, nextName);

            // 1b. Emergency replacement for the outgoing guard (approved exit with a replacement), until the next shift starts.
            if (asOf < s.ShiftEndUtc && (s.OutgoingAttendanceId != null || s.OutgoingGuardUserId != null))
            {
                var em = await db.EmergencyExitRequests.IgnoreQueryFilters().AsNoTracking()
                    .Where(r => r.Status == "Approved" && r.PropertyId == s.PropertyId && r.ReliefGuardUserId != null
                        && ((s.OutgoingAttendanceId != null && r.AttendanceId == s.OutgoingAttendanceId)
                            || (s.OutgoingGuardUserId != null && r.GuardUserId == s.OutgoingGuardUserId && r.RequestedAt >= s.ShiftStartUtc && r.RequestedAt <= s.ShiftEndUtc)))
                    .OrderByDescending(r => r.ReliefAssignedAt).Select(r => r.ReliefGuardUserId!.Value).FirstOrDefaultAsync();
                if (em != 0 && em != s.OutgoingGuardUserId) return new ExpectedRelief(new List<int> { em }, "emergency", nextDate, nextName);
            }

            // 2. Roster: next shift at this property (same name + date, or a roster row starting within 90 min of the shift end).
            var endEat = PatrolService.ToEat(s.ShiftEndUtc);
            var from = nextDate.Date.AddDays(-1); var to = nextDate.Date.AddDays(1);
            var rows = await db.ShiftAssignments.IgnoreQueryFilters().AsNoTracking()
                .Where(a => a.PropertyId == s.PropertyId && a.Date >= from && a.Date <= to).ToListAsync();
            var roster = rows.Where(r => r.GuardUserId != s.OutgoingGuardUserId && (
                    (r.Date.Date == nextDate.Date && string.Equals(r.ShiftName, nextName, StringComparison.OrdinalIgnoreCase))
                    || (r.StartTime != r.EndTime && Math.Abs((ShiftRoster.Interval(r.Date, r.StartTime, r.EndTime).Start - endEat).TotalMinutes) <= 90)))
                .Select(r => r.GuardUserId).Distinct().ToList();
            if (roster.Count > 0 && s.PostId is int rosterPost)
            {
                var links = await (from g in db.SecurityPostGuards.IgnoreQueryFilters().AsNoTracking()
                                   join p in db.SecurityPosts.IgnoreQueryFilters().AsNoTracking() on g.SecurityPostId equals p.Id
                                   where roster.Contains(g.GuardUserId) && p.PropertyId == s.PropertyId && p.IsActive
                                   select new { g.GuardUserId, g.SecurityPostId }).ToListAsync();
                roster = roster.Where(gid => !links.Any(l => l.GuardUserId == gid) || links.Any(l => l.GuardUserId == gid && l.SecurityPostId == rosterPost)).ToList();
            }
            if (roster.Count > 0) return new ExpectedRelief(roster, "roster", nextDate, nextName);

            // 3. No plan at all (no roster rows and no posts at the property): keep the old timing rule. Otherwise nobody is expected.
            if (await HasNoRosterAndNoPostsAsync(db, s.PropertyId)) return new ExpectedRelief(new List<int>(), "fallback", nextDate, nextName);
            return new ExpectedRelief(new List<int>(), "none", nextDate, nextName);
        }

        /// <summary>True when the property has no active security posts and no roster rows in the last / next 14 days.</summary>
        public static async Task<bool> HasNoRosterAndNoPostsAsync(Security_firm_projectContext db, int propertyId)
        {
            if (await db.SecurityPosts.IgnoreQueryFilters().AnyAsync(p => p.PropertyId == propertyId && p.IsActive)) return false;
            var today = KenyaTime.Today();
            var lo = today.AddDays(-14); var hi = today.AddDays(14);
            return !await db.ShiftAssignments.IgnoreQueryFilters().AnyAsync(a => a.PropertyId == propertyId && a.Date >= lo && a.Date <= hi);
        }

        /// <summary>
        /// True when this guard's check-in may relieve the shift: an open check-in at the same property inside the geofence, started after
        /// the outgoing shift started, not the outgoing guard, not the outgoing side of another handover, and the guard is the expected relief.
        /// Only a property with no roster and no posts falls back to the old timing rule (checked in near the shift end, at their own property).
        /// </summary>
        public static async Task<bool> IsExpectedReliefAsync(Security_firm_projectContext db, Settings set, ReliefSpec s, User guard, Attendance att, ExpectedRelief? exp = null)
        {
            if (att.PropertyId != s.PropertyId || att.CheckOutTimestamp != null || !att.IsWithinGeofence) return false;
            if (s.OutgoingGuardUserId == guard.Id || att.Id == s.OutgoingAttendanceId) return false;
            if (att.Timestamp < s.ShiftStartUtc) return false;
            if (await db.ShiftHandovers.IgnoreQueryFilters().AnyAsync(x => x.OutgoingAttendanceId == att.Id)) return false;
            exp ??= await ExpectedReliefAsync(db, s, att.Timestamp);
            if (exp.Source == "none") return false;
            if (exp.Source != "fallback") return exp.GuardIds.Contains(guard.Id);
            return att.Timestamp >= s.ShiftEndUtc.AddMinutes(-set.EarlyReliefMinutes)
                && (guard.AssignedPropertyId == null || guard.AssignedPropertyId == s.PropertyId);
        }

        // ------------------------------------------------------------------ checklist items
        /// <summary>Active items for a property: its own list, else the organisation default, else the built-in list.</summary>
        public static async Task<List<string>> ItemsForPropertyAsync(Security_firm_projectContext db, int orgId, int propertyId, int? postId = null)
        {
            // Post list first (post > property > organisation default > built-in).
            if (postId is int pid)
            {
                var post = await db.PropertyHandoverItems.IgnoreQueryFilters().AsNoTracking()
                    .Where(i => i.OrganizationId == orgId && i.SecurityPostId == pid && i.IsActive)
                    .OrderBy(i => i.SortOrder).ThenBy(i => i.Id).ToListAsync();
                if (post.Count > 0) return post.Select(Label).ToList();
            }
            var own = await db.PropertyHandoverItems.IgnoreQueryFilters().AsNoTracking()
                .Where(i => i.OrganizationId == orgId && i.PropertyId == propertyId && i.SecurityPostId == null && i.IsActive)
                .OrderBy(i => i.SortOrder).ThenBy(i => i.Id).ToListAsync();
            if (own.Count > 0) return own.Select(Label).ToList();
            var org = await OrgDefaultItemsAsync(db, orgId);
            return org.Count > 0 ? org.Select(Label).ToList() : BuiltInItems.ToList();
        }

        public static Task<List<PropertyHandoverItem>> OrgDefaultItemsAsync(Security_firm_projectContext db, int orgId) =>
            db.PropertyHandoverItems.IgnoreQueryFilters().AsNoTracking()
                .Where(i => i.OrganizationId == orgId && i.PropertyId == null && i.SecurityPostId == null && i.IsActive)
                .OrderBy(i => i.SortOrder).ThenBy(i => i.Id).ToListAsync();

        public static Task<List<PropertyHandoverItem>> PropertyItemsAsync(Security_firm_projectContext db, int orgId, int propertyId) =>
            db.PropertyHandoverItems.IgnoreQueryFilters().AsNoTracking()
                .Where(i => i.OrganizationId == orgId && i.PropertyId == propertyId && i.SecurityPostId == null && i.IsActive)
                .OrderBy(i => i.SortOrder).ThenBy(i => i.Id).ToListAsync();

        public static Task<List<PropertyHandoverItem>> PostItemsAsync(Security_firm_projectContext db, int orgId, int postId) =>
            db.PropertyHandoverItems.IgnoreQueryFilters().AsNoTracking()
                .Where(i => i.OrganizationId == orgId && i.SecurityPostId == postId && i.IsActive)
                .OrderBy(i => i.SortOrder).ThenBy(i => i.Id).ToListAsync();

        public static string Label(PropertyHandoverItem i) =>
            i.Quantity is int q && q > 1 && !System.Text.RegularExpressions.Regex.IsMatch(i.Name, @"\bx\s*\d+\s*$", System.Text.RegularExpressions.RegexOptions.IgnoreCase)
                ? $"{i.Name} x{q}" : i.Name;

        public static string ItemsText(IEnumerable<PropertyHandoverItem> items) => string.Join("\n", items.Select(Label));

        /// <summary>Replaces a property's (or the org default when propertyId is null) checklist with one item per line ("Gate keys x2").
        /// Saved handovers keep their own snapshot, so this never changes history.</summary>
        public static async Task<int> SaveItemsAsync(Security_firm_projectContext db, int orgId, int? propertyId, string? text, int? postId = null)
        {
            var lines = (text ?? "").Replace("\r", "").Split('\n')
                .Select(l => l.Trim()).Where(l => l.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).Take(40).ToList();
            var old = postId is int sp
                ? await db.PropertyHandoverItems.IgnoreQueryFilters().Where(i => i.OrganizationId == orgId && i.SecurityPostId == sp).ToListAsync()
                : await db.PropertyHandoverItems.IgnoreQueryFilters().Where(i => i.OrganizationId == orgId && i.PropertyId == propertyId && i.SecurityPostId == null).ToListAsync();
            db.PropertyHandoverItems.RemoveRange(old);
            var n = 0;
            foreach (var line in lines)
            {
                var name = EmergencyExitService.Trunc(line, 120);
                int? qty = null;
                var m = System.Text.RegularExpressions.Regex.Match(name, @"\bx\s*(\d+)\s*$", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
                if (m.Success && int.TryParse(m.Groups[1].Value, out var q)) qty = q;
                db.PropertyHandoverItems.Add(new PropertyHandoverItem { OrganizationId = orgId, PropertyId = postId == null ? propertyId : null, SecurityPostId = postId, Name = name, Quantity = qty, SortOrder = ++n, IsActive = true });
            }
            await db.SaveChangesAsync();
            return n;
        }

        /// <summary>Parses posted checklist fields item_0..n / status_0..n / note_0..n against the expected items.</summary>
        /// <summary>NAN-21: substitute's Confirm / Flag per item (verify_{i}, note_{i}); Status keeps the outgoing guard's tick.</summary>
        public static List<ChecklistAnswer> ParseVerify(IFormCollection form, IReadOnlyList<string> items, IReadOnlyList<ChecklistAnswer> outgoing)
        {
            var list = new List<ChecklistAnswer>();
            for (var i = 0; i < items.Count; i++)
            {
                var v = form[$"verify_{i}"].ToString();
                var verdict = string.Equals(v, Confirmed, StringComparison.OrdinalIgnoreCase) ? Confirmed : string.Equals(v, Flagged, StringComparison.OrdinalIgnoreCase) ? Flagged : null;
                var note = form[$"note_{i}"].ToString().Trim();
                var o = outgoing.FirstOrDefault(a => string.Equals(a.Item, items[i], StringComparison.OrdinalIgnoreCase));
                list.Add(new ChecklistAnswer { Item = items[i], Status = o?.Status ?? Present, Verdict = verdict, Note = note.Length == 0 ? null : EmergencyExitService.Trunc(note, 200) });
            }
            return list;
        }

        public static List<ChecklistAnswer> ParseAnswers(IFormCollection form, IReadOnlyList<string> items)
        {
            var list = new List<ChecklistAnswer>();
            for (var i = 0; i < items.Count && i < 60; i++)
            {
                var st = form[$"status_{i}"].ToString();
                if (!ItemStatuses.Contains(st)) st = "";
                var note = form[$"note_{i}"].ToString().Trim();
                list.Add(new ChecklistAnswer { Item = items[i], Status = st, Note = note.Length == 0 ? null : EmergencyExitService.Trunc(note, 200) });
            }
            return list;
        }

        // ------------------------------------------------------------------ summary
        public static async Task<Summary> BuildSummaryAsync(Security_firm_projectContext db, int propertyId, DateTime startUtc, DateTime untilUtc)
        {
            var sum = new Summary { GeneratedAtUtc = DateTime.UtcNow };
            var obs = await db.DigitalOB.IgnoreQueryFilters().AsNoTracking()
                .Where(o => o.PropertyId == propertyId && o.Timestamp >= startUtc && o.Timestamp <= untilUtc)
                .OrderBy(o => o.Timestamp).Take(60).ToListAsync();
            sum.ObEntries = obs.Select(Line).ToList();
            var open = await db.DigitalOB.IgnoreQueryFilters().AsNoTracking()
                .Where(o => o.PropertyId == propertyId && o.Status != "Resolved" && o.EntryType == "Incident")
                .OrderByDescending(o => o.Timestamp).Take(25).ToListAsync();
            sum.OpenIncidents = open.Select(Line).ToList();

            var rounds = await db.PatrolRounds.IgnoreQueryFilters().AsNoTracking()
                .Where(r => r.PropertyId == propertyId && ((r.StartedAt != null && r.StartedAt >= startUtc && r.StartedAt <= untilUtc)
                    || (r.StartedAt == null && r.ScheduledFor != null && r.ScheduledFor >= startUtc && r.ScheduledFor <= untilUtc)))
                .OrderBy(r => r.StartedAt ?? r.ScheduledFor).Take(60).ToListAsync();
            sum.Patrols = rounds.Select(r => new PatrolLine
            {
                Id = r.Id, Time = Eat(r.StartedAt ?? r.ScheduledFor, "HH:mm"), Route = r.RouteName ?? "Patrol",
                Status = PatrolService.StatusText(r.Status), Done = r.DonePoints, Total = r.TotalPoints
            }).ToList();
            sum.PatrolsDone = rounds.Count(r => r.Status is PatrolService.Completed or PatrolService.Late);
            sum.PatrolsMissed = rounds.Count(r => r.Status is PatrolService.Missed or PatrolService.Incomplete or PatrolService.Abandoned);

            // Visitors still on site (read-only; the Visitors pages stay hidden). TimeIn is stored in EAT.
            var since = KenyaTime.Now().AddHours(-24);
            var vis = await db.Visitors.IgnoreQueryFilters().AsNoTracking()
                .Where(v => v.PropertyId == propertyId && v.TimeOut == null && v.TimeIn >= since)
                .OrderBy(v => v.TimeIn).Take(40).ToListAsync();
            sum.VisitorsOnProperty = vis.Select(v => new VisitorLine { Name = v.VisitorName, TimeIn = v.TimeIn.ToString("HH:mm"), Purpose = v.Purpose }).ToList();
            return sum;
        }

        private static ObLine Line(DigitalOB o) => new()
        {
            Id = o.Id, Time = Eat(o.Timestamp, "dd MMM HH:mm"), Type = o.IncidentType, Priority = o.Priority, Status = o.Status,
            Text = EmergencyExitService.Trunc(o.Description ?? "", 160)
        };

        // ------------------------------------------------------------------ guard context
        public sealed class GuardContext
        {
            public User Guard { get; set; } = null!;
            public Attendance? Open { get; set; }
            public Window? Window { get; set; }
            /// <summary>Handover for the guard's open check-in (outgoing side), if any.</summary>
            public ShiftHandover? Mine { get; set; }
            /// <summary>Handover waiting for this guard to take over (incoming side).</summary>
            public ShiftHandover? ToTakeOver { get; set; }
            public bool ShowHandOver { get; set; }
            public int MinutesToEnd { get; set; }
        }

        public static async Task<GuardContext?> GuardContextAsync(Security_firm_projectContext db, IConfiguration? config, string? credential)
        {
            var g = await GuardIdentity.FindGuardAsync(db, credential);
            if (g == null) return null;
            var cx = new GuardContext { Guard = g };
            var open = await EmergencyExitService.OpenCheckInAsync(db, EmergencyExitService.GuardKeys(g));
            if (open == null || open.Timestamp < DateTime.UtcNow.AddHours(-30) || open.PropertyId == null) return cx;
            cx.Open = open;
            var orgId = g.OrganizationId ?? open.Property?.OrganizationId ?? 0;
            cx.Window = await WindowForAsync(db, orgId, open, g.Id);
            cx.Mine = await db.ShiftHandovers.Include(h => h.Property).Include(h => h.SecurityPost).FirstOrDefaultAsync(h => h.OutgoingAttendanceId == open.Id);
            var set = Load(config);
            cx.MinutesToEnd = (int)Math.Round((cx.Window.EndUtc - DateTime.UtcNow).TotalMinutes);
            cx.ShowHandOver = cx.Mine?.SubmittedAt == null && cx.MinutesToEnd <= set.ShowBeforeEndMinutes;

            cx.ToTakeOver = await db.ShiftHandovers.Include(h => h.Property).Include(h => h.SecurityPost)
                .Where(h => h.IncomingAttendanceId == open.Id && h.TakenOverAt == null)
                .OrderBy(h => h.ShiftEndUtc).FirstOrDefaultAsync();
            if (cx.ToTakeOver == null)
            {
                // Not linked yet (e.g. the outgoing guard submitted after this guard checked in): link now.
                var cand = await CandidatesForIncomingAsync(db, set, open, g);
                foreach (var h in cand)
                {
                    if (await LinkIncomingAsync(db, h, open, g)) { cx.ToTakeOver = h; break; }
                }
            }
            return cx;
        }

        /// <summary>Open handovers at the check-in's property that this guard is the expected relief for (NAN-20 shared rule).</summary>
        private static async Task<List<ShiftHandover>> CandidatesForIncomingAsync(Security_firm_projectContext db, Settings set, Attendance att, User guard)
        {
            if (att.PropertyId == null || att.CheckOutTimestamp != null || !att.IsWithinGeofence) return new();
            var earliest = att.Timestamp.AddHours(-24);
            var list = await db.ShiftHandovers.IgnoreQueryFilters().Include(h => h.Property)
                .Where(h => h.PropertyId == att.PropertyId && h.IncomingAttendanceId == null && h.TakenOverAt == null && h.OverriddenAt == null
                    && (h.Status == Submitted || h.Status == NoRelief || h.Status == AwaitingSupervisor || h.Status == HeldBySupervisor)
                    && h.ShiftEndUtc >= earliest
                    && h.OutgoingAttendanceId != att.Id && (h.OutgoingGuardUserId == null || h.OutgoingGuardUserId != guard.Id))
                .OrderBy(h => h.ShiftEndUtc).ToListAsync();
            var ok = new List<ShiftHandover>();
            foreach (var h in list)
                if (await IsExpectedReliefAsync(db, set, SpecOf(h), guard, att)) ok.Add(h);
            return ok;
        }

        // ------------------------------------------------------------------ posts
        /// <summary>Active security posts the guard is stationed at for this property and shift (best match first). Empty = no post set up.</summary>
        public static async Task<List<int>> PostIdsForGuardAsync(Security_firm_projectContext db, int propertyId, int guardUserId, string? shift, DateTime? checkInUtc = null)
        {
            var orgId = await db.Properties.IgnoreQueryFilters().AsNoTracking().Where(p => p.Id == propertyId).Select(p => p.OrganizationId).FirstOrDefaultAsync();
            // Attendance shift names can be custom ("Morning", "Evening" ...): map to Day/Night, never wildcard.
            var s = await ShiftKind.ResolveAsync(db, orgId, shift, checkInUtc);
            var rows = await (from g in db.SecurityPostGuards.IgnoreQueryFilters().AsNoTracking()
                              join p in db.SecurityPosts.IgnoreQueryFilters().AsNoTracking() on g.SecurityPostId equals p.Id
                              where g.GuardUserId == guardUserId && p.PropertyId == propertyId && p.IsActive
                              select new { p.Id, p.SortOrder, PShift = p.Shift, GShift = g.Shift }).ToListAsync();
            bool Matches(string? eff) => string.IsNullOrWhiteSpace(eff) || eff.Equals("Any", StringComparison.OrdinalIgnoreCase)
                || eff.Equals(s, StringComparison.OrdinalIgnoreCase);
            return rows.Where(r => Matches(string.IsNullOrWhiteSpace(r.GShift) ? r.PShift : r.GShift))
                .OrderBy(r => (string.IsNullOrWhiteSpace(r.GShift) ? r.PShift : r.GShift).Equals(s, StringComparison.OrdinalIgnoreCase) ? 0 : 1)
                .ThenBy(r => r.SortOrder).ThenBy(r => r.Id).Select(r => r.Id).ToList();
        }

        /// <summary>The post two guards share (null = they share none, or one of them has no post, so the handover stays property-level).</summary>
        public static int? SharedPost(IReadOnlyList<int> outgoing, IReadOnlyList<int> incoming)
        {
            foreach (var p in incoming) if (outgoing.Contains(p)) return p;
            return null;
        }

        /// <summary>True when the two guards could be on the same post: either has no post set up, or they share one.</summary>
        public static bool PostsCompatible(IReadOnlyList<int> outgoing, IReadOnlyList<int> incoming) =>
            outgoing.Count == 0 || incoming.Count == 0 || SharedPost(outgoing, incoming) != null;

        public static async Task<string?> PostNameAsync(Security_firm_projectContext db, int? postId) =>
            postId is int pid ? await db.SecurityPosts.IgnoreQueryFilters().AsNoTracking().Where(p => p.Id == pid).Select(p => p.Name).FirstOrDefaultAsync() : null;

        /// <summary>Links a relief check-in to a handover. A no-relief handover becomes Covered with the time to cover. Saves.</summary>
        private static async Task<bool> LinkIncomingAsync(Security_firm_projectContext db, ShiftHandover h, Attendance att, User? guard)
        {
            if (h.IncomingAttendanceId != null) return false;
            if (await db.ShiftHandovers.IgnoreQueryFilters().AnyAsync(x => x.IncomingAttendanceId == att.Id && x.Id != h.Id)) return false;
            h.IncomingAttendanceId = att.Id;
            h.IncomingGuardUserId = guard?.Id;
            h.IncomingGuardId = EmergencyExitService.Trunc(guard != null ? GuardIdentity.CanonicalId(guard) : att.GuardId, 120);
            h.IncomingCheckedInAt = att.Timestamp;
            if (h.Status == NoRelief)
            {
                h.Status = Covered;
                h.CoveredAt = att.Timestamp;
                h.TimeToCoverMinutes = Math.Max(0, (int)Math.Round((att.Timestamp - h.ShiftEndUtc).TotalMinutes));
            }
            h.UpdatedAt = DateTime.UtcNow;
            await db.SaveChangesAsync();
            return true;
        }

        // ------------------------------------------------------------------ hooks: check-in / check-out
        /// <summary>Called after a guard checks in: the check-in becomes the relief for the oldest open handover at that property.</summary>
        public static async Task OnGuardCheckedInAsync(Security_firm_projectContext db, IConfiguration? config, ILogger logger, User guard, Attendance att)
        {
            try
            {
                if (att.PropertyId == null) return;
                var set = Load(config);
                foreach (var h in await CandidatesForIncomingAsync(db, set, att, guard))
                {
                    var wasNoRelief = h.Status == NoRelief;
                    if (!await LinkIncomingAsync(db, h, att, guard)) continue;
                    var property = h.Property ?? await db.Properties.IgnoreQueryFilters().FirstAsync(s => s.Id == h.PropertyId);
                    var who = GuardIdentity.CanonicalId(guard);
                    if (IsVia(h))
                    {
                        // NAN-21: the substitute's check-in receives the supervisor-held handover; they confirm or flag each item.
                        await NotifyAsync(db, logger, h, property, $"{who} checked in at {property.Name} and received the supervisor-held handover from {h.OutgoingGuardId}; they are verifying the items.", "substitute-arrived", who);
                        await NotifyGuardAsync(db, h.OutgoingGuardUserId, h, $"{who} has checked in at {property.Name} and received your handover.", $"/Handovers/Detail?id={h.Id}");
                        await NotifyGuardAsync(db, guard.Id, h, $"Handover from {h.OutgoingGuardId} at {property.Name} (held by your supervisor): confirm or flag each item.", $"/Handovers/TakeOver?id={h.Id}#verify", urgent: true);
                        db.AuditLogs.Add(new AuditLog { Actor = EmergencyExitService.Trunc(who, 256), Category = "Handover", Action = "Handover Received By Substitute",
                            Detail = EmergencyExitService.Trunc($"Handover at {property.Name} ({h.ShiftName} shift, {h.ShiftDate:dd MMM}): {who} checked in and received the supervisor-held handover from {h.OutgoingGuardId}.", 1000),
                            Status = "Success", Timestamp = DateTime.UtcNow, OrganizationId = h.OrganizationId > 0 ? h.OrganizationId : property.OrganizationId, PropertyId = property.Id });
                        await db.SaveChangesAsync();
                        return;
                    }
                    if (wasNoRelief)
                        await NotifyAsync(db, logger, h, property, $"Relief arrived at {property.Name}: {who} checked in {Mins(h.TimeToCoverMinutes)} after the {h.ShiftName} shift ended (outgoing {h.OutgoingGuardId}).", "covered", who, toOutgoing: true);
                    else
                        await NotifyGuardAsync(db, h.OutgoingGuardUserId, h, $"{who} has checked in at {property.Name} to take over your shift.", $"/Handovers/Detail?id={h.Id}");
                    await NotifyGuardAsync(db, guard.Id, h, $"Shift handover from {h.OutgoingGuardId} at {property.Name}: check the items and accept it.", $"/Handovers/TakeOver?id={h.Id}");
                    await db.SaveChangesAsync();
                    return;
                }
                await CreatePendingForOnDutyAsync(db, logger, set, att, guard);
            }
            catch (Exception ex) { logger.LogWarning(ex, "Linking handover for attendance {Id} failed", att.Id); }
        }

        /// <summary>
        /// The incoming guard checked in first: if a guard of the other shift is still on duty at the same post (or property),
        /// a Pending handover is created and linked to both attendance rows. The outgoing guard then hands over, the incoming accepts.
        /// </summary>
        private static async Task CreatePendingForOnDutyAsync(Security_firm_projectContext db, ILogger logger, Settings set, Attendance att, User incoming)
        {
            if (att.PropertyId is not int propertyId || !att.IsWithinGeofence) return;
            var since = DateTime.UtcNow.AddHours(-30);
            // NAN-20: the shift name no longer decides; the incoming guard must be the expected relief (next-shift roster / post).
            var others = await db.Attendance.IgnoreQueryFilters().Include(a => a.Property)
                .Where(a => a.PropertyId == propertyId && a.Id != att.Id && a.CheckOutTimestamp == null && a.Timestamp >= OnDuty.HardCutUtc() && (a.ExtendedUntilUtc ?? a.PlannedEndUtc ?? a.Timestamp.AddHours(OnDuty.FallbackShiftHours)) >= OnDuty.GraceCutUtc()
                    && a.GuardId != att.GuardId)
                .OrderBy(a => a.Timestamp).ToListAsync();
            if (others.Count == 0) return;
            var inPosts = await PostIdsForGuardAsync(db, propertyId, incoming.Id, att.Shift, att.Timestamp);
            foreach (var oa in others)
            {
                if (await db.ShiftHandovers.IgnoreQueryFilters().AnyAsync(x => x.OutgoingAttendanceId == oa.Id)) continue;
                var outGuard = await GuardIdentity.FindGuardAsync(db, oa.GuardId);
                if (outGuard == null || outGuard.Id == incoming.Id) continue;
                var outPosts = await PostIdsForGuardAsync(db, propertyId, outGuard.Id, oa.Shift, oa.Timestamp);
                if (!PostsCompatible(outPosts, inPosts)) continue;
                var property = oa.Property ?? await db.Properties.IgnoreQueryFilters().FirstAsync(s => s.Id == propertyId);
                var orgId = property.OrganizationId;
                var w = await WindowForAsync(db, orgId, oa, outGuard.Id);
                var postId = SharedPost(outPosts, inPosts) ?? (outPosts.Count == 1 ? outPosts[0] : inPosts.Count == 1 ? inPosts[0] : (int?)null);
                if (!await IsExpectedReliefAsync(db, set, new ReliefSpec(orgId, propertyId, postId, w.StartUtc, w.EndUtc, w.Name, outGuard.Id, oa.Id), incoming, att)) continue;
                var h = NewFor(orgId, property, oa, outGuard, w);
                h.Status = Pending;
                h.SecurityPostId = postId;
                db.ShiftHandovers.Add(h);
                await db.SaveChangesAsync();
                if (!await LinkIncomingAsync(db, h, att, incoming)) return;
                h.Property = property;
                var postName = await PostNameAsync(db, h.SecurityPostId);
                var where = postName != null ? $"{postName}, {property.Name}" : property.Name;
                var who = GuardIdentity.CanonicalId(incoming);
                await NotifyGuardAsync(db, outGuard.Id, h, $"{who} has checked in at {where} to relieve you. Hand over the keys and equipment now, then check out once they accept.", $"/Handovers/Submit#arrived-{h.Id}");
                await NotifyGuardAsync(db, incoming.Id, h, $"Waiting for {h.OutgoingGuardId} to hand over the keys and equipment at {where}. You will be asked to accept it.", $"/Handovers/TakeOver?id={h.Id}");
                db.AuditLogs.Add(new AuditLog { Actor = EmergencyExitService.Trunc(who, 256), Category = "Handover", Action = "Handover Pending",
                    Detail = $"Handover at {where} ({h.ShiftName} shift, {h.ShiftDate:dd MMM}): {who} checked in while {h.OutgoingGuardId} is on duty.", Status = "Success", Timestamp = DateTime.UtcNow,
                    OrganizationId = orgId > 0 ? orgId : null, PropertyId = property.Id });
                await db.SaveChangesAsync();
                return;
            }
        }

        /// <summary>Guard check-out rule: the handover must be submitted first (setting Handover:RequiredBeforeCheckOut).</summary>
        public static async Task<string?> CheckOutBlockAsync(Security_firm_projectContext db, IConfiguration? config, Attendance att) =>
            (await CheckOutGateAsync(db, config, att)).Message;

        /// <summary>Result of the check-out gate: Message null = the guard may check out.</summary>
        public sealed record Gate(string? Message, bool NeedsSubmit, ShiftHandover? Handover, bool IncomingBlock = false);

        /// <summary>
        /// Guard check-out rules: (1) the handover must be submitted (RequiredBeforeCheckOut), then (2) the incoming guard must have
        /// accepted it (RequireAcceptedBeforeCheckOut). A supervisor / admin override releases the guard from both.
        /// </summary>
        public static async Task<Gate> CheckOutGateAsync(Security_firm_projectContext db, IConfiguration? config, Attendance att)
        {
            var set = Load(config);
            // Incoming guard: cannot check out while a handover to them is still Pending / Submitted (not accepted, not approved).
            if (set.RequireAcceptedBeforeCheckOut)
            {
                var inc = await db.ShiftHandovers.Include(x => x.SecurityPost)
                    .Where(x => x.IncomingAttendanceId == att.Id && x.TakenOverAt == null && x.OverriddenAt == null
                        && (x.Status == Pending || x.Status == Submitted || x.Status == AwaitingSupervisor || x.Status == HeldBySupervisor))
                    .OrderBy(x => x.Id).FirstOrDefaultAsync();
                if (inc != null)
                {
                    var imsg = inc.SubmittedAt != null
                        ? $"Accept {inc.OutgoingGuardId}'s handover first. You cannot check out until you accept it, or your supervisor approves it."
                        : $"Accept {inc.OutgoingGuardId}'s handover first. They have not handed over yet; once they do you must accept it before you can check out, or your supervisor can approve it.";
                    if (IsVia(inc)) imsg = $"Confirm or flag the items of {inc.OutgoingGuardId}'s handover first (held by your supervisor). You cannot check out until you do, or your supervisor approves it.";
                    return new Gate(imsg, false, inc, true);
                }
            }
            var h = await db.ShiftHandovers.Include(x => x.SecurityPost).FirstOrDefaultAsync(x => x.OutgoingAttendanceId == att.Id);
            if (h?.OverriddenAt != null) return new Gate(null, false, h);
            if (set.RequiredBeforeCheckOut && h?.SubmittedAt == null)
                return new Gate("Submit your shift handover before you check out. If nobody has come to relieve you, still submit it: the supervisor is alerted automatically.", true, h);
            // NAN-21: supervisor-held handover. Automatic leave = go once sent; Permission = go once a supervisor acknowledged.
            if (IsVia(h) && h!.SubmittedAt != null && h.TakenOverAt == null)
            {
                if (h.HeldAt != null) return new Gate(null, false, h);
                var mode = await db.Properties.IgnoreQueryFilters().Where(p => p.Id == h.PropertyId).Select(p => p.LeaveMode).FirstOrDefaultAsync();
                if (NormalizeLeaveMode(mode) == LeaveAutomatic) return new Gate(null, false, h);
                return new Gate("Your handover was sent to the supervisors. This property needs a supervisor to acknowledge it before you leave; you will be notified.", false, h);
            }
            if (set.RequireAcceptedBeforeCheckOut && h?.TakenOverAt == null)
            {
                var msg = h?.IncomingGuardId != null
                    ? $"Your handover is submitted. You can check out once {h.IncomingGuardId} accepts it. If they do not accept, your supervisor can approve it."
                    : "Your handover is submitted, but nobody has taken over yet. You stay on duty until your relief checks in and accepts it, or your supervisor approves the handover.";
                return new Gate(msg, false, h);
            }
            return new Gate(null, false, h);
        }

        /// <summary>
        /// Outgoing guard fallback ("Relief left - ask supervisor to release"): after submitting, when the incoming guard has not accepted,
        /// sends an urgent alert to the property / zone / region supervisors and the admin bell. Once per 10 minutes per handover.
        /// </summary>
        public static async Task<(bool Ok, string Message)> RequestReleaseAsync(Security_firm_projectContext db, ILogger logger, User guard, Attendance att)
        {
            var h = await db.ShiftHandovers.Include(x => x.Property).FirstOrDefaultAsync(x => x.OutgoingAttendanceId == att.Id);
            if (h == null || h.SubmittedAt == null) return (false, "Submit your handover first.");
            if (h.TakenOverAt != null || h.OverriddenAt != null) return (false, "Your handover is already accepted or approved. You can check out.");
            var now = DateTime.UtcNow;
                        if (await db.AuditLogs.AnyAsync(a => a.Action == "Handover Release Requested" && a.Timestamp >= now.AddMinutes(-10) && a.PropertyId == h.PropertyId
                && a.Detail != null && a.Detail.Contains(h.OutgoingGuardId + " asked the supervisor to release them")))
                return (false, "You already asked your supervisor to release you in the last 10 minutes. They have been alerted.");
            var property = h.Property ?? await db.Properties.IgnoreQueryFilters().FirstAsync(p => p.Id == h.PropertyId);
            var left = h.IncomingAttendanceId != null && await db.Attendance.AnyAsync(a => a.Id == h.IncomingAttendanceId && a.CheckOutTimestamp != null);
            var who = guard.Username ?? guard.Email ?? h.OutgoingGuardId;
            var why = h.IncomingGuardId == null ? "nobody has taken over" : left ? $"{h.IncomingGuardId} has left without accepting" : $"{h.IncomingGuardId} has not accepted";
            await NotifyAsync(db, logger, h, property,
                $"URGENT: {h.OutgoingGuardId} asks to be released at {property.Name}: {why} the handover. Approve the handover so they can check out.",
                $"release-{now:yyyyMMddHHmm}", who, toOutgoing: false, urgent: true);
            db.AuditLogs.Add(new AuditLog { Actor = EmergencyExitService.Trunc(who, 256), Category = "Handover", Action = "Handover Release Requested",
                Detail = EmergencyExitService.Trunc($"Handover at {property.Name} ({h.ShiftName} shift, {h.ShiftDate:dd MMM}): {h.OutgoingGuardId} asked the supervisor to release them ({why}).", 1000),
                Status = "Warning", Timestamp = now, OrganizationId = h.OrganizationId > 0 ? h.OrganizationId : property.OrganizationId, PropertyId = property.Id });
            await db.SaveChangesAsync();
            return (true, "Your supervisor and admin have been alerted to release you. Stay on site until they respond.");
        }

        // ------------------------------------------------------------------ NAN-21: supervisor-held handover
        /// <summary>
        /// The relief has not checked in: the outgoing guard sends the (submitted) handover to every supervisor linked to the property.
        /// HandoverType becomes ViaSupervisor and the status AwaitingSupervisor. Refused when a relief is already linked.
        /// Under LeaveMode Automatic the guard may check out straight away; under Permission only after a supervisor acknowledges.
        /// </summary>
        public static async Task<(bool Ok, string Message)> SendToSupervisorAsync(Security_firm_projectContext db, ILogger logger, User guard, Attendance att)
        {
            var h = await db.ShiftHandovers.Include(x => x.Property).FirstOrDefaultAsync(x => x.OutgoingAttendanceId == att.Id);
            if (h == null || h.SubmittedAt == null) return (false, "Fill in and submit the handover first.");
            if (h.TakenOverAt != null || h.OverriddenAt != null) return (false, "Your handover is already accepted or approved. You can check out.");
            if (IsVia(h)) return (false, "Your handover is already with the supervisors.");
            if (h.IncomingAttendanceId != null) return (false, $"{h.IncomingGuardId} has checked in to relieve you: hand over to them directly.");
            var property = h.Property ?? await db.Properties.IgnoreQueryFilters().FirstAsync(p => p.Id == h.PropertyId);
            var now = DateTime.UtcNow;
            h.HandoverType = TypeViaSupervisor;
            h.SentToSupervisorAt = now;
            h.Status = AwaitingSupervisor;
            h.UpdatedAt = now;
            var mode = NormalizeLeaveMode(property.LeaveMode);
            var who = GuardIdentity.CanonicalId(guard);
            await NotifyAsync(db, logger, h, property,
                $"Handover sent to supervisors: {h.OutgoingGuardId} at {Where(h)} ({h.ShiftName} shift) - the relief has not checked in. Acknowledge it and pick a substitute."
                + (mode == LeaveAutomatic ? " The guard may leave now (automatic leave)." : " The guard waits for your acknowledgement before leaving."),
                "via-supervisor", who, urgent: true);
            db.AuditLogs.Add(new AuditLog { Actor = EmergencyExitService.Trunc(who, 256), Category = "Handover", Action = "Handover Sent To Supervisor",
                Detail = EmergencyExitService.Trunc($"Handover at {property.Name} ({h.ShiftName} shift, {h.ShiftDate:dd MMM}): {h.OutgoingGuardId} sent the handover to the supervisors (relief not checked in; leave mode {mode}).", 1000),
                Status = "Warning", Timestamp = now, OrganizationId = h.OrganizationId > 0 ? h.OrganizationId : property.OrganizationId, PropertyId = property.Id });
            await db.SaveChangesAsync();
            return (true, mode == LeaveAutomatic
                ? "Handover sent to your supervisors. This property allows you to check out now."
                : "Handover sent to your supervisors. You can check out once one of them acknowledges it; you will be notified.");
        }

        /// <summary>Supervisor / operations user who may act on this handover's property (all linked supervisors are equal).</summary>
        public static async Task<string?> CanHandleAsync(Security_firm_projectContext db, ClaimsPrincipal user, ShiftHandover h)
        {
            var isSup = SupervisorScope.IsScoped(user);
            if (isSup && !await SupervisorScope.CanSeePropertyAsync(db, user, h.PropertyId)) return "That property is outside your area.";
            if (!isSup && !OpsAccess.IsOrgOperator(user)) return "You cannot handle handovers.";
            return null;
        }

        /// <summary>
        /// First supervisor to acknowledge holds the handover (atomic: only one wins). Optionally assigns the substitute at once.
        /// The others see "handled by" (their alerts are marked handled). The outgoing guard is told and, under Permission, released.
        /// </summary>
        public static async Task<(bool Ok, string Message)> AcknowledgeAsync(Security_firm_projectContext db, ILogger logger, ClaimsPrincipal user, ShiftHandover h, int? substituteUserId)
        {
            if (!IsVia(h)) return (false, "This handover was not sent to the supervisors.");
            if (h.TakenOverAt != null || h.OverriddenAt != null) return (false, "This handover is already closed.");
            var deny = await CanHandleAsync(db, user, h);
            if (deny != null) return (false, deny);
            var me = EmergencyExitService.Trunc(user.Identity?.Name ?? "unknown", 256);
            var now = DateTime.UtcNow;
            var won = await db.ShiftHandovers.IgnoreQueryFilters().Where(x => x.Id == h.Id && x.HeldAt == null)
                .ExecuteUpdateAsync(s => s.SetProperty(x => x.HeldAt, now).SetProperty(x => x.HeldBy, me)
                    .SetProperty(x => x.Status, x => x.TakenOverAt == null ? HeldBySupervisor : x.Status).SetProperty(x => x.UpdatedAt, now));
            if (won == 0)
            {
                var cur = await db.ShiftHandovers.IgnoreQueryFilters().AsNoTracking().Where(x => x.Id == h.Id).Select(x => new { x.HeldBy, x.HeldAt }).FirstAsync();
                return (false, $"Already handled by {cur.HeldBy} at {Eat(cur.HeldAt, "HH:mm")} EAT.");
            }
            await db.Entry(h).ReloadAsync();
            var property = h.Property ?? await db.Properties.IgnoreQueryFilters().FirstAsync(p => p.Id == h.PropertyId);
            db.AuditLogs.Add(new AuditLog { Actor = me, Category = "Handover", Action = "Handover Held By Supervisor",
                Detail = EmergencyExitService.Trunc($"Handover at {property.Name} ({h.ShiftName} shift, {h.ShiftDate:dd MMM}) from {h.OutgoingGuardId} acknowledged and held by {me}.", 1000),
                Status = "Success", Timestamp = now, OrganizationId = h.OrganizationId > 0 ? h.OrganizationId : property.OrganizationId, PropertyId = property.Id });
            var leave = h.OutgoingCheckedOutAt == null ? " You can check out now." : "";
            await NotifyGuardAsync(db, h.OutgoingGuardUserId, h, $"{me} acknowledged your handover at {property.Name} and is holding it until the substitute arrives.{leave}", $"/Handovers/Submit#held-{h.Id}");
            await db.SaveChangesAsync();
            await NotifyHandledAsync(db, user, h, "acknowledged the handover and is holding it");
            var msg = $"You are holding the handover from {h.OutgoingGuardId}.";
            if (substituteUserId is int sid && sid > 0)
            {
                var (ok, m) = await AssignSubstituteAsync(db, logger, user, h, sid);
                msg += " " + m;
                if (!ok) return (true, msg);
            }
            return (true, msg);
        }

        /// <summary>NAN-21: the acknowledge / assign-substitute panel shown on the handover detail and supervisor list.</summary>
        public sealed class ViaPanelVm
        {
            public ShiftHandover H { get; set; } = null!;
            public List<SubstituteOption> Options { get; set; } = new();
            public bool CanAct { get; set; }
            public string? ReturnUrl { get; set; }
            public bool Compact { get; set; }
        }

        /// <summary>A guard the supervisor can pick as substitute (off duty, not leaving). Suggested = rostered next / assigned here.</summary>
        public sealed record SubstituteOption(int UserId, string Id, string Label, string Group, bool Suggested);

        public static async Task<List<SubstituteOption>> SubstituteOptionsAsync(Security_firm_projectContext db, ClaimsPrincipal user, ShiftHandover h)
        {
            var orgId = h.OrganizationId;
            var scope = EmergencyExitService.ScopePropertyIds(db, user);
            var props = await db.Properties.IgnoreQueryFilters().AsNoTracking().Where(p => p.OrganizationId == orgId).Select(p => new { p.Id, p.Name }).ToListAsync();
            var guards = await db.Users.IgnoreQueryFilters().AsNoTracking().Where(u => u.Role == "Guard" && u.OrganizationId == orgId && u.Id != h.OutgoingGuardUserId && !u.IsDisabled).ToListAsync();
            if (scope != null) guards = guards.Where(g => g.AssignedPropertyId == null || scope.Contains(g.AssignedPropertyId.Value) || g.AssignedPropertyId == h.PropertyId).ToList();
            var since = DateTime.UtcNow.AddHours(-16);
            // NAN-43: suspended guards are left out; off / on leave / resting ones are marked with a warning (still selectable).
            var nowEatSub = PatrolService.ToEat(DateTime.UtcNow);
            var avail = await GuardAvailability.ForAsync(db, orgId, guards, nowEatSub, nowEatSub.AddHours(OnDuty.FallbackShiftHours));
            var open = await db.Attendance.IgnoreQueryFilters().AsNoTracking().Where(a => a.CheckOutTimestamp == null && a.Timestamp >= OnDuty.HardCutUtc() && (a.ExtendedUntilUtc ?? a.PlannedEndUtc ?? a.Timestamp.AddHours(OnDuty.FallbackShiftHours)) >= OnDuty.GraceCutUtc()).Select(a => a.GuardId.ToLower()).ToListAsync();
            var leaving = await db.EmergencyExitRequests.IgnoreQueryFilters().AsNoTracking().Where(r => r.OrganizationId == orgId && (r.Status == "Pending" || (r.Status == "Approved" && r.ReviewedAt >= since)))
                .Select(r => r.GuardId).ToListAsync();
            var exp = await ExpectedReliefAsync(db, SpecOf(h) with { SubstituteGuardUserId = null });
            var list = new List<(int Rank, SubstituteOption O)>();
            foreach (var g in guards)
            {
                var id = GuardIdentity.CanonicalId(g);
                var keys = EmergencyExitService.GuardKeys(g);
                if (leaving.Contains(id) || open.Any(k => keys.Contains(k))) continue;
                if (avail.TryGetValue(g.Id, out var av) && av.Blocked) continue;
                var at = g.AssignedPropertyId is int ap ? props.FirstOrDefault(p => p.Id == ap)?.Name : null;
                var rostered = exp.GuardIds.Contains(g.Id);
                var rank = rostered ? 0 : g.AssignedPropertyId == h.PropertyId ? 1 : g.AssignedPropertyId == null ? 2 : 3;
                var group = rank switch { 0 => "Rostered for the next shift", 1 => "Assigned to this property", 2 => "Unassigned", _ => "Other properties" };
                var label = (g.WorkId != null ? $"{id} ({g.WorkId})" : id) + (at != null && rank != 1 ? $" - {at}" : "")
                    + (avail.TryGetValue(g.Id, out var avw) && avw.Warning != null ? " ⚠ " + avw.Warning : "");
                list.Add((rank, new SubstituteOption(g.Id, id, label, group, rank <= 1)));
            }
            return list.OrderBy(x => x.Rank).ThenBy(x => x.O.Id, StringComparer.OrdinalIgnoreCase).Select(x => x.O).ToList();
        }

        /// <summary>
        /// The supervisor holding the handover (or any linked supervisor once it is held) picks the substitute. The substitute may check
        /// in at this property (check-in property rule), is notified, and an open check-in here is linked straight away.
        /// </summary>
        public static async Task<(bool Ok, string Message)> AssignSubstituteAsync(Security_firm_projectContext db, ILogger logger, ClaimsPrincipal user, ShiftHandover h, int substituteUserId)
        {
            if (!IsVia(h)) return (false, "This handover was not sent to the supervisors.");
            if (h.TakenOverAt != null || h.OverriddenAt != null) return (false, "This handover is already closed.");
            if (h.HeldAt == null) return (false, "Acknowledge the handover first.");
            if (h.IncomingAttendanceId != null) return (false, $"{h.IncomingGuardId} has already checked in and received it.");
            var deny = await CanHandleAsync(db, user, h);
            if (deny != null) return (false, deny);
            var options = await SubstituteOptionsAsync(db, user, h);
            var pick = options.FirstOrDefault(o => o.UserId == substituteUserId);
            if (pick == null) return (false, "That guard is not available (on duty, leaving or outside your area).");
            var me = EmergencyExitService.Trunc(user.Identity?.Name ?? "unknown", 256);
            var now = DateTime.UtcNow;
            var previous = h.SubstituteGuardUserId;
            h.SubstituteGuardUserId = pick.UserId;
            h.SubstituteGuardId = EmergencyExitService.Trunc(pick.Id, 120);
            h.SubstituteAssignedBy = me;
            h.SubstituteAssignedAt = now;
            h.UpdatedAt = now;
            var property = h.Property ?? await db.Properties.IgnoreQueryFilters().FirstAsync(p => p.Id == h.PropertyId);
            h.Property = property;
            db.AuditLogs.Add(new AuditLog { Actor = me, Category = "Handover", Action = "Handover Substitute Assigned",
                Detail = EmergencyExitService.Trunc($"Handover at {property.Name} ({h.ShiftName} shift, {h.ShiftDate:dd MMM}): {me} assigned {pick.Id} as substitute for {h.OutgoingGuardId}" + (previous != null && previous != pick.UserId ? " (replacing the earlier pick)" : "") + ".", 1000),
                Status = "Success", Timestamp = now, OrganizationId = h.OrganizationId > 0 ? h.OrganizationId : property.OrganizationId, PropertyId = property.Id });
            await NotifyGuardAsync(db, pick.UserId, h, $"URGENT: you are the substitute at {Where(h)} for {h.OutgoingGuardId}. Go there and check in; the handover attaches automatically and you confirm or flag each item.", $"/AttendancePages/CheckIn#substitute-{h.Id}", urgent: true);
            await db.SaveChangesAsync();
            await NotifyHandledAsync(db, user, h, $"assigned {pick.Id} as substitute");

            // Already on site (open in-geofence check-in here)? Link now.
            var sub = await db.Users.IgnoreQueryFilters().FirstOrDefaultAsync(u => u.Id == pick.UserId);
            if (sub != null)
            {
                var a = await EmergencyExitService.OpenCheckInAsync(db, EmergencyExitService.GuardKeys(sub));
                if (a != null && a.PropertyId == h.PropertyId && a.IsWithinGeofence && a.Timestamp >= DateTime.UtcNow.AddHours(-30))
                    await OnGuardCheckedInAsync(db, null, logger, sub, a);
            }
            return (true, $"{pick.Id} is the substitute and has been notified.");
        }

        public static async Task OnGuardCheckedOutAsync(Security_firm_projectContext db, ILogger logger, int attendanceId, DateTime checkOutUtc)
        {
            try
            {
                var h = await db.ShiftHandovers.IgnoreQueryFilters().FirstOrDefaultAsync(x => x.OutgoingAttendanceId == attendanceId);
                if (h == null) return;
                h.OutgoingCheckedOutAt = checkOutUtc;
                h.ExtraMinutes = Math.Max(0, (int)Math.Round((checkOutUtc - h.ShiftEndUtc).TotalMinutes));
                h.UpdatedAt = DateTime.UtcNow;
                await db.SaveChangesAsync();
            }
            catch (Exception ex) { logger.LogWarning(ex, "Recording handover check-out for attendance {Id} failed", attendanceId); }
        }

        // ------------------------------------------------------------------ outgoing submit
        public static async Task<(bool Ok, string Message, ShiftHandover? Handover)> SubmitAsync(
            Security_firm_projectContext db, IConfiguration? config, ILogger logger, User guard, Attendance att,
            string? propertyStatus, string? notes, List<ChecklistAnswer> answers)
        {
            if (att.PropertyId == null) return (false, "Your check-in has no property.", null);
            if (answers.Any(a => a.Status.Length == 0)) return (false, "Mark every checklist item as Present, Missing or Damaged.", null);
            propertyStatus = string.Equals(propertyStatus, "Issues", StringComparison.OrdinalIgnoreCase) ? "Issues" : "Normal";
            notes = (notes ?? "").Trim();
            if (propertyStatus == "Issues" && notes.Length == 0) return (false, "Describe the issues in the note.", null);

            var property = att.Property ?? await db.Properties.FirstAsync(s => s.Id == att.PropertyId);
            var orgId = property.OrganizationId;
            var w = await WindowForAsync(db, orgId, att, guard.Id);
            var now = DateTime.UtcNow;
            var h = await db.ShiftHandovers.FirstOrDefaultAsync(x => x.OutgoingAttendanceId == att.Id);
            if (h?.SubmittedAt != null) return (false, "You already submitted the handover for this shift.", h);
            if (h == null)
            {
                h = NewFor(orgId, property, att, guard, w);
                var myPosts = await PostIdsForGuardAsync(db, property.Id, guard.Id, att.Shift, att.Timestamp);
                h.SecurityPostId = myPosts.Count > 0 ? myPosts[0] : (int?)null;
                db.ShiftHandovers.Add(h);
            }
            var wasPending = h.Status == Pending;
            if (wasPending) h.Status = Submitted;
            h.PropertyStatus = propertyStatus;
            h.OutgoingNotes = notes.Length == 0 ? null : EmergencyExitService.Trunc(notes, 1000);
            h.OutgoingChecklistJson = ToJson(answers);
            h.SummaryJson = ToJson(await BuildSummaryAsync(db, property.Id, w.StartUtc, now));
            h.SubmittedAt = now;
            h.UpdatedAt = now;
            await db.SaveChangesAsync();

            // The relief checked in first (Pending handover): tell them to take over now.
            if (wasPending && h.IncomingGuardUserId is int inc)
            {
                h.Property = property;
                h.SecurityPost = h.SecurityPostId is int spid ? await db.SecurityPosts.IgnoreQueryFilters().FirstOrDefaultAsync(p => p.Id == spid) : null;
                await NotifyGuardAsync(db, inc, h, $"{h.OutgoingGuardId} has handed over at {Where(h)}. Check the keys and equipment and accept the handover.", $"/Handovers/TakeOver?id={h.Id}#ready");
                await db.SaveChangesAsync();
            }

            // A relief who already checked in is linked straight away.
            var set = Load(config);
            if (h.IncomingAttendanceId == null)
            {
                // NAN-20: only the expected relief (next-shift roster / post) who is on duty here now; no 60-min cut-off.
                var spec = SpecOf(h);
                var exp = await ExpectedReliefAsync(db, spec);
                var since = now.AddHours(-30);
                var relief = await db.Attendance.IgnoreQueryFilters().Where(a => a.PropertyId == property.Id && a.Id != att.Id
                        && a.CheckOutTimestamp == null && a.Timestamp >= OnDuty.HardCutUtc() && (a.ExtendedUntilUtc ?? a.PlannedEndUtc ?? a.Timestamp.AddHours(OnDuty.FallbackShiftHours)) >= OnDuty.GraceCutUtc())
                    .OrderBy(a => a.Timestamp).ToListAsync();
                foreach (var a in relief)
                {
                    var rg = await GuardIdentity.FindGuardAsync(db, a.GuardId);
                    if (rg == null || rg.Id == guard.Id) continue;
                    if (!await IsExpectedReliefAsync(db, set, spec, rg, a, exp)) continue;
                    if (await LinkIncomingAsync(db, h, a, rg))
                    {
                        if (rg != null) await NotifyGuardAsync(db, rg.Id, h, $"Shift handover from {h.OutgoingGuardId} at {property.Name}: check the items and accept it.", $"/Handovers/TakeOver?id={h.Id}");
                        await db.SaveChangesAsync();
                        break;
                    }
                }
            }

            var bad = answers.Where(a => a.Status != Present).ToList();
            if (propertyStatus == "Issues" || bad.Count > 0)
            {
                var what = string.Join("; ", bad.Select(a => $"{a.Item} {a.Status.ToLower()}"));
                await NotifyAsync(db, logger, h, property,
                    $"Handover at {property.Name} ({h.ShiftName}) by {h.OutgoingGuardId} reports issues: {(notes.Length > 0 ? notes : "")}{(what.Length > 0 ? " [" + what + "]" : "")}",
                    "outgoing-issues", h.OutgoingGuardId);
            }
            db.AuditLogs.Add(new AuditLog { Actor = EmergencyExitService.Trunc(h.OutgoingGuardId, 256), Category = "Handover", Action = "Handover Submitted",
                Detail = $"Handover at {property.Name} ({h.ShiftName} shift {h.ShiftDate:dd MMM}, ends {Eat(h.ShiftEndUtc)} EAT); property {propertyStatus}.", Status = "Success", Timestamp = now,
                OrganizationId = h.OrganizationId > 0 ? h.OrganizationId : property.OrganizationId, PropertyId = property.Id });
            await db.SaveChangesAsync();
            var tail = h.IncomingGuardId != null ? $" {h.IncomingGuardId} can now take over." : " The next guard will see it when they check in.";
            return (true, "Handover submitted." + tail, h);
        }

        public static ShiftHandover NewFor(int orgId, Property property, Attendance att, User? guard, Window w) => new()
        {
            OrganizationId = orgId, PropertyId = property.Id, ShiftDate = w.EatDate.Date, ShiftName = EmergencyExitService.Trunc(w.Name, 60),
            ShiftStartUtc = w.StartUtc, ShiftEndUtc = w.EndUtc,
            OutgoingGuardUserId = guard?.Id, OutgoingGuardId = EmergencyExitService.Trunc(guard != null ? GuardIdentity.CanonicalId(guard) : att.GuardId, 120),
            OutgoingAttendanceId = att.Id, Status = Submitted, CreatedAt = DateTime.UtcNow
        };

        /// <summary>Text for the post of a handover, e.g. "Main Gate, Beven Estate".</summary>
        public static string Where(ShiftHandover h) =>
            h.SecurityPost?.Name is string n && n.Length > 0 ? $"{n}, {h.Property?.Name}" : (h.Property?.Name ?? "the property");

        // ------------------------------------------------------------------ incoming takeover
        public static async Task<(bool Ok, string Message)> TakeOverAsync(
            Security_firm_projectContext db, ILogger logger, ShiftHandover h, User guard, List<ChecklistAnswer> answers, bool withIssues, string? description)
        {
            if (h.TakenOverAt != null) return (false, "This handover was already taken over.");
            if (h.IncomingGuardUserId != guard.Id) return (false, "This handover is not waiting for you.");
            if (h.Status == Pending && h.SubmittedAt == null) return (false, $"Wait for {h.OutgoingGuardId} to hand over the keys and equipment first. You will be notified.");
            // NAN-21: a supervisor-held handover is verified item by item (Confirm / Flag against the outgoing guard's tick).
            var via = IsVia(h);
            if (via)
            {
                if (answers.Any(a => a.Verdict != Confirmed && a.Verdict != Flagged)) return (false, "Confirm or flag every item.");
                if (answers.Any(a => a.Verdict == Flagged && string.IsNullOrWhiteSpace(a.Note))) return (false, "Add a note to every flagged item.");
                if (answers.Any(a => a.Verdict == Flagged)) withIssues = true;
            }
            else if (answers.Any(a => a.Status.Length == 0)) return (false, "Mark every checklist item as Present, Missing or Damaged.");
            description = (description ?? "").Trim();
            var bad = via ? answers.Where(a => a.Verdict == Flagged).ToList() : answers.Where(a => a.Status != Present).ToList();
            if (!via && bad.Count > 0 && !withIssues) return (false, "Some items are missing or damaged: choose \"Accept with issues\" and describe them.");
            if (via && withIssues && description.Length == 0 && bad.Count > 0)
                description = "Flagged at verification: " + string.Join("; ", bad.Select(a => $"{a.Item} ({a.Note})"));
            if (withIssues && description.Length == 0) return (false, "Describe the issues before accepting with issues.");

            var property = h.Property ?? await db.Properties.FirstAsync(s => s.Id == h.PropertyId);
            var now = DateTime.UtcNow;
            h.IncomingChecklistJson = ToJson(answers);
            h.IncomingNotes = description.Length == 0 ? null : EmergencyExitService.Trunc(description, 1000);
            h.TakenOverAt = now;
            h.Status = withIssues ? AcceptedWithIssues : Accepted;
            h.UpdatedAt = now;

            // Items that differ from what the outgoing guard reported.
            var outA = Answers(h.OutgoingChecklistJson).ToDictionary(a => a.Item, a => a.Status, StringComparer.OrdinalIgnoreCase);
            var diffs = answers.Where(a => outA.TryGetValue(a.Item, out var o) && o != a.Status).Select(a => $"{a.Item}: outgoing {outA[a.Item].ToLower()}, incoming {a.Status.ToLower()}").ToList();

            if (withIssues)
            {
                var who = GuardIdentity.CanonicalId(guard);
                var desc = $"Shift handover issue at {property.Name} ({h.ShiftName} shift {Eat(h.ShiftEndUtc, "dd MMM")}): {description}"
                    + (bad.Count > 0 ? " Items: " + string.Join("; ", bad.Select(a => $"{a.Item} {(via ? "flagged" : a.Status.ToLower())}{(a.Note != null ? " (" + a.Note + ")" : "")}")) + "." : "")
                    + (diffs.Count > 0 ? " Differs from outgoing: " + string.Join("; ", diffs) + "." : "")
                    + $" Outgoing {h.OutgoingGuardId}, incoming {who}.";
                var ob = new DigitalOB
                {
                    GuardId = who, PropertyId = property.Id, IncidentType = ObIncidentType, EntryType = "Incident",
                    Description = EmergencyExitService.Trunc(desc, 1000), Timestamp = now, Priority = "Medium",
                    Shift = h.ShiftName == "Night" ? "Night" : "Day", Status = "Open"
                };
                db.DigitalOB.Add(ob);
                await db.SaveChangesAsync();
                h.IssueOBId = ob.Id;
                await db.SaveChangesAsync();
                if (via)
                    await NotifyAsync(db, logger, h, property, $"Substitute {who} flagged items in the supervisor-held handover from {h.OutgoingGuardId} at {property.Name}: {description}", "issues", who, toOutgoing: false, urgent: true);
                else
                    await NotifyAsync(db, logger, h, property, $"Handover at {property.Name} accepted with issues by {who}: {description}", "issues", who, toOutgoing: true);
            }
            db.AuditLogs.Add(new AuditLog { Actor = EmergencyExitService.Trunc(GuardIdentity.CanonicalId(guard), 256), Category = "Handover",
                Action = "Handover Taken Over",
                Detail = EmergencyExitService.Trunc($"Handover at {property.Name} ({h.ShiftName} shift, {h.ShiftDate:dd MMM}) from {h.OutgoingGuardId}." + (via ? $" Supervisor-held (by {h.HeldBy ?? "nobody"}); verified by the substitute: {answers.Count(a => a.Verdict == Confirmed)} confirmed, {bad.Count} flagged." : "") + (withIssues ? " Accepted with issues." : "") + (diffs.Count > 0 ? " Differences: " + string.Join("; ", diffs) : ""), 1000),
                Status = withIssues ? "Warning" : "Success", Timestamp = now, OrganizationId = h.OrganizationId > 0 ? h.OrganizationId : property.OrganizationId, PropertyId = property.Id });
            await db.SaveChangesAsync();
            if (via && !withIssues)
                await NotifyAsync(db, logger, h, property, $"Substitute {GuardIdentity.CanonicalId(guard)} verified the supervisor-held handover from {h.OutgoingGuardId} at {property.Name}: all items confirmed.", "verified", GuardIdentity.CanonicalId(guard));
            if (via) await db.SaveChangesAsync();
            return (true, withIssues ? "Handover accepted with issues. Your supervisor has been alerted and an OB entry was added." : "Handover accepted. Have a good shift.");
        }

        // ------------------------------------------------------------------ review
        public static async Task<(bool Ok, string Message)> SignOffAsync(Security_firm_projectContext db, ClaimsPrincipal user, ShiftHandover h, string? note)
        {
            if (h.ReviewedAt != null) return (false, $"Already signed off by {h.ReviewedBy}.");
            var isSup = SupervisorScope.IsScoped(user);
            if (isSup && !await SupervisorScope.CanSeePropertyAsync(db, user, h.PropertyId)) return (false, "That property is outside your area.");
            if (!isSup && !OpsAccess.IsOrgOperator(user)) return (false, "You can't sign off handovers.");
            h.ReviewedBy = EmergencyExitService.Trunc(user.Identity?.Name ?? "unknown", 120);
            h.ReviewedRole = isSup ? "Supervisor" : (OpsAccess.IsOpsAdmin(user) ? "Operations" : "Admin");
            h.ReviewedAt = DateTime.UtcNow;
            note = (note ?? "").Trim();
            h.ReviewNote = note.Length == 0 ? null : EmergencyExitService.Trunc(note, 500);
            h.UpdatedAt = DateTime.UtcNow;
            db.AuditLogs.Add(new AuditLog { Actor = h.ReviewedBy, Category = "Handover", Action = "Handover Signed Off",
                Detail = $"Handover at {h.Property?.Name ?? "the property"} ({h.ShiftName} shift, {h.ShiftDate:dd MMM}) ({StatusLabel(h.Status)}) signed off by {h.ReviewedRole}." + (h.ReviewNote != null ? " Note: " + h.ReviewNote : ""), Status = "Success", Timestamp = DateTime.UtcNow,
                OrganizationId = h.OrganizationId > 0 ? h.OrganizationId : null, PropertyId = h.PropertyId });
            await db.SaveChangesAsync();
            await NotifyHandledAsync(db, user, h, $"signed off ({StatusLabel(h.Status)})" + (h.ReviewNote != null ? ". Note: " + h.ReviewNote : "."));
            return (true, "Handover signed off.");
        }

        // ------------------------------------------------------------------ supervisor override
        /// <summary>
        /// Supervisor / admin approves the handover and releases the outgoing guard to check out (used when the incoming guard
        /// does not accept, or never shows). A reason is required; the override is audit logged and both guards are told.
        /// </summary>
        public static async Task<(bool Ok, string Message)> OverrideAsync(Security_firm_projectContext db, ILogger logger, ClaimsPrincipal user, ShiftHandover h, string? reason)
        {
            if (h.TakenOverAt != null) return (false, "The incoming guard already accepted this handover.");
            if (h.OverriddenAt != null) return (false, $"Already approved by {h.OverriddenBy}.");
            var isSup = SupervisorScope.IsScoped(user);
            if (isSup && !await SupervisorScope.CanSeePropertyAsync(db, user, h.PropertyId)) return (false, "That property is outside your area.");
            if (!isSup && !OpsAccess.IsOrgOperator(user)) return (false, "You cannot approve handovers.");
            reason = (reason ?? "").Trim();
            if (reason.Length < 3) return (false, "Give a reason before you approve the handover.");
            var now = DateTime.UtcNow;
            h.OverriddenBy = EmergencyExitService.Trunc(user.Identity?.Name ?? "unknown", 256);
            h.OverriddenAt = now;
            h.OverrideReason = EmergencyExitService.Trunc(reason, 500);
            if (h.Status is Pending or Submitted or NoRelief or Covered or AwaitingSupervisor or HeldBySupervisor) h.Status = ApprovedBySupervisor;
            h.UpdatedAt = now;
            var property = h.Property ?? await db.Properties.IgnoreQueryFilters().FirstAsync(s => s.Id == h.PropertyId);
            db.AuditLogs.Add(new AuditLog { Actor = h.OverriddenBy, Category = "Handover", Action = "Handover Override",
                Detail = EmergencyExitService.Trunc($"Handover at {property.Name} ({h.ShiftName} shift, {h.ShiftDate:dd MMM}) approved by {h.OverriddenBy} without the incoming guard accepting; {h.OutgoingGuardId} released to check out. Incoming: {h.IncomingGuardId ?? "none"}. Reason: {h.OverrideReason}", 1000),
                Status = "Warning", Timestamp = now, OrganizationId = h.OrganizationId > 0 ? h.OrganizationId : property.OrganizationId, PropertyId = property.Id });
            await NotifyGuardAsync(db, h.OutgoingGuardUserId, h, $"Your supervisor approved the handover at {property.Name}. You can check out now.", $"/AttendancePages/CheckOut#handover-{h.Id}-released");
            await NotifyGuardAsync(db, h.IncomingGuardUserId, h, $"Your supervisor approved the handover from {h.OutgoingGuardId} at {property.Name}. Check the keys and equipment yourself and report any issue.", $"/Handovers/TakeOver?id={h.Id}#approved");
            await db.SaveChangesAsync();
            await NotifyHandledAsync(db, user, h, $"approved the handover and released {h.OutgoingGuardId} to check out. Reason: {h.OverrideReason}");
            return (true, $"Handover approved. {h.OutgoingGuardId} can check out.");
        }

        // ------------------------------------------------------------------ visibility
        /// <summary>
        /// Handovers the caller may read: admins / operations = their organisation; supervisors = their scoped properties;
        /// clients = their own properties; property admins = properties of their properties; guards = their own handovers.
        /// </summary>
        public static async Task<IQueryable<ShiftHandover>> VisibleAsync(Security_firm_projectContext db, ClaimsPrincipal user)
        {
            var q = db.ShiftHandovers.Include(h => h.Property).ThenInclude(s => s!.Zone).Include(h => h.SecurityPost).AsQueryable();
            var orgId = ShiftResolver.OrgIdOf(user);
            if (user.IsInRole("SuperAdmin") && orgId <= 0) return q;
            q = q.Where(h => h.OrganizationId == orgId);
            if (OpsAccess.IsOrgOperator(user)) return q;
            if (user.IsInRole("Supervisor"))
            {
                var ids = await SupervisorScope.VisiblePropertyIdsAsync(db, user) ?? new List<int>();
                return q.Where(h => ids.Contains(h.PropertyId));
            }
            if (user.IsInRole("Client"))
            {
                var ids = (await ClientScope.ResolveAsync(db, user.Identity?.Name)).Properties.Select(s => s.Id).ToList();
                return q.Where(h => ids.Contains(h.PropertyId));
            }
            if (user.IsInRole(OpsAccess.PropertyAdmin))
            {
                var uid = PropertyPortal.UserId(user);
                var propIds = await db.PropertyAdmins.Where(pa => pa.UserId == uid).Select(pa => pa.PropertyId).ToListAsync();
                return q.Where(h => propIds.Contains(h.PropertyId));
            }
            if (user.IsInRole("Guard"))
            {
                var g = await GuardIdentity.FindGuardAsync(db, user.Identity?.Name);
                var gid = g?.Id ?? -1;
                return q.Where(h => h.OutgoingGuardUserId == gid || h.IncomingGuardUserId == gid || h.SubstituteGuardUserId == gid);
            }
            return q.Where(h => false);
        }

        public static bool CanSignOff(ClaimsPrincipal user) =>
            OpsAccess.IsOrgOperator(user) || user.IsInRole("Supervisor");

        // ------------------------------------------------------------------ stats (cards + report)
        public sealed class Stats
        {
            public int Total { get; set; }
            public int OnTime { get; set; }
            public int WithIssues { get; set; }
            public int NoReliefCount { get; set; }
            public int NoReliefOpen { get; set; }
            public int PendingReview { get; set; }
            public int WaitingRelief { get; set; }
            public int ExtraMinutes { get; set; }
            public double? AvgTimeToCover { get; set; }
            public int OnTimePct => Total == 0 ? 0 : (int)Math.Round(100.0 * OnTime / Total);
        }

        /// <summary>On time = relief checked in (or took over) no later than the no-relief limit and never marked no relief.</summary>
        public static bool IsOnTime(ShiftHandover h, Settings s) =>
            h.NoReliefAt == null && (h.IncomingCheckedInAt ?? h.TakenOverAt) is DateTime t && t <= h.ShiftEndUtc.AddMinutes(s.NoReliefMinutes);

        public static Stats StatsOf(IReadOnlyCollection<ShiftHandover> rows, Settings s) => new()
        {
            Total = rows.Count,
            OnTime = rows.Count(h => IsOnTime(h, s)),
            WithIssues = rows.Count(HasIssues),
            NoReliefCount = rows.Count(h => h.NoReliefAt != null),
            NoReliefOpen = rows.Count(h => h.Status == NoRelief),
            PendingReview = rows.Count(h => h.ReviewedAt == null && h.Status != Submitted && h.Status != Pending),
            WaitingRelief = rows.Count(h => h.Status == Submitted && h.IncomingAttendanceId == null),
            ExtraMinutes = rows.Sum(h => h.ExtraMinutes ?? 0),
            AvgTimeToCover = rows.Any(h => h.TimeToCoverMinutes != null)
                ? Math.Round(rows.Where(h => h.TimeToCoverMinutes != null).Average(h => (double)h.TimeToCoverMinutes!.Value), 0)
                : (double?)null
        };

        // ------------------------------------------------------------------ notifications
        /// <summary>Admin bell + property/zone/region supervisors (+ outgoing guard when asked); one per handover+kind. Never throws. Saves.</summary>
        public static async Task NotifyAsync(Security_firm_projectContext db, ILogger logger, ShiftHandover h, Property property, string msg, string kind, string actor, bool toOutgoing = false, bool urgent = false)
        {
            try
            {
                var orgId = h.OrganizationId > 0 ? h.OrganizationId : property.OrganizationId;
                var text = EmergencyExitService.Trunc(msg, 300);
                var link = $"/Handovers/Detail?id={h.Id}#{kind}";
                if (orgId > 0 && !await db.AdminNotifications.IgnoreQueryFilters().AnyAsync(n => n.OrganizationId == orgId && n.Type == NotifType && n.Link == link))
                    db.AdminNotifications.Add(new AdminNotification { OrganizationId = orgId, Type = NotifType, Message = text, Link = link, CreatedBy = EmergencyExitService.Trunc(actor, 120), CreatedAt = DateTime.UtcNow });
                var sups = await PatrolService.SupervisorsForPropertyAsync(db, property, orgId);
                foreach (var s in sups)
                {
                    if (await db.UserNotifications.IgnoreQueryFilters().AnyAsync(n => n.UserId == s.Id && n.Type == NotifType && n.Link == link)) continue;
                    db.UserNotifications.Add(new UserNotification { OrganizationId = orgId, UserId = s.Id, Type = NotifType, Message = text, Link = link, IsUrgent = urgent });
                }
                if (toOutgoing && h.OutgoingGuardUserId is int gid)
                    await NotifyGuardAsync(db, gid, h, text, $"/Guard/Dashboard#handover-{h.Id}-{kind}", urgent);
                db.AuditLogs.Add(new AuditLog
                {
                    Actor = EmergencyExitService.Trunc(actor, 256), Category = "Handover", Action = "Handover Alert",
                    Detail = EmergencyExitService.Trunc($"Handover at {property.Name} ({h.ShiftName} shift, {h.ShiftDate:dd MMM}): {kind}", 1000),
                    Status = "Warning", Timestamp = DateTime.UtcNow,
                    OrganizationId = orgId > 0 ? orgId : null, PropertyId = property.Id
                });
                await db.SaveChangesAsync();
            }
            catch (Exception ex) { logger.LogWarning(ex, "Handover alert for #{Id} failed", h.Id); }
        }

        /// <summary>
        /// NAN-20: every supervisor linked to the property is equal (no main supervisor). When one supervisor (or operations) acts on a
        /// handover, the other supervisors of the property (property links main + covering, zone and region heads) are told who handled it,
        /// and the earlier alerts for that handover are marked read for all of them and on the admin bell. Saves; never throws.
        /// </summary>
        public static async Task NotifyHandledAsync(Security_firm_projectContext db, ClaimsPrincipal user, ShiftHandover h, string action)
        {
            try
            {
                var property = h.Property ?? await db.Properties.IgnoreQueryFilters().FirstAsync(p => p.Id == h.PropertyId);
                var orgId = h.OrganizationId > 0 ? h.OrganizationId : property.OrganizationId;
                var name = user.Identity?.Name ?? "staff";
                var me = await db.Users.IgnoreQueryFilters().AsNoTracking()
                    .Where(u => u.Username == name || u.Email == name).Select(u => new { u.Id, u.Username }).FirstOrDefaultAsync();
                var now = DateTime.UtcNow;
                var prefix = $"/Handovers/Detail?id={h.Id}#";
                var sups = await PatrolService.SupervisorsForPropertyAsync(db, property, orgId);
                var ids = sups.Select(s => s.Id).ToList();
                if (me != null && !ids.Contains(me.Id)) ids.Add(me.Id);
                foreach (var n in await db.UserNotifications.IgnoreQueryFilters()
                             .Where(n => ids.Contains(n.UserId) && n.Type == NotifType && n.ReadAt == null && n.Link != null && n.Link.StartsWith(prefix)).ToListAsync())
                    n.ReadAt = now;
                foreach (var n in await db.AdminNotifications.IgnoreQueryFilters()
                             .Where(n => n.OrganizationId == orgId && n.Type == NotifType && n.ReadAt == null && n.Link != null && n.Link.StartsWith(prefix)).ToListAsync())
                { n.ReadAt = now; n.ReadBy = EmergencyExitService.Trunc(name, 120); }
                var text = EmergencyExitService.Trunc($"Handover at {property.Name} ({h.ShiftName}) handled by {me?.Username ?? name} at {Eat(now, "HH:mm")} EAT: {action}", 300);
                var link = $"{prefix}handled-{now:HHmmssfff}";
                foreach (var s in sups.Where(s => me == null || s.Id != me.Id))
                    db.UserNotifications.Add(new UserNotification { OrganizationId = orgId, UserId = s.Id, Type = NotifType, Message = text, Link = link });
                await db.SaveChangesAsync();
            }
            catch { /* the action itself already succeeded */ }
        }

        /// <summary>Queues a guard notification (dedup on link); caller saves.</summary>
        public static async Task NotifyGuardAsync(Security_firm_projectContext db, int? guardUserId, ShiftHandover h, string text, string link, bool urgent = false)
        {
            if (guardUserId is not int gid) return;
            if (await db.UserNotifications.IgnoreQueryFilters().AnyAsync(n => n.UserId == gid && n.Type == NotifType && n.Link == link)) return;
            if (db.UserNotifications.Local.Any(n => n.UserId == gid && n.Link == link)) return;
            db.UserNotifications.Add(new UserNotification { OrganizationId = h.OrganizationId, UserId = gid, Type = NotifType, Message = EmergencyExitService.Trunc(text, 300), Link = link, IsUrgent = urgent });
        }
    }
}
