using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using Security_firm_project.Data;
using Security_firm_project.Models;

namespace Security_firm_project.Services
{
    /// <summary>
    /// NAN-26: role dashboards in the dark navy "command" style (Ops admin, property admin, supervisor, client).
    /// One view model rendered by Views/Shared/_RoleDash.cshtml; RoleDashBuilder fills it from existing tables (no schema change).
    /// Logo rule: Ops + supervisor = company logo; property admin + client = property logo (fallback company, then nanosec mark);
    /// guard pages = company and property logos (Views/Shared/_GuardBrandLogos.cshtml).
    /// </summary>
    public sealed class RoleDashVm
    {
        public string Title { get; set; } = "";
        public string Subtitle { get; set; } = "";
        public string Welcome { get; set; } = "";
        public string WelcomeSub { get; set; } = "";
        public List<RoleDashLogo> Logos { get; set; } = new();
        public string? ContextName { get; set; }
        public List<RoleDashStat> Stats { get; set; } = new();
        public List<RoleDashInsight> Insights { get; set; } = new();
        public string? InsightsHref { get; set; }
        public string InsightsLinkText { get; set; } = "View all insights";
        public List<RoleDashTable> Tables { get; set; } = new();
        public List<RoleDashOption> Switcher { get; set; } = new();
        public string? SwitcherLabel { get; set; }
    }
    public sealed record RoleDashLogo(string Src, string Alt, bool IsFallback = false);
    public sealed record RoleDashOption(string Text, string Href, bool Selected);
    public sealed class RoleDashStat
    {
        public string Tone { get; set; } = "blue";      // blue | orange | purple | red | green
        public string Icon { get; set; } = "person-badge";
        public string Value { get; set; } = "0";
        public string? Of { get; set; }
        public string Label { get; set; } = "";
        public string? Delta { get; set; }
        public string DeltaTone { get; set; } = "muted"; // up | down | warn | muted
        public string? Href { get; set; }
        public string Deco { get; set; } = "graph-up-arrow";
    }
    public sealed class RoleDashInsight
    {
        public string Tone { get; set; } = "blue";      // red | blue | green | purple | amber
        public string Icon { get; set; } = "info-lg";
        public string Title { get; set; } = "";
        public string? Sub { get; set; }
        public string? Href { get; set; }
    }
    public sealed class RoleDashTable
    {
        public string Icon { get; set; } = "table";
        public string Tone { get; set; } = "blue";
        public string Title { get; set; } = "";
        public string? Href { get; set; }
        public List<string> Headers { get; set; } = new();
        public List<List<RoleDashCell>> Rows { get; set; } = new();
        public string Empty { get; set; } = "Nothing to show.";
        public string? Note { get; set; }
    }
    public sealed class RoleDashCell
    {
        public string Text { get; set; } = "";
        public string? Sub { get; set; }
        public string? Pill { get; set; }   // red | green | amber | blue | muted -> rendered as a pill
        public bool Avatar { get; set; }
        public string? Dot { get; set; }    // red | green | amber
        public static RoleDashCell T(string text, string? sub = null) => new() { Text = text, Sub = sub };
        public static RoleDashCell P(string text, string tone) => new() { Text = text, Pill = tone };
        public static RoleDashCell G(string name, string? sub = null) => new() { Text = name, Sub = sub, Avatar = true };
        public static RoleDashCell D(string text, string tone, string? sub = null) => new() { Text = text, Dot = tone, Sub = sub };
    }

    public static class RoleDashBuilder
    {
        public const string NanosecMark = "/images/brand/nanosec-shield-light.png";
        static readonly string[] OpenHandover = { ShiftHandoverService.Pending, ShiftHandoverService.Submitted, ShiftHandoverService.NoRelief,
            ShiftHandoverService.AwaitingSupervisor, ShiftHandoverService.HeldBySupervisor };
        const int LateGraceMinutes = 15;

        // ---------- small helpers ----------
        public static string Person(string? id)
        {
            if (string.IsNullOrWhiteSpace(id)) return "—";
            var s = id.Trim();
            var at = s.IndexOf('@'); if (at > 0) s = s[..at];
            s = Regex.Replace(s, @"\.\d+$", "");
            s = Regex.Replace(s, @"(?<=[a-z])(?=[A-Z])", " ");
            s = s.Replace('.', ' ').Replace('_', ' ');
            return string.Join(' ', s.Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(w => char.ToUpperInvariant(w[0]) + w[1..]));
        }
        static string Ago(DateTime utc)
        {
            var d = DateTime.UtcNow - utc;
            if (d.TotalMinutes < 1) return "just now";
            if (d.TotalMinutes < 60) return $"{(int)d.TotalMinutes}m ago";
            if (d.TotalHours < 24) return $"{(int)d.TotalHours}h ago";
            return $"{(int)d.TotalDays}d ago";
        }
        static string Dur(TimeSpan d) => d.TotalHours >= 1 ? $"{(int)d.TotalHours}h {d.Minutes:00}m" : $"{(int)d.TotalMinutes}m";
        static string Pct(int a, int b) => b <= 0 ? "—" : $"{(int)Math.Round(100.0 * a / b)}%";
        static string Plural(int n, string one, string many) => n == 1 ? one : many;
        static string Today() => KenyaTime.Now().ToString("dddd, d MMMM yyyy");

        public static async Task<Organization?> OrgAsync(Security_firm_projectContext db, int? orgId) =>
            orgId is int id ? await db.Organizations.IgnoreQueryFilters().AsNoTracking().FirstOrDefaultAsync(o => o.Id == id) : null;

        /// <summary>Company logo, or the nanosec mark.</summary>
        public static RoleDashLogo CompanyLogo(Organization? org) =>
            !string.IsNullOrWhiteSpace(org?.LogoPath) ? new(org!.LogoPath!, (org.Name ?? "Company") + " logo") : new(NanosecMark, "nanosec", true);

        /// <summary>Property logo, falling back to the company logo, then the nanosec mark.</summary>
        public static RoleDashLogo PropertyLogo(Property? p, Organization? org) =>
            !string.IsNullOrWhiteSpace(p?.LogoPath) ? new(p!.LogoPath!, p.Name + " logo") : CompanyLogo(org);

        static DateTime From => OpsSupport.TodayUtcStartEat();
        static DateTime To => OpsSupport.TodayUtcEndEat();

        sealed record RoundSum(int Total, int Done, int Missed, List<PatrolRound> Rows);
        static async Task<RoundSum> RoundsTodayAsync(Security_firm_projectContext db, List<int> ids)
        {
            var f = From; var t = To;
            var rows = ids.Count == 0 ? new List<PatrolRound>() : await db.PatrolRounds.AsNoTracking()
                .Where(r => ids.Contains(r.PropertyId) && (r.StartedAt ?? r.ScheduledFor ?? r.FinishedAt) >= f && (r.StartedAt ?? r.ScheduledFor ?? r.FinishedAt) < t)
                .ToListAsync();
            return new(rows.Count, rows.Count(r => r.Status == PatrolService.Completed || r.Status == PatrolService.Late),
                rows.Count(r => PatrolService.ProblemStatuses.Contains(r.Status)), rows);
        }

