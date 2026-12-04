using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using Security_firm_project.Data;
using Security_firm_project.Models;

namespace Security_firm_project.Services
{
    /// <summary>
    /// Assisted check-in and check-out: a site manager (or the property's supervisor) records a guard's check-in or check-out on
    /// their own phone when the guard's phone is dead, broken or has no data. Only properties the helper covers, only guards rostered
    /// for the current shift there (or relief sent there), only from inside the property zone. The guard confirms by typing their full
    /// name and work ID; three wrong tries in 15 minutes stop the assist and tell Ops and the supervisor. The typed values are never stored.
    /// </summary>
    public static class AssistedCheckIn
    {
        public const string PhoneDead = "PhoneDead";
        public const string NoData = "NoData";
        public const string Other = "Other";
        public static readonly string[] Reasons = { PhoneDead, NoData, Other };

        public const int MaxTries = 3;
        public static readonly TimeSpan TryWindow = TimeSpan.FromMinutes(15);
        public const int OftenCount = 3;
        public static readonly TimeSpan OftenWindow = TimeSpan.FromDays(7);
        public static readonly TimeSpan EarlyWindow = TimeSpan.FromMinutes(60);
        public const int NoteMax = 300;

        public const string NotifType = "AssistedCheckIn";
        public const string ActMismatch = "Assist check-in mismatch";
        public const string ActStopped = "Assist check-in stopped";
        public const string ActCheckIn = "Assisted check-in";
        public const string ActCheckOut = "Assisted check-out";
        public const string ActRefused = "Assist check-in refused";
        public const string ActOften = "Often assisted";

        public static string ReasonLabel(string? r) => r switch
        {
            PhoneDead => "Phone dead or broken",
            NoData => "No data or no signal",
            Other => "Other",
            _ => r ?? ""
        };

        public static string ReasonShort(string? r) => r switch
        {
            PhoneDead => "phone dead",
            NoData => "no data",
            Other => "other",
            _ => (r ?? "").ToLowerInvariant()
        };

        public static bool IsReason(string? r) => r != null && Reasons.Contains(r);

        // ------------------------------------------------------------------ name and work ID

        private static string Squash(string? s) => Regex.Replace((s ?? "").ToLowerInvariant(), @"[\s._\-]+", "");

        /// <summary>The names a guard may type: the display name, the username part before ".WorkId", and the full username.</summary>
        public static List<string> NameForms(User g)
        {
            var list = new List<string>();
            var u = (g.Username ?? "").Trim();
            if (u.Length > 0)
            {
                list.Add(ClientPortal.GuardName(u));
                list.Add(u);
                var wid = (g.WorkId ?? "").Trim();
                if (wid.Length > 0 && u.EndsWith("." + wid, StringComparison.OrdinalIgnoreCase)) list.Add(u[..^(wid.Length + 1)]);
            }
            else if (!string.IsNullOrWhiteSpace(g.Email)) list.Add(ClientPortal.GuardName(g.Email));
            return list.Select(Squash).Where(s => s.Length > 0).Distinct().ToList();
        }

        /// <summary>Full name: case, spaces, dots, hyphens and underscores ignored.</summary>
        public static bool NameMatches(User g, string? typed)
        {
            var t = Squash(typed);
            return t.Length >= 2 && NameForms(g).Contains(t);
        }

        /// <summary>Work ID: trimmed, case-insensitive, otherwise exact ("202" never matches "0202").</summary>
        public static bool WorkIdMatches(User g, string? typed) =>
            !string.IsNullOrWhiteSpace(g.WorkId) && !string.IsNullOrWhiteSpace(typed)
            && string.Equals(g.WorkId.Trim(), typed.Trim(), StringComparison.OrdinalIgnoreCase);

        // ------------------------------------------------------------------ who may be picked

        public sealed class Candidate
        {
            public User Guard { get; init; } = null!;
            public string Name => ClientPortal.GuardName(Guard.Username ?? Guard.Email);
            public string? Shift { get; init; }
            public DateTime? StartEat { get; init; }
            public DateTime? EndEat { get; init; }
            public bool IsCover { get; init; }
            public bool IsRelief { get; init; }
            /// <summary>Null = may be picked. Otherwise the short label shown on the greyed row.</summary>
            public string? Blocked { get; init; }
            public string Detail { get; init; } = "";
            public bool CanPick => Blocked == null;
            public string Hours => StartEat is DateTime s && EndEat is DateTime e ? $"{s:HH:mm}–{e:HH:mm}" : "";
        }

