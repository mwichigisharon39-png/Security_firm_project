using System.Security.Claims;
using Microsoft.EntityFrameworkCore;
using Security_firm_project.Data;
using Security_firm_project.Models;

namespace Security_firm_project.Services
{
    /// <summary>
    /// Guard photos: "Not the right guard". A client compares a guard's registered photo with a check-in photo and reports a mismatch.
    /// The report is a Digital OB entry (client as reporter) linked from the check-in (Attendance.IdentityCheckIncidentId) and the check-in is
    /// marked Reported. The property supervisors get an urgent notification and the company's admins an admin notification. A supervisor
    /// (or Ops Admin) answers: Confirm right guard (entry resolved, the note is shown to the client) or Mark wrong guard (check-in Disputed,
    /// shift closed by admin, optional relief guard through the normal Guard Cover flow, the same entry becomes the open incident).
    /// Photos are never copied: the entry only links to the check-in, and the check-in photo is deleted by the normal photo cleaner.
    /// </summary>
    public static class GuardIdentityChecks
    {
        public const string CheckType = "Guard identity check";
        public const string WrongType = "Wrong guard on post";
        public const string Reported = "Reported", Confirmed = "Confirmed", Disputed = "Disputed";
        public const string NotifType = "GuardIdentityCheck";
        public const string OpsLink = "/Ops/PhotoChecks";
        public const string SupervisorLink = "/Supervisor/PhotoChecks";

        // Timeline (IncidentUpdate.Type) entries the client may read. Internal notes use other types.
        public const string TlClientReport = "Client report", TlConfirmed = "Confirmed right guard", TlWrong = "Marked wrong guard",
            TlRelief = "Relief guard", TlClientUpdate = "Client update", TlInternal = "Note";
        public static readonly string[] ClientVisibleTypes = { TlClientReport, TlConfirmed, TlWrong, TlRelief, TlClientUpdate };

        /// <summary>First UTC instant a client may see check-in photos from: start of (today - days) in Kenya time. 0 = today only.</summary>
        public static DateTime ClientWindowStartUtc(int days) => KenyaTime.EatDateStartUtc(KenyaTime.Today().AddDays(-Math.Max(0, days)));
        public static DateTime ClientWindowStartDate(int days) => KenyaTime.Today().AddDays(-Math.Max(0, days));

        public static string StatusLabel(string? s) => s switch
        {
            Reported => "Reported · waiting for the supervisor",
            Confirmed => "Supervisor confirmed: right guard",
            Disputed => "Wrong guard · taken off post",
            _ => ""
        };

        /// <summary>Physical file of a check-in photo (/uploads/attendance/...), or null.</summary>
        public static string? CheckInPhotoFile(IUploadStorage uploads, string? webPath)
        {
            const string dir = "/uploads/attendance/";
            if (string.IsNullOrWhiteSpace(webPath)) return null;
            var p = webPath.Trim().Replace('\\', '/');
            if (!p.StartsWith("/")) p = "/" + p;
            if (!p.StartsWith(dir, StringComparison.OrdinalIgnoreCase)) return null;
            var name = Path.GetFileName(p);
            if (name.Length == 0 || name.Contains("..") || name != p[dir.Length..]) return null;
            var full = Path.Combine(uploads.GetSubdirectory(PhotoRetention.AttendanceFolder), name);
            return File.Exists(full) ? full : null;
        }

        public static async Task<string> PostOfAsync(Security_firm_projectContext db, int guardUserId, int? propertyId)
        {
            if (propertyId is not int pid) return "";
            var names = await db.SecurityPostGuards.IgnoreQueryFilters().AsNoTracking()
                .Where(g => g.GuardUserId == guardUserId && g.SecurityPost.PropertyId == pid && g.SecurityPost.IsActive)
                .Select(g => g.SecurityPost.Name).Distinct().ToListAsync();
            return string.Join(", ", names.OrderBy(x => x));
        }

        public static async Task<User?> GuardOfAsync(Security_firm_projectContext db, Attendance att, int orgId) =>
            await db.Users.IgnoreQueryFilters().FirstOrDefaultAsync(u => u.Role == "Guard" && u.OrganizationId == orgId && u.Username == att.GuardId);

        // ------------------------------------------------------------------ client report