        public sealed record CheckRow(string Guard, int PropertyId, string Shift, DateTime ShiftStartUtc, bool Absent, int LateMinutes, DateTime? CheckInUtc);
        /// <summary>Rostered guards (ShiftAssignments, today and yesterday) whose shift has started in the last 24 h: no check-in = absent; first check-in after the grace period = late.</summary>
        public static async Task<List<CheckRow>> MissedLateAsync(Security_firm_projectContext db, List<int> ids)
        {
            var result = new List<CheckRow>();
            if (ids.Count == 0) return result;
            var today = KenyaTime.Today();
            var nowUtc = DateTime.UtcNow;
            var assigns = await db.ShiftAssignments.AsNoTracking().Include(a => a.GuardUser)
                .Where(a => ids.Contains(a.PropertyId) && a.Date >= today.AddDays(-1) && a.Date <= today).ToListAsync();
            var slots = new List<(ShiftAssignment A, DateTime S, DateTime E)>();
            foreach (var a in assigns)
            {
                var s = a.Date.Date + a.StartTime; var e = a.Date.Date + a.EndTime;
                if (e <= s) e = e.AddDays(1);
                var su = PatrolService.FromEat(s); var eu = PatrolService.FromEat(e);
                if (su > nowUtc || eu < nowUtc.AddHours(-24) || a.GuardUser == null) continue;
                slots.Add((a, su, eu));
            }
            if (slots.Count == 0) return result;
            var min = slots.Min(x => x.S).AddHours(-2);
            var att = await db.Attendance.AsNoTracking()
                .Where(x => x.PropertyId != null && ids.Contains(x.PropertyId.Value) && x.Timestamp >= min)
                .Select(x => new { x.GuardId, x.PropertyId, x.Timestamp }).ToListAsync();
            foreach (var (a, s, e) in slots)
            {
                var keys = OpsSupport.GuardKeys(a.GuardUser!).ToList();
                var first = att.Where(x => x.PropertyId == a.PropertyId && x.Timestamp >= s.AddHours(-2) && x.Timestamp <= e && OpsSupport.MatchesGuard(keys, x.GuardId))
                    .OrderBy(x => x.Timestamp).FirstOrDefault();
                var name = Person(GuardIdentity.CanonicalId(a.GuardUser!));
                if (first == null) result.Add(new(name, a.PropertyId, a.ShiftName, s, true, 0, null));
                else if (first.Timestamp > s.AddMinutes(LateGraceMinutes)) result.Add(new(name, a.PropertyId, a.ShiftName, s, false, (int)(first.Timestamp - s).TotalMinutes, first.Timestamp));
            }
            return result.OrderBy(r => r.Absent ? 0 : 1).ThenByDescending(r => r.ShiftStartUtc).ToList();
        }

        static List<RoleDashCell> CheckCells(CheckRow r, Dictionary<int, string> names) => new()
        {
            RoleDashCell.G(r.Guard),
            RoleDashCell.T(names.GetValueOrDefault(r.PropertyId, "Property"), $"{r.Shift} · {PatrolService.Eat(r.ShiftStartUtc, "dd MMM HH:mm")}"),
            r.Absent ? RoleDashCell.P("No check-in", "red") : RoleDashCell.P(Dur(TimeSpan.FromMinutes(r.LateMinutes)) + " late", "amber")
        };

        static async Task<List<ShiftHandover>> OpenHandoversAsync(Security_firm_projectContext db, List<int> ids)
        {
            if (ids.Count == 0) return new();
            var since = DateTime.UtcNow.AddDays(-7);
            return await db.ShiftHandovers.AsNoTracking()
                .Where(h => ids.Contains(h.PropertyId) && OpenHandover.Contains(h.Status) && h.ShiftEndUtc >= since)
                .OrderByDescending(h => h.ShiftEndUtc).ToListAsync();
        }
        static string HandoverText(string s) => s switch
        {
            ShiftHandoverService.NoRelief => "No relief",
            ShiftHandoverService.AwaitingSupervisor => "Awaiting supervisor",
            ShiftHandoverService.HeldBySupervisor => "Held by supervisor",
            ShiftHandoverService.Submitted => "Awaiting relief",
            _ => "In progress"
        };
        static string HandoverTone(string s) => s is ShiftHandoverService.NoRelief or ShiftHandoverService.AwaitingSupervisor ? "red" : "amber";

        static async Task<List<DigitalOB>> IncidentsAsync(Security_firm_projectContext db, List<int> ids, int take) =>
            ids.Count == 0 ? new() : await db.DigitalOB.AsNoTracking()
                .Where(o => ids.Contains(o.PropertyId) && o.EntryType == "Incident")
                .OrderBy(o => o.Status == "Resolved" ? 1 : 0).ThenByDescending(o => o.Timestamp).Take(take).ToListAsync();

        static List<RoleDashCell> IncidentCells(DigitalOB o, Dictionary<int, string> names, bool showProperty = true)
        {
            var open = o.Status != "Resolved";
            var type = string.IsNullOrWhiteSpace(o.IncidentType) ? "Incident" : o.IncidentType!;
            return new()
            {
                RoleDashCell.D(type, open ? (o.Priority is "High" or "Critical" ? "red" : "amber") : "green", open ? o.Priority : null),
                showProperty ? RoleDashCell.T(names.GetValueOrDefault(o.PropertyId, "Property"), PatrolService.Eat(o.Timestamp)) : RoleDashCell.T(PatrolService.Eat(o.Timestamp)),
                open ? RoleDashCell.P(Ago(o.Timestamp), "red") : RoleDashCell.P("Resolved", "green")
            };
        }