        /// <summary>Rostered guards (and relief) at this property with their state now. The first ones can be picked.</summary>
        public static async Task<List<Candidate>> CandidatesAsync(Security_firm_projectContext db, Property property, DateTime? nowUtcIn = null)
        {
            var nowUtc = nowUtcIn ?? DateTime.UtcNow;
            var nowEat = PatrolService.ToEat(nowUtc);
            var today = nowEat.Date;
            var rows = await db.ShiftAssignments.AsNoTracking().Include(r => r.GuardUser)
                .Where(r => r.PropertyId == property.Id && r.Date >= today.AddDays(-1) && r.Date <= today).ToListAsync();
            rows = rows.Where(r => r.GuardUser != null && r.GuardUser.Role == "Guard" && !r.GuardUser.IsDisabled && r.GuardUser.OrganizationId == property.OrganizationId).ToList();

            // Relief sent here: an approved emergency exit relief, or the substitute for a supervisor-held handover.
            var since = nowUtc.AddHours(-36);
            var reliefIds = await db.EmergencyExitRequests.AsNoTracking()
                .Where(r => r.Status == "Approved" && r.ReliefCheckedInAt == null && r.PropertyId == property.Id && r.ReliefGuardUserId != null)
                .Select(r => r.ReliefGuardUserId!.Value).ToListAsync();
            reliefIds.AddRange(await db.ShiftHandovers.AsNoTracking()
                .Where(h => h.PropertyId == property.Id && h.SubstituteGuardUserId != null && h.IncomingAttendanceId == null && h.TakenOverAt == null
                    && h.OverriddenAt == null && h.ShiftEndUtc >= since
                    && (h.Status == ShiftHandoverService.AwaitingSupervisor || h.Status == ShiftHandoverService.HeldBySupervisor))
                .Select(h => h.SubstituteGuardUserId!.Value).ToListAsync());

            var assignedIds = await db.Users.AsNoTracking()
                .Where(u => u.Role == "Guard" && !u.IsDisabled && u.AssignedPropertyId == property.Id && u.OrganizationId == property.OrganizationId)
                .Select(u => u.Id).ToListAsync();
            var allIds = rows.Select(r => r.GuardUserId).Concat(reliefIds).Concat(assignedIds).Distinct().ToList();
            var guards = await db.Users.AsNoTracking().Where(u => allIds.Contains(u.Id) && u.Role == "Guard" && !u.IsDisabled && u.OrganizationId == property.OrganizationId).ToListAsync();

            // Open check-ins of these guards (anywhere): on duty cannot be picked.
            var keys = guards.SelectMany(g => SupervisorPortal.KeysOf(g)).Select(k => k.ToLower()).Distinct().ToList();
            var hard = OnDuty.HardCutUtc(nowUtc);
            var open = await db.Attendance.AsNoTracking().Include(a => a.Property)
                .Where(a => a.CheckOutTimestamp == null && a.Timestamp >= hard && keys.Contains(a.GuardId.ToLower())).ToListAsync();
            open = open.Where(a => OnDuty.IsOpen(a, nowUtc)).ToList();

            var list = new List<Candidate>();
            foreach (var g in guards)
            {
                var mine = rows.Where(r => r.GuardUserId == g.Id)
                    .Select(r => (Row: r, Iv: ShiftRoster.Interval(r.Date, r.StartTime, r.EndTime))).OrderBy(x => x.Iv.Start).ToList();
                var openAtt = open.FirstOrDefault(a => SupervisorPortal.MatchesGuard(g, a.GuardId));
                var current = mine.FirstOrDefault(x => x.Iv.Start - EarlyWindow <= nowEat && nowEat < x.Iv.End);
                if (openAtt != null)
                {
                    var where = openAtt.PropertyId == property.Id ? "" : $" at {openAtt.Property?.Name ?? "another property"}";
                    list.Add(new Candidate
                    {
                        Guard = g, Shift = current.Row?.ShiftName, StartEat = current.Row != null ? current.Iv.Start : null, EndEat = current.Row != null ? current.Iv.End : null,
                        Blocked = "On duty", Detail = $"already checked in{where} at {PatrolService.ToEat(openAtt.Timestamp):HH:mm}"
                    });
                    continue;
                }
                if (current.Row != null)
                {
                    list.Add(new Candidate
                    {
                        Guard = g, Shift = current.Row.ShiftName, StartEat = current.Iv.Start, EndEat = current.Iv.End, IsCover = current.Row.IsCover,
                        Detail = $"{current.Row.ShiftName} {current.Iv.Start:HH:mm}–{current.Iv.End:HH:mm} · no check-in yet" + (current.Row.IsCover ? " · cover" : "")
                    });
                    continue;
                }
                if (reliefIds.Contains(g.Id))
                {
                    list.Add(new Candidate { Guard = g, IsRelief = true, Detail = "relief sent to this property · no check-in yet" });
                    continue;
                }
                var later = mine.FirstOrDefault(x => x.Iv.Start - EarlyWindow > nowEat);
                if (later.Row != null)
                {
                    list.Add(new Candidate
                    {
                        Guard = g, Shift = later.Row.ShiftName, StartEat = later.Iv.Start, EndEat = later.Iv.End, Blocked = "Wrong shift",
                        Detail = $"{later.Row.ShiftName} {later.Iv.Start:HH:mm}–{later.Iv.End:HH:mm} · check-in opens at {(later.Iv.Start - EarlyWindow):HH:mm}"
                    });
                    continue;
                }
                if (mine.Count > 0 && mine.All(x => x.Iv.End <= nowEat))
                {
                    var last = mine.Last();
                    list.Add(new Candidate { Guard = g, Shift = last.Row.ShiftName, Blocked = "Shift ended", Detail = $"{last.Row.ShiftName} {last.Iv.Start:HH:mm}–{last.Iv.End:HH:mm} has ended" });
                    continue;
                }
                list.Add(new Candidate { Guard = g, Blocked = "Not rostered", Detail = $"assigned to {property.Name}, but not on the roster for this shift" });
            }
            return list.OrderBy(c => c.CanPick ? 0 : 1).ThenBy(c => c.Blocked == "On duty" ? 0 : 1).ThenBy(c => c.StartEat ?? DateTime.MaxValue).ThenBy(c => c.Name).ToList();
        }