        public static async Task<(bool Ok, string Message)> ReportAsync(Security_firm_projectContext db, ClientCtx c, int attendanceId, string? note)
        {
            var org = c.Current.Organization;
            var orgId = c.Current.OrganizationId;
            var days = org?.ClientPhotoHistoryDays ?? 0;
            var fromUtc = ClientWindowStartUtc(days);
            var ids = c.Mine.Select(x => x.Id).ToList();
            var att = await db.Attendance.IgnoreQueryFilters().Include(a => a.Property)
                .FirstOrDefaultAsync(a => a.Id == attendanceId && a.PropertyId != null && ids.Contains(a.PropertyId.Value) && a.Timestamp >= fromUtc);
            if (att == null || att.Property == null || att.Property.OrganizationId != orgId) return (false, "That check-in was not found.");
            if (att.IdentityCheckStatus is Reported or Disputed) return (false, "You have already reported this check-in. The supervisor is handling it.");
            var guard = await GuardOfAsync(db, att, orgId);
            if (guard == null) return (false, "That check-in was not found.");

            note = string.IsNullOrWhiteSpace(note) ? null : note.Trim();
            if (note != null && note.Length > 500) note = note[..500];
            var client = c.Client;
            var clientName = client.Username ?? client.Email ?? "Client";
            var guardName = ClientPortal.GuardName(guard.Username ?? guard.Email);
            var post = await PostOfAsync(db, guard.Id, att.PropertyId);
            var when = ClientPortal.Eat(att.Timestamp, "d MMM HH:mm") + " EAT";
            var now = DateTime.UtcNow;

            var ob = new DigitalOB
            {
                GuardId = EmergencyExitService.Trunc(clientName, 120),
                PropertyId = att.Property.Id,
                IncidentType = CheckType,
                EntryType = "Incident",
                Priority = "Medium",
                Shift = string.IsNullOrWhiteSpace(att.Shift) ? "Day" : att.Shift,
                Timestamp = now,
                Status = "Open",
                Description = EmergencyExitService.Trunc(
                    $"Client {clientName} reports that the guard who checked in as {guardName} ({guard.WorkId ?? guard.Username}) at {when}"
                    + (post.Length > 0 ? $", {post} post" : "") + $", {att.Property.Name}, may not be the right person. Check-in #{att.Id}."
                    + (note == null ? "" : $" Client note: {note}"), 1000)
            };
            db.DigitalOB.Add(ob);
            await db.SaveChangesAsync();

            att.IdentityCheckStatus = Reported;
            att.IdentityCheckIncidentId = ob.Id;
            await CriticalIncidents.AddTimelineAsync(db, ob, clientName, "Client", TlClientReport, note ?? "Client reported this may not be the right guard.");

            var msg = EmergencyExitService.Trunc($"Client says not the right guard: {guardName} at {att.Property.Name}"
                + (post.Length > 0 ? $" ({post})" : "") + $", checked in {when}. Compare the photos and answer.", 300);
            foreach (var s in await PatrolService.SupervisorsForPropertyAsync(db, att.Property, orgId))
                db.UserNotifications.Add(new UserNotification { OrganizationId = orgId, UserId = s.Id, Type = NotifType, Message = msg, Link = $"{SupervisorLink}#check-{att.Id}", IsUrgent = true });
            db.AdminNotifications.Add(new AdminNotification { OrganizationId = orgId, Type = NotifType, Message = msg, Link = $"{OpsLink}#check-{att.Id}", CreatedBy = EmergencyExitService.Trunc(clientName, 120) });
            AuditTrail.Add(db, "Attendance", "Guard Identity Reported", clientName,
                $"Check-in #{att.Id} ({guard.Username}) at {att.Property.Name} reported as not the right guard. OB #{ob.Id}.", "Success", orgId, att.PropertyId);
            await db.SaveChangesAsync();
            return (true, "Thank you. Your report was sent to the supervisor and the security company. You will see their answer here.");
        }

        // ------------------------------------------------------------------ staff side

        public sealed class CheckRow
        {
            public Attendance Att { get; set; } = null!;
            public DigitalOB Ob { get; set; } = null!;
            public Property Property { get; set; } = null!;
            public User? Guard { get; set; }
            public string Post { get; set; } = "";
            public List<IncidentUpdate> Updates { get; set; } = new();
            public bool Waiting => Att.IdentityCheckStatus == Reported;
            public string ClientNote => Updates.FirstOrDefault(u => u.Type == TlClientReport)?.Note ?? "";
            public string ClientName => Ob.GuardId;
        }