        // ---------- Ops admin ----------
        /// <summary>Company-wide dashboard for an operations admin. Board = OpsSupport.LiveBoardAsync rows already loaded by OpsController.Home.</summary>
        public static async Task<RoleDashVm> OpsAsync(Security_firm_projectContext db, int orgId, string userName, IReadOnlyList<OpsSupport.PropertyLiveRow> board, int onDuty, int rosteredToday)
        {
            var org = await OrgAsync(db, orgId);
            var props = await db.Properties.AsNoTracking().Where(p => p.OrganizationId == orgId && p.IsActive).Select(p => new { p.Id, p.Name }).ToListAsync();
            var ids = props.Select(p => p.Id).ToList();
            var names = props.ToDictionary(p => p.Id, p => p.Name);
            var required = board.Sum(b => b.Required);
            var withGuards = board.Count(b => b.OnDuty > 0);
            var rounds = await RoundsTodayAsync(db, ids);
            var openInc = ids.Count == 0 ? 0 : await db.DigitalOB.CountAsync(o => ids.Contains(o.PropertyId) && o.EntryType == "Incident" && o.Status != "Resolved");
            var critical = ids.Count == 0 ? 0 : await db.DigitalOB.CountAsync(o => ids.Contains(o.PropertyId) && o.EntryType == "Incident" && o.Status != "Resolved" && o.Priority == "Critical");
            var checks = await MissedLateAsync(db, ids);
            var handovers = await OpenHandoversAsync(db, ids);
            var exits = await db.EmergencyExitRequests.AsNoTracking().Where(r => r.OrganizationId == orgId && r.Status == "Pending").OrderByDescending(r => r.RequestedAt).ToListAsync();
            var missedProps = rounds.Rows.Where(r => PatrolService.ProblemStatuses.Contains(r.Status)).Select(r => r.PropertyId).Distinct().ToList();
            var incidents = await IncidentsAsync(db, ids, 5);

            var vm = new RoleDashVm
            {
                Title = "Operations Dashboard",
                Subtitle = $"Security operations across all {org?.Name ?? "company"} properties",
                Welcome = $"Welcome, {Person(userName)}!",
                WelcomeSub = $"Here's what's happening across {props.Count} {Plural(props.Count, "property", "properties")} today · {Today()}",
                ContextName = org?.Name,
                Logos = { CompanyLogo(org) },
                InsightsHref = "/Ops/Live"
            };
            vm.Stats.Add(new() { Tone = "blue", Icon = "person-badge", Value = onDuty.ToString(), Of = required.ToString(), Label = "Guards on duty / required now", Href = "/Ops/Attendance",
                Delta = required > 0 ? $"{Pct(onDuty, required)} of required · {rosteredToday} rostered today" : $"{rosteredToday} rostered today", DeltaTone = required > 0 && onDuty < required ? "down" : "up", Deco = "graph-up-arrow" });
            vm.Stats.Add(new() { Tone = "orange", Icon = "buildings", Value = props.Count.ToString(), Label = "Properties managed", Href = "/Ops/Properties",
                Delta = $"{withGuards} with guards on site", Deco = "building" });
            vm.Stats.Add(new() { Tone = "purple", Icon = "geo-alt-fill", Value = rounds.Done.ToString(), Of = rounds.Total.ToString(), Label = "Patrols completed today", Href = "/Ops/Patrols",
                Delta = rounds.Missed > 0 ? $"{rounds.Missed} missed or late" : rounds.Total == 0 ? "No rounds scheduled yet" : "All on track", DeltaTone = rounds.Missed > 0 ? "down" : "up", Deco = "signpost-split" });
            vm.Stats.Add(new() { Tone = openInc > 0 ? "red" : "green", Icon = openInc > 0 ? "exclamation-triangle-fill" : "shield-check", Value = openInc.ToString(), Label = "Incidents (unresolved)", Href = "/Ops/Incidents",
                Delta = openInc == 0 ? "None open" : critical > 0 ? $"{critical} critical" : "No critical", DeltaTone = openInc == 0 ? "up" : critical > 0 ? "down" : "warn", Deco = openInc > 0 ? "exclamation-octagon" : "check2-circle" });

            var absent = checks.Count(c => c.Absent); var late = checks.Count - absent;
            vm.Insights.Add(new() { Tone = "red", Icon = "exclamation-lg", Href = "/Ops/Attendance",
                Title = checks.Count == 0 ? "No absent or late guards" : $"{absent} absent · {late} late {Plural(checks.Count, "guard", "guards")}",
                Sub = checks.Count == 0 ? "Everyone rostered has checked in" : "Check attendance records" });
            var noRelief = handovers.Count(h => h.Status == ShiftHandoverService.NoRelief);
            var awaiting = handovers.Count(h => h.Status == ShiftHandoverService.AwaitingSupervisor);
            vm.Insights.Add(new() { Tone = "amber", Icon = "arrow-left-right", Href = "/Ops/Handovers",
                Title = handovers.Count == 0 ? "No open handovers" : $"{noRelief} no relief · {awaiting} awaiting supervisor",
                Sub = handovers.Count == 0 ? "All shift handovers are closed" : $"{handovers.Count} open {Plural(handovers.Count, "handover", "handovers")} in the last 7 days" });
            vm.Insights.Add(new() { Tone = "purple", Icon = "box-arrow-right", Href = "/EmergencyExits/Review",
                Title = exits.Count == 0 ? "No emergency exits waiting" : $"{exits.Count} emergency {Plural(exits.Count, "exit", "exits")} waiting",
                Sub = exits.Count == 0 ? "Nothing to review" : $"{Person(exits[0].GuardId)} · {exits[0].Type} · {PatrolService.Eat(exits[0].RequestedAt)}" });
            vm.Insights.Add(new() { Tone = "blue", Icon = "info-lg", Href = "/Ops/Patrols",
                Title = missedProps.Count == 0 ? "No incomplete patrols today" : $"{missedProps.Count} {Plural(missedProps.Count, "property", "properties")} with incomplete patrols",
                Sub = missedProps.Count == 0 ? $"{rounds.Done} of {rounds.Total} rounds done" : string.Join(", ", missedProps.Take(3).Select(id => names.GetValueOrDefault(id, "Property"))) + $" · {rounds.Done} of {rounds.Total} done" });

            vm.Tables.Add(new() { Icon = "calendar-x", Tone = "blue", Title = "Missed & late check-ins", Href = "/Ops/Attendance", Headers = { "Guard", "Property · shift", "Status" },
                Rows = checks.Take(5).Select(c => CheckCells(c, names)).ToList(), Empty = "No missed or late check-ins in the last 24 hours." });
            vm.Tables.Add(new() { Icon = "arrow-left-right", Tone = "orange", Title = "Open handovers", Href = "/Ops/Handovers", Headers = { "Outgoing guard", "Property · shift", "Status" },
                Rows = handovers.Take(5).Select(h => new List<RoleDashCell> {
                    RoleDashCell.G(Person(h.OutgoingGuardId)),
                    RoleDashCell.T(names.GetValueOrDefault(h.PropertyId, "Property"), $"{h.ShiftName} · ended {PatrolService.Eat(h.ShiftEndUtc)}"),
                    RoleDashCell.P(HandoverText(h.Status), HandoverTone(h.Status)) }).ToList(), Empty = "No open handovers." });
            vm.Tables.Add(new() { Icon = "exclamation-triangle-fill", Tone = "red", Title = "Recent incidents", Href = "/Ops/Incidents", Headers = { "Type", "Property", "Status" },
                Rows = incidents.Select(o => IncidentCells(o, names)).ToList(), Empty = "No incidents recorded." , Note = openInc == 0 && incidents.Count > 0 ? "No unresolved incidents." : null });
            return vm;
        }