        // ------------------------------------------------------------------ wrong tries (counted from the activity log)

        private static string PairTag(int guardUserId) => $"Guard user #{guardUserId} |";

        /// <summary>True while a stop from the last 15 minutes is in force for this helper and guard.</summary>
        public static async Task<bool> IsStoppedAsync(Security_firm_projectContext db, string actor, int guardUserId, DateTime? nowUtc = null)
        {
            var since = (nowUtc ?? DateTime.UtcNow) - TryWindow;
            var tag = PairTag(guardUserId);
            return await db.AuditLogs.AsNoTracking().AnyAsync(l => l.Action == ActStopped && l.Actor == actor && l.Timestamp >= since && l.Detail.StartsWith(tag));
        }

        /// <summary>Wrong tries in the last 15 minutes since the last stop, for this helper and guard.</summary>
        public static async Task<int> WrongTriesAsync(Security_firm_projectContext db, string actor, int guardUserId, DateTime? nowUtc = null)
        {
            var since = (nowUtc ?? DateTime.UtcNow) - TryWindow;
            var tag = PairTag(guardUserId);
            var lastStop = await db.AuditLogs.AsNoTracking().Where(l => l.Action == ActStopped && l.Actor == actor && l.Detail.StartsWith(tag))
                .OrderByDescending(l => l.Timestamp).Select(l => (DateTime?)l.Timestamp).FirstOrDefaultAsync();
            if (lastStop is DateTime ls && ls > since) since = ls;
            return await db.AuditLogs.AsNoTracking().CountAsync(l => l.Action == ActMismatch && l.Actor == actor && l.Timestamp > since && l.Detail.StartsWith(tag));
        }

        public static string Detail(int guardUserId, string rest) => PairTag(guardUserId) + " " + rest;

        // ------------------------------------------------------------------ alerts