        /// <summary>Checks of a company: every unanswered one plus the answered ones of the last 30 days. propertyIds null = all properties.</summary>
        public static async Task<List<CheckRow>> LoadAsync(Security_firm_projectContext db, int orgId, List<int>? propertyIds, int? onlyAttendanceId = null)
        {
            var since = DateTime.UtcNow.AddDays(-30);
            var q = db.Attendance.IgnoreQueryFilters().AsNoTracking().Include(a => a.Property)
                .Where(a => a.IdentityCheckIncidentId != null && a.Property != null && a.Property.OrganizationId == orgId);
            if (propertyIds != null) q = q.Where(a => a.PropertyId != null && propertyIds.Contains(a.PropertyId.Value));
            if (onlyAttendanceId is int oid) q = q.Where(a => a.Id == oid);
            var atts = await q.ToListAsync();
            var obIds = atts.Select(a => a.IdentityCheckIncidentId!.Value).ToList();
            var obs = await db.DigitalOB.IgnoreQueryFilters().AsNoTracking().Where(o => obIds.Contains(o.Id)).ToDictionaryAsync(o => o.Id);
            var ups = await db.IncidentUpdates.IgnoreQueryFilters().AsNoTracking().Where(u => obIds.Contains(u.DigitalOBId)).OrderBy(u => u.CreatedAt).ToListAsync();
            var names = atts.Select(a => a.GuardId).Distinct().ToList();
            var guards = await db.Users.IgnoreQueryFilters().AsNoTracking().Where(u => u.Role == "Guard" && u.OrganizationId == orgId && u.Username != null && names.Contains(u.Username)).ToListAsync();
            var rows = new List<CheckRow>();
            foreach (var a in atts)
            {
                if (!obs.TryGetValue(a.IdentityCheckIncidentId!.Value, out var ob)) continue;
                if (a.IdentityCheckStatus != Reported && ob.Timestamp < since && onlyAttendanceId == null) continue;
                var g = guards.FirstOrDefault(u => string.Equals(u.Username, a.GuardId, StringComparison.OrdinalIgnoreCase));
                rows.Add(new CheckRow
                {
                    Att = a, Ob = ob, Property = a.Property!, Guard = g,
                    Post = g == null ? "" : await PostOfAsync(db, g.Id, a.PropertyId),
                    Updates = ups.Where(u => u.DigitalOBId == ob.Id).ToList()
                });
            }
            return rows.OrderByDescending(r => r.Waiting).ThenByDescending(r => r.Ob.Timestamp).ToList();
        }

        /// <summary>Same company, and a supervisor only for properties they cover.</summary>
        public static async Task<bool> StaffCanActAsync(Security_firm_projectContext db, ClaimsPrincipal user, Attendance att)
        {
            if (att.Property == null || att.Property.OrganizationId != OpsAccess.OrgId(user)) return false;
            if (!(user.IsInRole("OpsAdmin") || user.IsInRole("Admin") || user.IsInRole("Supervisor"))) return false;
            if (SupervisorScope.IsScoped(user)) return await SupervisorScope.CanSeePropertyAsync(db, user, att.PropertyId);
            return true;
        }

        /// <summary>Visible property ids for the staff list: null = whole company (Ops Admin / Admin), else the supervisor's properties.</summary>
        public static Task<List<int>?> StaffPropertyIdsAsync(Security_firm_projectContext db, ClaimsPrincipal user) =>
            SupervisorScope.IsScoped(user) ? SupervisorScope.VisiblePropertyIdsAsync(db, user) : Task.FromResult<List<int>?>(null);

        public static async Task<List<GuardCoverAssignment.Candidate>> ReliefCandidatesAsync(Security_firm_projectContext db, ClaimsPrincipal user, Property property, string? excludeUsername)
        {
            try
            {
                var states = await GuardCoverAssignment.LoadStatesAsync(db, user, new[] { property }, allowCrossProperty: true);
                return states.FirstOrDefault()?.Candidates.Where(cd => !string.Equals(cd.User.Username, excludeUsername, StringComparison.OrdinalIgnoreCase)).ToList() ?? new();
            }
            catch { return new(); }
        }

        private static async Task<(Attendance? Att, DigitalOB? Ob, string? Error)> LoadForAnswerAsync(Security_firm_projectContext db, ClaimsPrincipal user, int attendanceId)
        {
            var att = await db.Attendance.IgnoreQueryFilters().Include(a => a.Property).FirstOrDefaultAsync(a => a.Id == attendanceId);
            if (att == null || att.IdentityCheckIncidentId == null || !await StaffCanActAsync(db, user, att)) return (null, null, "That photo check was not found.");
            var ob = await db.DigitalOB.IgnoreQueryFilters().FirstOrDefaultAsync(o => o.Id == att.IdentityCheckIncidentId);
            if (ob == null) return (null, null, "That photo check was not found.");
            if (att.IdentityCheckStatus != Reported) return (null, null, "This photo check was already answered.");
            return (att, ob, null);
        }