        // ---------- Supervisor ----------
        public static async Task<RoleDashVm> SupervisorAsync(Security_firm_projectContext db, int? orgId, string userName, List<Property> scope, string? myKey)
        {
            var org = await OrgAsync(db, orgId);
            var ids = scope.Select(p => p.Id).ToList();
            var names = scope.ToDictionary(p => p.Id, p => p.Name);
            var onDutyIds = ids.Count == 0 ? new List<string>() : await db.Attendance.AsNoTracking()
                .Where(a => a.CheckOutTimestamp == null && a.Timestamp >= OnDuty.HardCutUtc() && (a.ExtendedUntilUtc ?? a.PlannedEndUtc ?? a.Timestamp.AddHours(OnDuty.FallbackShiftHours)) >= OnDuty.GraceCutUtc() && a.PropertyId != null && ids.Contains(a.PropertyId.Value)).Select(a => a.GuardId).ToListAsync();
            var onDuty = onDutyIds.Where(x => !string.IsNullOrWhiteSpace(x)).Distinct(StringComparer.OrdinalIgnoreCase).Count();
            var assigned = ids.Count == 0 ? 0 : await db.Users.CountAsync(u => u.Role == "Guard" && u.AssignedPropertyId != null && ids.Contains(u.AssignedPropertyId.Value));
            var rounds = await RoundsTodayAsync(db, ids);
            var openInc = ids.Count == 0 ? 0 : await db.DigitalOB.CountAsync(o => ids.Contains(o.PropertyId) && o.EntryType == "Incident" && o.Status != "Resolved");
            var checks = await MissedLateAsync(db, ids);
            var handovers = await OpenHandoversAsync(db, ids);
            var key = (myKey ?? "").Trim().ToLower();
            var heldByMe = handovers.Count(h => !string.IsNullOrEmpty(h.HeldBy) && h.HeldBy.Trim().ToLower() == key);
            var visits = ids.Count == 0 ? new List<SupervisorVisit>() : await db.Supervisorvisits.AsNoTracking()
                .Where(v => v.PropertyId != null && ids.Contains(v.PropertyId.Value)).OrderByDescending(v => v.VisitTime).Take(5).ToListAsync();
            var exits = ids.Count == 0 ? new List<EmergencyExitRequest>() : await db.EmergencyExitRequests.AsNoTracking()
                .Where(r => r.Status == "Pending" && r.PropertyId != null && ids.Contains(r.PropertyId.Value)).OrderByDescending(r => r.RequestedAt).ToListAsync();

            var vm = new RoleDashVm
            {
                Title = "Supervisor Dashboard",
                Subtitle = "Overview of security operations across your assigned properties",
                Welcome = "Welcome, Supervisor!",
                WelcomeSub = $"Here's what's happening across your {Plural(scope.Count, "property", "properties")} today · {Today()}",
                ContextName = org?.Name,
                Logos = { CompanyLogo(org) },
                InsightsHref = "/Supervisor/Attendance"
            };
            vm.Stats.Add(new() { Tone = "blue", Icon = "person-badge", Value = onDuty.ToString(), Of = assigned.ToString(), Label = "Guards on duty / assigned", Href = "/Supervisor/Attendance#on-duty",
                Delta = checks.Count(c => c.Absent) > 0 ? $"{checks.Count(c => c.Absent)} absent" : assigned > 0 ? $"{Pct(onDuty, assigned)} of assigned" : "No guards assigned", DeltaTone = checks.Any(c => c.Absent) ? "down" : "muted", Deco = "graph-up-arrow" });
            vm.Stats.Add(new() { Tone = "orange", Icon = "buildings", Value = scope.Count.ToString(), Label = "Properties assigned", Href = scope.Count > 1 ? "/Supervisor/PickProperty" : "/Supervisor/Properties",   /* NAN-27: drill in to one property */
               
                Delta = scope.Count == 0 ? "None yet" : string.Join(", ", scope.Take(2).Select(p => p.Name)) + (scope.Count > 2 ? $" +{scope.Count - 2}" : ""), Deco = "building" });
            vm.Stats.Add(new() { Tone = "purple", Icon = "geo-alt-fill", Value = rounds.Done.ToString(), Of = rounds.Total.ToString(), Label = "Patrols completed today", Href = "/Supervisor/Patrols",
                Delta = rounds.Missed > 0 ? $"{rounds.Missed} missed or late" : rounds.Total == 0 ? "No rounds scheduled yet" : "All on track", DeltaTone = rounds.Missed > 0 ? "down" : "up", Deco = "signpost-split" });
            vm.Stats.Add(new() { Tone = openInc > 0 ? "red" : "green", Icon = openInc > 0 ? "exclamation-triangle-fill" : "shield-check", Value = openInc.ToString(), Label = "Incidents (unresolved)", Href = "/Supervisor/DigitalOB",
                Delta = openInc == 0 ? "None open" : "Needs follow-up", DeltaTone = openInc == 0 ? "up" : "down", Deco = openInc > 0 ? "exclamation-octagon" : "check2-circle" });

            var absent = checks.Count(c => c.Absent); var late = checks.Count - absent;
            vm.Insights.Add(new() { Tone = "red", Icon = "exclamation-lg", Href = "/Supervisor/Attendance",
                Title = checks.Count == 0 ? "No absent or late guards" : $"{absent} absent · {late} late", Sub = checks.Count == 0 ? "Everyone rostered has checked in" : "Check attendance records" });
            vm.Insights.Add(new() { Tone = "amber", Icon = "arrow-left-right", Href = "/Supervisor/Handovers",
                Title = handovers.Count == 0 ? "No handovers need you" : $"{handovers.Count} open {Plural(handovers.Count, "handover", "handovers")}", Sub = $"Held by you: {heldByMe}" });
            var lv = visits.FirstOrDefault();
            vm.Insights.Add(new() { Tone = "green", Icon = "check-lg", Href = "/Supervisor/Inspections",
                Title = lv == null ? "No inspections yet" : $"Latest inspection: {Ago(lv.VisitTime)}",
                Sub = lv == null ? "Record one from Inspections" : $"{names.GetValueOrDefault(lv.PropertyId ?? 0, "Property")} · {(lv.IsPropertySatisfactory ? "satisfactory" : "unsatisfactory")}" });
            vm.Insights.Add(new() { Tone = "purple", Icon = "box-arrow-right", Href = "/EmergencyExits/Review",
                Title = exits.Count == 0 ? "No emergency exits to review" : $"{exits.Count} emergency {Plural(exits.Count, "exit", "exits")} to review",
                Sub = exits.Count == 0 ? "Nothing waiting" : $"{Person(exits[0].GuardId)} · since {PatrolService.Eat(exits[0].RequestedAt)}" });

            vm.Tables.Add(new() { Icon = "calendar-x", Tone = "blue", Title = "Missed check-ins", Href = "/Supervisor/Attendance", Headers = { "Guard", "Property · shift", "Status" },
                Rows = checks.Take(5).Select(c => CheckCells(c, names)).ToList(), Empty = "No missed or late check-ins in the last 24 hours." });
            vm.Tables.Add(new() { Icon = "clipboard-check", Tone = "orange", Title = "Latest inspections", Href = "/Supervisor/Inspections", Headers = { "Property", "Inspector", "Status" },
                Rows = visits.Select(v => new List<RoleDashCell> {
                    RoleDashCell.T(names.GetValueOrDefault(v.PropertyId ?? 0, "Property")),
                    RoleDashCell.T(Person(v.SupervisorId), PatrolService.Eat(v.VisitTime)),
                    v.IsPropertySatisfactory ? RoleDashCell.P("Satisfactory", "green") : RoleDashCell.P("Unsatisfactory", "red") }).ToList(), Empty = "No inspections recorded yet." });
            vm.Tables.Add(new() { Icon = "arrow-left-right", Tone = "purple", Title = "Handovers", Href = "/Supervisor/Handovers", Headers = { "Outgoing guard", "Property · shift", "Status" },
                Rows = handovers.Take(5).Select(h => new List<RoleDashCell> {
                    RoleDashCell.G(Person(h.OutgoingGuardId)),
                    RoleDashCell.T(names.GetValueOrDefault(h.PropertyId, "Property"), $"{h.ShiftName} · {PatrolService.Eat(h.ShiftEndUtc, "dd MMM")}"),
                    RoleDashCell.P(HandoverText(h.Status), HandoverTone(h.Status)) }).ToList(), Empty = "No open handovers.", Note = $"Held by you: {heldByMe}" });
            return vm;
        }