        /// <summary>Ops bell (AdminNotification) + the property's supervisors + the helper's own supervisor (site manager). Caller saves.</summary>
        public static async Task NotifyAsync(Security_firm_projectContext db, Property property, User helper, string message, string opsLink, string supLink, bool urgent = false)
        {
            db.AdminNotifications.Add(new AdminNotification
            {
                OrganizationId = property.OrganizationId, Type = NotifType, Message = EmergencyExitService.Trunc(message, 300),
                Link = EmergencyExitService.Trunc(opsLink, 300), CreatedBy = EmergencyExitService.Trunc(SiteManagers.Display(helper), 120), CreatedAt = DateTime.UtcNow
            });
            await ShiftExtension.NotifySupervisorsAsync(db, property, message, supLink, SiteManagers.Display(helper), urgent);
            if (helper.ReportsToUserId is int boss && boss != helper.Id)
            {
                var queued = db.ChangeTracker.Entries<UserNotification>().Any(e => e.State == EntityState.Added && e.Entity.UserId == boss && e.Entity.Message == EmergencyExitService.Trunc(message, 300));
                var bossUser = queued ? null : await db.Users.IgnoreQueryFilters().FirstOrDefaultAsync(u => u.Id == boss && u.Role == "Supervisor" && !u.IsDisabled);
                if (bossUser != null)
                    db.UserNotifications.Add(new UserNotification
                    {
                        OrganizationId = property.OrganizationId, UserId = bossUser.Id, Type = NotifType,
                        Message = EmergencyExitService.Trunc(message, 300), Link = supLink, IsUrgent = urgent
                    });
            }
        }

        // ------------------------------------------------------------------ marks shown on Attendance lists

        public sealed class Mark
        {
            public string? InBy { get; init; }
            public string? InReason { get; init; }
            public bool Confirmed { get; init; }
            public string? OutBy { get; init; }
            public string? OutReason { get; init; }
            /// <summary>How many times the same helper assisted the same guard in the 7 days up to this check-in (3+ = often assisted).</summary>
            public int Times { get; init; }
            public bool Often => Times >= OftenCount;
            public string InLabel => $"Assisted by {InBy} · {ReasonShort(InReason)}";
            public string OutLabel => $"Check-out assisted by {OutBy} · {ReasonShort(OutReason)}";
            public string OftenLabel => $"Often assisted · {Ordinal(Times)} time this week";
        }

        public static string Ordinal(int n) => n + ((n % 100) is 11 or 12 or 13 ? "th" : (n % 10) switch { 1 => "st", 2 => "nd", 3 => "rd", _ => "th" });

        /// <summary>Assisted marks for these rows, keyed by attendance id (rows with no assist are left out).</summary>
        public static async Task<Dictionary<int, Mark>> MarksAsync(Security_firm_projectContext db, IEnumerable<Attendance> rows)
        {
            var list = rows.Where(a => a.AssistedByUserId != null || a.CheckOutAssistedByUserId != null).GroupBy(a => a.Id).Select(g => g.First()).ToList();
            var map = new Dictionary<int, Mark>();
            if (list.Count == 0) return map;
            var userIds = list.SelectMany(a => new[] { a.AssistedByUserId, a.CheckOutAssistedByUserId }).Where(x => x != null).Select(x => x!.Value).Distinct().ToList();
            var names = await db.Users.IgnoreQueryFilters().AsNoTracking().Where(u => userIds.Contains(u.Id)).ToDictionaryAsync(u => u.Id, u => SiteManagers.Display(u));
            var helpers = list.Where(a => a.AssistedByUserId != null).Select(a => a.AssistedByUserId!.Value).Distinct().ToList();
            var minTs = list.Min(a => a.Timestamp) - OftenWindow;
            var history = helpers.Count == 0 ? new List<Attendance>() : await db.Attendance.AsNoTracking()
                .Where(a => a.AssistedByUserId != null && helpers.Contains(a.AssistedByUserId.Value) && a.Timestamp >= minTs)
                .Select(a => new Attendance { Id = a.Id, GuardId = a.GuardId, AssistedByUserId = a.AssistedByUserId, Timestamp = a.Timestamp }).ToListAsync();
            foreach (var a in list)
            {
                var times = a.AssistedByUserId is int h
                    ? history.Count(x => x.AssistedByUserId == h && string.Equals(x.GuardId, a.GuardId, StringComparison.OrdinalIgnoreCase) && x.Timestamp <= a.Timestamp && x.Timestamp > a.Timestamp - OftenWindow)
                    : 0;
                map[a.Id] = new Mark
                {
                    InBy = a.AssistedByUserId is int i ? (names.TryGetValue(i, out var n1) ? n1 : $"user {i}") : null,
                    InReason = a.AssistReason,
                    Confirmed = a.AssistConfirmed == true,
                    OutBy = a.CheckOutAssistedByUserId is int o ? (names.TryGetValue(o, out var n2) ? n2 : $"user {o}") : null,
                    OutReason = a.CheckOutAssistReason,
                    Times = times
                };
            }
            return map;
        }
    }
}