        public static async Task<(bool Ok, string Message)> ConfirmAsync(Security_firm_projectContext db, ClaimsPrincipal user, int attendanceId, string? note, string actor)
        {
            var (att, ob, err) = await LoadForAnswerAsync(db, user, attendanceId);
            if (err != null) return (false, err);
            note = string.IsNullOrWhiteSpace(note) ? null : note.Trim();
            if (note != null && note.Length > 500) note = note[..500];
            var now = DateTime.UtcNow;
            var who = EmergencyExitService.Trunc(actor, 120);
            att!.IdentityCheckStatus = Confirmed;
            ob!.Status = "Resolved";
            ob.ResolvedAt = now;
            ob.ResolvedBy = who;
            ob.ResolutionNotes = EmergencyExitService.Trunc(note ?? "The supervisor checked and confirmed this is the right guard.", 1000);
            ob.AcknowledgedBy ??= who;
            ob.AcknowledgedAt ??= now;
            ob.LastAdminActionAt = now;
            await CriticalIncidents.AddTimelineAsync(db, ob, actor, RoleOf(user), TlConfirmed, note ?? "The supervisor checked and confirmed this is the right guard.");
            AuditTrail.Add(db, "Attendance", "Guard Identity Confirmed", actor,
                $"Check-in #{att.Id} ({att.GuardId}) at {att.Property?.Name}: right guard confirmed. OB #{ob.Id}.", "Success", att.Property?.OrganizationId, att.PropertyId);
            await db.SaveChangesAsync();
            return (true, $"Confirmed: {ClientPortal.GuardName(att.GuardId)} is the right guard. The client can see your note.");
        }

        public static async Task<(bool Ok, string Message)> WrongAsync(Security_firm_projectContext db, ClaimsPrincipal user, int attendanceId, string? note,
            int? reliefUserId, string? clientMessage, string actor)
        {
            var (att, ob, err) = await LoadForAnswerAsync(db, user, attendanceId);
            if (err != null) return (false, err);
            note = string.IsNullOrWhiteSpace(note) ? null : EmergencyExitService.Trunc(note.Trim(), 500);
            clientMessage = string.IsNullOrWhiteSpace(clientMessage) ? null : EmergencyExitService.Trunc(clientMessage.Trim(), 500);
            var now = DateTime.UtcNow;
            var who = EmergencyExitService.Trunc(actor, 120);
            var orgId = att!.Property!.OrganizationId;
            var guard = await GuardOfAsync(db, att, orgId);
            var role = RoleOf(user);

            att.IdentityCheckStatus = Disputed;
            var closed = false;
            if (att.CheckOutTimestamp == null)
            {
                att.CheckOutTimestamp = now < att.Timestamp ? att.Timestamp : now;
                att.ExtraMinutes = OnDuty.ExtraMinutesAt(att, att.CheckOutTimestamp.Value);
                att.CheckOutByAdmin = true;
                att.CheckOutClosedBy = EmergencyExitService.Trunc(actor, 256);
                att.CheckOutNote = EmergencyExitService.Trunc($"Taken off post: wrong guard (client photo check, OB #{ob!.Id}).", 500);
                closed = true;
            }
            ob!.IncidentType = WrongType;
            ob.Priority = "High";
            ob.AssignedSupervisor ??= who;
            ob.AcknowledgedBy ??= who;
            ob.AcknowledgedAt ??= now;
            ob.LastAdminActionAt = now;
            await CriticalIncidents.AddTimelineAsync(db, ob, actor, role, TlWrong,
                "The supervisor confirmed this was not the right guard. The guard was taken off post" + (closed ? " and the check-in was closed." : "."));
            if (note != null) await CriticalIncidents.AddTimelineAsync(db, ob, actor, role, TlInternal, note);
            if (clientMessage != null) await CriticalIncidents.AddTimelineAsync(db, ob, actor, role, TlClientUpdate, clientMessage);
            if (guard != null)
                GuardNotifications.Add(db, guard, NotifType, $"You have been taken off post at {att.Property.Name}. Contact your supervisor now.", GuardNotifications.HistoryUrl, urgent: true);
            db.AdminNotifications.Add(new AdminNotification
            {
                OrganizationId = orgId, Type = NotifType, CreatedBy = who, Link = $"{OpsLink}#check-{att.Id}",
                Message = EmergencyExitService.Trunc($"Wrong guard on post at {att.Property.Name}: {att.GuardId} taken off post by {actor}. Incident OB #{ob.Id} opened.", 300)
            });
            AuditTrail.Add(db, "Attendance", "Guard Identity Disputed", actor,
                $"Check-in #{att.Id} ({att.GuardId}) at {att.Property.Name}: wrong guard. Check-in {(closed ? "closed by admin" : "already closed")}. OB #{ob.Id} is now an open '{WrongType}' incident.",
                "Success", orgId, att.PropertyId);
            await db.SaveChangesAsync();

            var result = $"Marked wrong guard. {att.GuardId} is off post" + (closed ? " and the check-in is closed" : "") + $"; incident OB #{ob.Id} is open.";
            if (reliefUserId is int rid && rid > 0)
            {
                var (ok, msg) = await GuardCoverAssignment.AssignAsync(db, user, att.Property.Id, rid, guard?.Id,
                    $"Relief for wrong guard (photo check, OB #{ob.Id}).", allowCrossProperty: true, confirmed: true);
                if (ok)
                {
                    var relief = await db.Users.IgnoreQueryFilters().FirstOrDefaultAsync(u => u.Id == rid);
                    var reliefName = ClientPortal.GuardName(relief?.Username ?? relief?.Email);
                    await CriticalIncidents.AddTimelineAsync(db, ob, actor, role, TlRelief, $"Relief guard {reliefName} has been sent to the post.");
                    var rostered = relief != null && await AddReliefShiftAsync(db, att, relief, guard, actor, ob.Id);
                    await db.SaveChangesAsync();
                    result += $" Relief guard {reliefName} assigned and notified" + (rostered ? " (added to today's roster as cover)." : ".");
                }
                else result += " Relief guard NOT assigned: " + msg;
            }
            return (true, result);
        }