        // ---------- Property admin (one property) ----------
        public static async Task<RoleDashVm> PropertyAdminAsync(Security_firm_projectContext db, Property p, string userName, string baseUrl)
        {
            var org = await OrgAsync(db, p.OrganizationId);
            var ids = new List<int> { p.Id };
            var names = new Dictionary<int, string> { [p.Id] = p.Name };
            var open = await db.Attendance.AsNoTracking().Where(a => a.CheckOutTimestamp == null && a.Timestamp >= OnDuty.HardCutUtc() && (a.ExtendedUntilUtc ?? a.PlannedEndUtc ?? a.Timestamp.AddHours(OnDuty.FallbackShiftHours)) >= OnDuty.GraceCutUtc() && a.PropertyId == p.Id)
                .OrderBy(a => a.Timestamp).ToListAsync();
            var openGuards = open.Where(a => !string.IsNullOrWhiteSpace(a.GuardId)).GroupBy(a => a.GuardId.Trim().ToLower()).Select(g => g.OrderByDescending(a => a.Timestamp).First()).ToList();
            var assigned = await db.Users.CountAsync(u => u.Role == "Guard" && u.AssignedPropertyId == p.Id);
            var rounds = await RoundsTodayAsync(db, ids);
            var openInc = await db.DigitalOB.CountAsync(o => o.PropertyId == p.Id && o.EntryType == "Incident" && o.Status != "Resolved");
            var handovers = await OpenHandoversAsync(db, ids);
            var visit = await db.Supervisorvisits.AsNoTracking().Where(v => v.PropertyId == p.Id).OrderByDescending(v => v.VisitTime).FirstOrDefaultAsync();
            var requests = await db.GuardShiftRequests.AsNoTracking().Where(r => r.PropertyId == p.Id).OrderByDescending(r => r.RequestedAt).Take(20).ToListAsync();
            var openReq = requests.Count(r => GuardAllocationService.IsOpen(r.Status));
            var incidents = await IncidentsAsync(db, ids, 5);
            var longest = openGuards.Count == 0 ? (TimeSpan?)null : DateTime.UtcNow - openGuards.Min(a => a.Timestamp);

            var vm = new RoleDashVm
            {
                Title = "Property Dashboard",
                Subtitle = $"{p.Name} · security operations at your property",
                Welcome = $"Welcome, {Person(userName)}!",
                WelcomeSub = $"Here's how security is running at {p.Name} today · {Today()}",
                ContextName = p.Name,
                Logos = { PropertyLogo(p, org) },
                InsightsHref = baseUrl + "/operations/checklog"
            };
            vm.Stats.Add(new() { Tone = "blue", Icon = "person-badge", Value = openGuards.Count.ToString(), Of = assigned.ToString(), Label = "Guards on site / assigned", Href = baseUrl + "/operations/checklog",
                Delta = longest is TimeSpan l && l.TotalHours >= 12 ? $"Longest on duty {Dur(l)}" : openGuards.Count == 0 ? "Nobody checked in" : "On duty now", DeltaTone = longest is TimeSpan l2 && l2.TotalHours >= 12 ? "warn" : openGuards.Count == 0 ? "down" : "up", Deco = "graph-up-arrow" });
            vm.Stats.Add(new() { Tone = "purple", Icon = "geo-alt-fill", Value = rounds.Done.ToString(), Of = rounds.Total.ToString(), Label = "Today's patrol rounds", Href = baseUrl + "/patrols",
                Delta = rounds.Missed > 0 ? $"{rounds.Missed} missed or late" : rounds.Total == 0 ? "No rounds scheduled yet" : "All on track", DeltaTone = rounds.Missed > 0 ? "down" : "up", Deco = "signpost-split" });
            vm.Stats.Add(new() { Tone = openInc > 0 ? "red" : "green", Icon = openInc > 0 ? "exclamation-triangle-fill" : "shield-check", Value = openInc.ToString(), Label = "Open incidents", Href = baseUrl + "/incidents",
                Delta = openInc == 0 ? "None open" : "Needs follow-up", DeltaTone = openInc == 0 ? "up" : "down", Deco = openInc > 0 ? "exclamation-octagon" : "check2-circle" });
            vm.Stats.Add(new() { Tone = "orange", Icon = "arrow-left-right", Value = handovers.Count.ToString(), Label = "Open handovers", Href = baseUrl + "/shifts/handover",
                Delta = handovers.Count == 0 ? "All handovers closed" : $"{handovers.Count(h => h.Status == ShiftHandoverService.NoRelief)} with no relief", DeltaTone = handovers.Count == 0 ? "up" : "down", Deco = "hourglass-split" });

            vm.Insights.Add(new() { Tone = "red", Icon = "exclamation-lg", Href = baseUrl + "/operations/checklog",
                Title = longest is TimeSpan lg && lg.TotalHours >= 12 ? $"{openGuards.Count(a => (DateTime.UtcNow - a.Timestamp).TotalHours >= 12)} guards on duty over 12 h" : $"{openGuards.Count} {Plural(openGuards.Count, "guard", "guards")} on site",
                Sub = openGuards.Count == 0 ? "Nobody is checked in right now" : string.Join(", ", openGuards.Take(2).Select(a => Person(a.GuardId))) });
            vm.Insights.Add(new() { Tone = "blue", Icon = "info-lg", Href = baseUrl + "/patrols",
                Title = rounds.Missed == 0 ? "No missed patrol rounds today" : $"{rounds.Missed} patrol {Plural(rounds.Missed, "round", "rounds")} missed today", Sub = $"{rounds.Done} of {rounds.Total} completed" });
            vm.Insights.Add(new() { Tone = "green", Icon = "check-lg", Href = baseUrl + "/status",
                Title = visit == null ? "No inspections yet" : $"Latest inspection: {PatrolService.Eat(visit.VisitTime)}",
                Sub = visit == null ? "Your supervisor records these" : $"{(visit.IsPropertySatisfactory ? "Satisfactory" : "Unsatisfactory")} · {Person(visit.SupervisorId)}" });
            vm.Insights.Add(new() { Tone = "purple", Icon = "people", Href = baseUrl + "/shifts/allocation",
                Title = openReq == 0 ? $"{requests.Count} guard {Plural(requests.Count, "request", "requests")}" : $"{openReq} guard {Plural(openReq, "request", "requests")} open",
                Sub = requests.Count == 0 ? "None raised" : $"Latest: +{requests[0].ExtraGuards} {(requests[0].IsPermanent ? "permanent" : "temporary")} · {requests[0].Status}" });

            vm.Tables.Add(new() { Icon = "people-fill", Tone = "blue", Title = "Guards on site", Href = baseUrl + "/operations/checklog", Headers = { "Guard", "Checked in", "Status" },
                Rows = openGuards.Take(5).Select(a => new List<RoleDashCell> {
                    RoleDashCell.G(Person(a.GuardId)), RoleDashCell.T(PatrolService.Eat(a.Timestamp), a.Shift),
                    RoleDashCell.P("On duty " + Dur(DateTime.UtcNow - a.Timestamp), (DateTime.UtcNow - a.Timestamp).TotalHours >= 12 ? "amber" : "green") }).ToList(), Empty = "Nobody is checked in right now." });
            vm.Tables.Add(new() { Icon = "signpost-split", Tone = "purple", Title = "Today's patrol rounds", Href = baseUrl + "/patrols", Headers = { "Route", "Due", "Status" },
                Rows = rounds.Rows.OrderByDescending(r => r.ScheduledFor ?? r.StartedAt).Take(5).Select(r => new List<RoleDashCell> {
                    RoleDashCell.T(string.IsNullOrWhiteSpace(r.RouteName) ? "Round" : r.RouteName!), RoleDashCell.T(PatrolService.Eat(r.ScheduledFor ?? r.StartedAt, "HH:mm"), $"{r.DonePoints}/{r.TotalPoints} checkpoints"),
                    RoleDashCell.P(r.Status, r.Status is PatrolService.Completed ? "green" : r.Status is PatrolService.InProgress ? "blue" : r.Status is PatrolService.Late ? "amber" : "red") }).ToList(),
                Empty = "No patrol rounds today.", Note = rounds.Total > 5 ? $"{rounds.Total - 5} more today." : null });
            vm.Tables.Add(new() { Icon = "exclamation-triangle-fill", Tone = "red", Title = "Recent incidents", Href = baseUrl + "/incidents", Headers = { "Type", "Reported", "Status" },
                Rows = incidents.Select(o => IncidentCells(o, names, false)).ToList(), Empty = "No incidents recorded." });
            return vm;
        }

        // ---------- Client, "All properties" (NAN-26 switcher) ----------
        /// <summary>Client overview of every property they own: totals plus one summary row per property. Summaries only, no guard names.</summary>
        public static async Task<RoleDashVm> ClientAllAsync(Security_firm_projectContext db, List<Property> props, string userName, string? complaintsHref, string? clientKey)
        {
            var org = await OrgAsync(db, props.FirstOrDefault()?.OrganizationId);
            var ids = props.Select(p => p.Id).ToList();
            var names = props.ToDictionary(p => p.Id, p => p.Name);
            var since = DateTime.UtcNow.AddHours(-36);
            var open = await db.Attendance.AsNoTracking().Where(a => a.CheckOutTimestamp == null && a.Timestamp >= OnDuty.HardCutUtc() && (a.ExtendedUntilUtc ?? a.PlannedEndUtc ?? a.Timestamp.AddHours(OnDuty.FallbackShiftHours)) >= OnDuty.GraceCutUtc() && a.PropertyId != null && ids.Contains(a.PropertyId.Value))
                .Select(a => new { a.PropertyId, a.GuardId }).ToListAsync();
            int OnSite(int pid) => open.Where(a => a.PropertyId == pid && !string.IsNullOrWhiteSpace(a.GuardId)).Select(a => a.GuardId!.Trim().ToLower()).Distinct().Count();
            var isDay = PropertyPortal.IsDayNow();
            int Req(Property p) => isDay ? p.DayGuardsRequired : p.NightGuardsRequired;
            var rounds = await RoundsTodayAsync(db, ids);
            var openInc = await db.DigitalOB.AsNoTracking().Where(o => ids.Contains(o.PropertyId) && o.EntryType == "Incident" && o.Status != "Resolved").Select(o => o.PropertyId).ToListAsync();
            var complaintsQ = db.ClientComplaints.AsNoTracking().Where(c => c.PropertyId != null && ids.Contains(c.PropertyId.Value) && c.Status == "Open");
            if (!string.IsNullOrWhiteSpace(clientKey)) complaintsQ = complaintsQ.Where(c => c.ClientUserId == clientKey);
            var openComplaints = await complaintsQ.CountAsync();
            var incidents = await IncidentsAsync(db, ids, 6);
            var visits = await db.Supervisorvisits.AsNoTracking().Where(v => v.PropertyId != null && ids.Contains(v.PropertyId.Value)).OrderByDescending(v => v.VisitTime).Take(30).ToListAsync();
            var onAll = props.Sum(p => OnSite(p.Id)); var reqAll = props.Sum(Req);
            var short_ = props.Count(p => Req(p) > 0 && OnSite(p.Id) < Req(p));

            var vm = new RoleDashVm
            {
                Title = "Client Dashboard",
                Subtitle = $"All {props.Count} properties · your security service at a glance",
                Welcome = $"Welcome, {Person(userName)}!",
                WelcomeSub = $"Here's a summary across your {props.Count} properties today · {Today()}",
                ContextName = "All properties",
                Logos = { CompanyLogo(org) }
            };
            vm.Stats.Add(new() { Tone = "blue", Icon = "shield-shaded", Value = onAll.ToString(), Of = reqAll > 0 ? reqAll.ToString() : null, Label = $"Guards on site / required ({(isDay ? "day" : "night")})",
                Delta = short_ == 0 ? "Coverage in place" : $"{short_} {Plural(short_, "property", "properties")} short", DeltaTone = short_ > 0 ? "down" : "up", Deco = "graph-up-arrow" });
            vm.Stats.Add(new() { Tone = "purple", Icon = "geo-alt-fill", Value = rounds.Done.ToString(), Of = rounds.Total.ToString(), Label = "Patrol rounds completed today",
                Delta = rounds.Missed > 0 ? $"{rounds.Missed} missed today" : rounds.Total == 0 ? "No rounds scheduled yet" : "All on track", DeltaTone = rounds.Missed > 0 ? "down" : "up", Deco = "signpost-split" });
            vm.Stats.Add(new() { Tone = openInc.Count > 0 ? "red" : "green", Icon = openInc.Count > 0 ? "exclamation-triangle-fill" : "shield-check", Value = openInc.Count.ToString(), Label = "Open incidents",
                Delta = openInc.Count == 0 ? "None open" : $"at {openInc.Distinct().Count()} {Plural(openInc.Distinct().Count(), "property", "properties")}", DeltaTone = openInc.Count == 0 ? "up" : "down", Deco = "exclamation-octagon" });
            vm.Stats.Add(new() { Tone = "orange", Icon = "chat-dots", Value = openComplaints.ToString(), Label = "Open complaints", Href = complaintsHref,
                Delta = "Raise one any time", DeltaTone = "muted", Deco = "chat-square-text" });

            vm.Insights.Add(new() { Tone = short_ > 0 ? "red" : "green", Icon = short_ > 0 ? "exclamation-lg" : "check-lg", Title = short_ > 0 ? $"{short_} {Plural(short_, "property is", "properties are")} short of guards" : "Coverage in place everywhere", Sub = $"{onAll} guards on site across {props.Count} properties" });
            vm.Insights.Add(new() { Tone = rounds.Missed > 0 ? "red" : "green", Icon = rounds.Missed > 0 ? "exclamation-lg" : "check-lg", Title = rounds.Missed > 0 ? "Patrol rounds missed today" : "Patrols on track", Sub = $"{rounds.Done} of {rounds.Total} completed" });
            vm.Insights.Add(new() { Tone = "blue", Icon = "info-lg", Title = visits.Count == 0 ? "No inspections yet" : $"Latest inspection: {(visits[0].PropertyId is int vp && names.TryGetValue(vp, out var vn) ? vn : "—")}", Sub = visits.Count == 0 ? "Your security firm records these" : PatrolService.Eat(visits[0].VisitTime) });
            vm.Insights.Add(new() { Tone = "purple", Icon = "building", Title = "Pick a property for detail", Sub = "Use Viewing in the top bar" });

            vm.Tables.Add(new() { Icon = "buildings", Tone = "blue", Title = "Your properties", Href = "/Client/PickProperty", Headers = { "Property", "Guards", "Incidents" },
                Rows = props.OrderBy(p => p.Name).Select(p =>
                {
                    var on = OnSite(p.Id); var req = Req(p); var n = openInc.Count(x => x == p.Id);
                    return new List<RoleDashCell> { RoleDashCell.T(p.Name), RoleDashCell.P(req > 0 ? $"{on} / {req}" : $"{on} on site", req > 0 && on < req ? "red" : "green"), n > 0 ? RoleDashCell.P($"{n} open", "red") : RoleDashCell.P("None open", "green") };
                }).ToList(), Note = "Guard names are not shown on the client view." });
            vm.Tables.Add(new() { Icon = "exclamation-triangle-fill", Tone = "red", Title = "Recent incidents", Headers = { "Type", "Reported", "Status" },
                Rows = incidents.Select(o => IncidentCells(o, names, true)).ToList(), Empty = "No incidents recorded." });
            vm.Tables.Add(new() { Icon = "clipboard-check", Tone = "orange", Title = "Latest inspections", Headers = { "Property", "Date", "Result" },
                Rows = visits.GroupBy(v => v.PropertyId).Select(g => g.First()).Take(6).Select(v => new List<RoleDashCell> {
                    RoleDashCell.T(v.PropertyId is int vp2 && names.TryGetValue(vp2, out var n2) ? n2 : "—"), RoleDashCell.T(PatrolService.Eat(v.VisitTime, "dd MMM")),
                    v.IsPropertySatisfactory ? RoleDashCell.P("Satisfactory", "green") : RoleDashCell.P("Unsatisfactory", "red") }).ToList(), Empty = "No inspections yet." });
            return vm;
        }