        /// <summary>Adds the relief guard to today's roster at the property as a cover shift, when they have no shift with that name today.</summary>
        private static async Task<bool> AddReliefShiftAsync(Security_firm_projectContext db, Attendance att, User relief, User? wrong, string actor, int obId)
        {
            try
            {
                var today = KenyaTime.Today();
                var orgId = att.Property!.OrganizationId;
                var shiftName = string.IsNullOrWhiteSpace(att.Shift) ? "Day" : att.Shift;
                ShiftAssignment? model = null;
                if (wrong != null)
                    model = await db.ShiftAssignments.IgnoreQueryFilters().AsNoTracking()
                        .FirstOrDefaultAsync(a => a.GuardUserId == wrong.Id && a.Date == today && a.PropertyId == att.PropertyId);
                TimeSpan start, end;
                if (model != null) { start = model.StartTime; end = model.EndTime; shiftName = model.ShiftName; }
                else
                {
                    var def = await db.ShiftDefinitions.IgnoreQueryFilters().AsNoTracking()
                        .FirstOrDefaultAsync(d => d.OrganizationId == orgId && d.PropertyId == att.PropertyId && d.DayOfWeek == null && d.HolidayId == null && d.ShiftName == shiftName);
                    if (def == null) return false;
                    start = def.StartTime; end = def.EndTime;
                }
                if (await db.ShiftAssignments.IgnoreQueryFilters().AnyAsync(a => a.GuardUserId == relief.Id && a.Date == today && a.ShiftName == shiftName)) return false;
                db.ShiftAssignments.Add(new ShiftAssignment
                {
                    OrganizationId = orgId, GuardUserId = relief.Id, PropertyId = att.Property.Id, Date = today, ShiftName = shiftName,
                    StartTime = start, EndTime = end, IsCover = true, CreatedBy = EmergencyExitService.Trunc(actor, 256),
                    Notes = $"Relief for wrong guard (photo check, OB #{obId})."
                });
                return true;
            }
            catch { return false; }
        }

        private static string RoleOf(ClaimsPrincipal u) => u.IsInRole("OpsAdmin") ? "OpsAdmin" : u.IsInRole("Admin") ? "Admin" : "Supervisor";
    }

    /// <summary>Model for Views/Shared/_PhotoCheckCard.cshtml.</summary>
    public sealed class PhotoCheckCardModel
    {
        public GuardIdentityChecks.CheckRow Row { get; init; } = null!;
        public List<GuardCoverAssignment.Candidate> Relief { get; init; } = new();
        public string ReturnUrl { get; init; } = "";
        public bool CanAct { get; init; } = true;
    }
}