        // ---------- Client (one property, optional switcher) ----------
        /// <summary>
        /// Client view of ONE property they own. Summaries only: counts, incident type/time/status, inspection result.
        /// No guard names, handover notes or OB descriptions (change here if the client should see more).
        /// </summary>
        public static async Task<RoleDashVm> ClientAsync(Security_firm_projectContext db, Property p, string userName, string? coverageHref, string? incidentsHref, string? complaintsHref,
            IReadOnlyList<Property>? myProperties = null, Func<Property, string>? switchHref = null, string? clientKey = null)
        {
            var org = await OrgAsync(db, p.OrganizationId);
            var ids = new List<int> { p.Id };
            var names = new Dictionary<int, string> { [p.Id] = p.Name };
            var since = DateTime.UtcNow.AddHours(-36);
            var onSiteIds = await db.Attendance.AsNoTracking().Where(a => a.CheckOutTimestamp == null && a.Timestamp >= OnDuty.HardCutUtc() && (a.ExtendedUntilUtc ?? a.PlannedEndUtc ?? a.Timestamp.AddHours(OnDuty.FallbackShiftHours)) >= OnDuty.GraceCutUtc() && a.PropertyId == p.Id).Select(a => a.GuardId).ToListAsync();
            var onSite = onSiteIds.Where(x => !string.IsNullOrWhiteSpace(x)).Distinct(StringComparer.OrdinalIgnoreCase).Count();
            var isDay = PropertyPortal.IsDayNow();
            var required = isDay ? p.DayGuardsRequired : p.NightGuardsRequired;
            var rounds = await RoundsTodayAsync(db, ids);
            var openInc = await db.DigitalOB.CountAsync(o => o.PropertyId == p.Id && o.EntryType == "Incident" && o.Status != "Resolved");
            var resolved30 = await db.DigitalOB.CountAsync(o => o.PropertyId == p.Id && o.EntryType == "Incident" && o.Status == "Resolved" && o.Timestamp >= DateTime.UtcNow.AddDays(-30));
            var visit = await db.Supervisorvisits.AsNoTracking().Where(v => v.PropertyId == p.Id).OrderByDescending(v => v.VisitTime).FirstOrDefaultAsync();
            var complaintsQ = db.ClientComplaints.AsNoTracking().Where(c => c.PropertyId == p.Id);
            if (!string.IsNullOrWhiteSpace(clientKey)) complaintsQ = complaintsQ.Where(c => c.ClientUserId == clientKey);
            var complaints = await complaintsQ.OrderByDescending(c => c.CreatedAt).Take(20).ToListAsync();
            var openComplaints = complaints.Count(c => c.Status == "Open");
            var incidents = await IncidentsAsync(db, ids, 5);
            var yFrom = From.AddDays(-1); var yTo = From;
            var yRounds = await db.PatrolRounds.AsNoTracking().Where(r => r.PropertyId == p.Id && (r.StartedAt ?? r.ScheduledFor ?? r.FinishedAt) >= yFrom && (r.StartedAt ?? r.ScheduledFor ?? r.FinishedAt) < yTo)
                .Select(r => r.Status).ToListAsync();
            var yDone = yRounds.Count(s => s == PatrolService.Completed || s == PatrolService.Late);

            var vm = new RoleDashVm
            {
                Title = "Client Dashboard",
                Subtitle = $"{p.Name} · your security service at a glance",
                Welcome = $"Welcome, {Person(userName)}!",
                WelcomeSub = $"Here's a summary of the security service at {p.Name} today · {Today()}",
                ContextName = p.Name,
                Logos = { PropertyLogo(p, org) },
                InsightsHref = coverageHref,
                InsightsLinkText = "Coverage"
            };
            if (myProperties != null && myProperties.Count > 1 && switchHref != null)
            {
                vm.SwitcherLabel = "Property";
                vm.Switcher = myProperties.Select(x => new RoleDashOption(x.Name, switchHref(x), x.Id == p.Id)).ToList();
            }
            vm.Stats.Add(new() { Tone = "blue", Icon = "shield-shaded", Value = onSite.ToString(), Of = required > 0 ? required.ToString() : null, Label = $"Guards on site / required ({(isDay ? "day" : "night")})", Href = coverageHref,
                Delta = required == 0 ? "On site now" : onSite >= required ? "Coverage in place" : $"{required - onSite} short", DeltaTone = required > 0 && onSite < required ? "down" : "up", Deco = "graph-up-arrow" });
            vm.Stats.Add(new() { Tone = "purple", Icon = "geo-alt-fill", Value = rounds.Done.ToString(), Of = rounds.Total.ToString(), Label = "Patrol rounds completed today",
                Delta = rounds.Missed > 0 ? $"{rounds.Missed} missed today" : rounds.Total == 0 ? "No rounds scheduled yet" : "All on track", DeltaTone = rounds.Missed > 0 ? "down" : "up", Deco = "signpost-split" });
            vm.Stats.Add(new() { Tone = openInc > 0 ? "red" : "green", Icon = openInc > 0 ? "exclamation-triangle-fill" : "shield-check", Value = openInc.ToString(), Label = "Open incidents", Href = incidentsHref,
                Delta = $"{resolved30} resolved in 30 days", DeltaTone = openInc == 0 ? "up" : "down", Deco = openInc > 0 ? "exclamation-octagon" : "check2-circle" });
            vm.Stats.Add(new() { Tone = "orange", Icon = "clipboard-check", Value = visit == null ? "—" : visit.IsPropertySatisfactory ? "✓" : "!", Label = "Latest inspection",
                Delta = visit == null ? "None yet" : $"{(visit.IsPropertySatisfactory ? "Satisfactory" : "Unsatisfactory")} · {PatrolService.Eat(visit.VisitTime, "dd MMM")}", DeltaTone = visit == null ? "muted" : visit.IsPropertySatisfactory ? "up" : "down", Deco = "clipboard2-check" });

            vm.Insights.Add(new() { Tone = "blue", Icon = "info-lg", Href = coverageHref, Title = $"Guards on site: {onSite}", Sub = required == 0 ? "No requirement set for this shift" : onSite >= required ? "Coverage is in place" : $"{required} required this {(isDay ? "day" : "night")} shift" });
            vm.Insights.Add(new() { Tone = rounds.Missed > 0 ? "red" : "green", Icon = rounds.Missed > 0 ? "exclamation-lg" : "check-lg", Title = rounds.Missed > 0 ? "Patrol rounds missed today" : "Patrols on track", Sub = $"{rounds.Done} of {rounds.Total} completed" });
            vm.Insights.Add(new() { Tone = "green", Icon = "check-lg", Title = visit == null ? "No inspection yet" : visit.IsPropertySatisfactory ? "Inspection passed" : "Inspection needs follow-up", Sub = visit == null ? "Your security firm records these" : PatrolService.Eat(visit.VisitTime) });
            vm.Insights.Add(new() { Tone = "purple", Icon = "chat-dots", Href = complaintsHref, Title = openComplaints == 0 ? "No open complaints" : $"{openComplaints} open {Plural(openComplaints, "complaint", "complaints")}", Sub = "Raise a complaint any time" });

            var night = !isDay;
            vm.Tables.Add(new() { Icon = "shield-check", Tone = "blue", Title = "Coverage now", Href = coverageHref, Headers = { "Shift", "Guards", "Status" },
                Rows = new()
                {
                    new() { RoleDashCell.T("Day", "06:00–18:00"), RoleDashCell.T(isDay ? $"{onSite} on site" : "—", $"{p.DayGuardsRequired} required"), isDay ? RoleDashCell.P(onSite >= p.DayGuardsRequired ? "Covered" : "Short", onSite >= p.DayGuardsRequired ? "green" : "red") : RoleDashCell.P("Ended", "muted") },
                    new() { RoleDashCell.T("Night", "18:00–06:00"), RoleDashCell.T(night ? $"{onSite} on site" : "—", $"{p.NightGuardsRequired} required"), night ? RoleDashCell.P(onSite >= p.NightGuardsRequired ? "Covered" : "Short", onSite >= p.NightGuardsRequired ? "green" : "red") : RoleDashCell.P("Starts 18:00", "blue") }
                }, Note = "Guard names are not shown on the client view." });
            vm.Tables.Add(new() { Icon = "exclamation-triangle-fill", Tone = "red", Title = "Recent incidents", Href = incidentsHref, Headers = { "Type", "Reported", "Status" },
                Rows = incidents.Select(o => IncidentCells(o, names, false)).ToList(), Empty = "No incidents recorded." });
            var reports = new List<List<RoleDashCell>>();
            if (visit != null) reports.Add(new() { RoleDashCell.T("Supervisor inspection"), RoleDashCell.T(PatrolService.Eat(visit.VisitTime, "dd MMM")), visit.IsPropertySatisfactory ? RoleDashCell.P("Satisfactory", "green") : RoleDashCell.P("Unsatisfactory", "red") });
            reports.Add(new() { RoleDashCell.T("Patrol summary"), RoleDashCell.T("Yesterday"), RoleDashCell.P($"{yDone} / {yRounds.Count} rounds", yRounds.Count > 0 && yDone < yRounds.Count ? "red" : "green") });
            if (complaints.Count > 0) reports.Add(new() { RoleDashCell.T(string.IsNullOrWhiteSpace(complaints[0].Subject) ? "Complaint" : complaints[0].Subject), RoleDashCell.T(PatrolService.Eat(complaints[0].CreatedAt, "dd MMM")), RoleDashCell.P(complaints[0].Status ?? "Open", complaints[0].Status == "Open" ? "amber" : "green") });
            else reports.Add(new() { RoleDashCell.T("Complaints"), RoleDashCell.T("—"), RoleDashCell.P("None raised", "blue") });
            vm.Tables.Add(new() { Icon = "file-earmark-text", Tone = "orange", Title = "Latest reports & requests", Href = complaintsHref, Headers = { "Item", "Date", "Status" }, Rows = reports });
            return vm;
        }
    }
}

namespace Security_firm_project.Services
{
    /// <summary>NAN-26: one card on the "Pick a property to start with" page (Id null = All properties).</summary>
    public sealed class PickCard
    {
        public int? Id { get; init; }
        public string Name { get; init; } = "";
        public RoleDashLogo Logo { get; init; } = new("", "");
        public string Count { get; init; } = "0";
        public string CountLabel { get; init; } = "";
        public string? Sub { get; init; }
        public string Tone { get; init; } = "blue";
        public bool Current { get; init; }
    }

    public sealed class PickVm
    {
        public string Title { get; init; } = "Pick a property to start with";
        public string Sub { get; init; } = "";
        public RoleDashLogo CompanyLogo { get; init; } = new("", "");
        public string CompanyName { get; init; } = "";
        public List<PickCard> Cards { get; init; } = new();
        /// <summary>POST target; receives <c>property</c> (id or "all") and <c>returnUrl</c>.</summary>
        public string Action { get; init; } = "";
        public string? ReturnUrl { get; init; }
        public string? Error { get; init; }
    }

    public static class PickBuilder
    {
        /// <summary>Cards for the property picker: guards on site / required now and open incidents per property, plus "All properties".</summary>
        public static async Task<PickVm> BuildAsync(Security_firm_projectContext db, List<Property> props, int? orgId, string action, string sub, int? current, bool hasChoice, string? returnUrl, string? error)
        {
            var org = await RoleDashBuilder.OrgAsync(db, orgId ?? props.FirstOrDefault()?.OrganizationId);
            var ids = props.Select(p => p.Id).ToList();
            var since = DateTime.UtcNow.AddHours(-36);
            var open = await db.Attendance.AsNoTracking().Where(a => a.CheckOutTimestamp == null && a.Timestamp >= OnDuty.HardCutUtc() && (a.ExtendedUntilUtc ?? a.PlannedEndUtc ?? a.Timestamp.AddHours(OnDuty.FallbackShiftHours)) >= OnDuty.GraceCutUtc() && a.PropertyId != null && ids.Contains(a.PropertyId.Value))
                .Select(a => new { a.PropertyId, a.GuardId }).ToListAsync();
            var inc = await db.DigitalOB.AsNoTracking().Where(o => ids.Contains(o.PropertyId) && o.EntryType == "Incident" && o.Status != "Resolved")
                .GroupBy(o => o.PropertyId).Select(g => new { g.Key, N = g.Count() }).ToListAsync();
            var isDay = PropertyPortal.IsDayNow();
            int OnSite(int pid) => open.Where(a => a.PropertyId == pid && !string.IsNullOrWhiteSpace(a.GuardId)).Select(a => a.GuardId!.Trim().ToLower()).Distinct().Count();
            int Req(Property p) => isDay ? p.DayGuardsRequired : p.NightGuardsRequired;
            int Inc(int pid) => inc.FirstOrDefault(x => x.Key == pid)?.N ?? 0;
            string IncText(int n) => n == 0 ? "No open incidents" : n == 1 ? "1 open incident" : $"{n} open incidents";

            var cards = props.OrderBy(p => p.Name).Select(p =>
            {
                var on = OnSite(p.Id); var req = Req(p); var n = Inc(p.Id);
                return new PickCard
                {
                    Id = p.Id, Name = p.Name, Logo = RoleDashBuilder.PropertyLogo(p, org),
                    Count = req > 0 ? $"{on} / {req}" : on.ToString(), CountLabel = $"guards on site ({(isDay ? "day" : "night")})",
                    Sub = IncText(n), Tone = n > 0 ? "red" : req > 0 && on < req ? "orange" : "green", Current = hasChoice && current == p.Id
                };
            }).ToList();
            var allOn = props.Sum(p => OnSite(p.Id)); var allReq = props.Sum(Req); var allInc = props.Sum(p => Inc(p.Id));
            cards.Insert(0, new PickCard
            {
                Id = null, Name = "All properties", Logo = RoleDashBuilder.CompanyLogo(org),
                Count = allReq > 0 ? $"{allOn} / {allReq}" : allOn.ToString(), CountLabel = $"guards on site across {props.Count} properties",
                Sub = IncText(allInc), Tone = "purple", Current = hasChoice && current == null
            });
            return new PickVm { Sub = sub, CompanyLogo = RoleDashBuilder.CompanyLogo(org), CompanyName = org?.Name ?? "nanosec", Cards = cards, Action = action, ReturnUrl = returnUrl, Error = error };
        }
    }
}
