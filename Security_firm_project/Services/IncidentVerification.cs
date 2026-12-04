using System.Security.Claims;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Security_firm_project.Data;
using Security_firm_project.Models;

namespace Security_firm_project.Services
{
    /// <summary>
    /// Follow-up verification of resolved Digital OB incidents.
    /// Status stays "Resolved" (all existing Status == "Resolved" logic keeps working); VerificationStatus tracks
    /// Pending -> Verified, or Reopened (Status goes back to Open/Assigned). Null = legacy / auto-logged, treated as verified.
    /// Verifier: an admin of the org, or a supervisor covering the property (zone/property/assigned scope); never the resolver.
    /// </summary>
    public static class IncidentVerification
    {
        public const string Pending = "Pending", Verified = "Verified", Reopened = "Reopened";
        public const string NotifType = "IncidentVerify";
        public const string Link = "/Incidents/Verify";
        public static readonly TimeSpan FollowUpWindow = TimeSpan.FromHours(24);

        public static bool IsAwaiting(DigitalOB o) => o.Status == "Resolved" && o.VerificationStatus == Pending;
        public static bool IsOverdue(DigitalOB o) => IsAwaiting(o) && o.FollowUpDueAt.HasValue && o.FollowUpDueAt.Value < DateTime.UtcNow;

        /// <summary>Apply the "resolved, pending verification" fields to a tracked entity (caller saves).</summary>
        public static void MarkResolved(DigitalOB e, string resolvedBy, DateTime nowUtc, string? photoPath = null)
        {
            e.VerificationStatus = Pending;
            e.ResolvedBy = EmergencyExitService.Trunc(resolvedBy ?? "", 120);
            e.FollowUpDueAt = nowUtc.Add(FollowUpWindow);
            e.VerifiedBy = null; e.VerifiedAt = null; e.VerificationNote = null; e.OverdueNotifiedAt = null;
            if (photoPath != null)
            {
                e.ResolutionPhotoPath = photoPath;
                e.ResolutionPhotoRemoved = false;
            }
        }

        // ── Resolution proof photo ──
        public const string PhotoWebDir = "/uploads/incidents/resolutions";
        public const string PhotoSubdir = "incidents/resolutions";
        public const long MaxPhotoBytes = 2 * 1024 * 1024;

        /// <summary>Validate (image/jpeg|png|webp, magic bytes, &lt;= 2 MB) and save an optional proof photo. Returns (webPath, error); both null when no file.</summary>
        public static Task<(string? Path, string? Error)> SavePhotoAsync(IUploadStorage uploads, IFormFile? file) =>
            SavePhotoAsync(uploads, file, stampUtc: null);

        /// <summary>
        /// Saves a proof photo. When <paramref name="stampUtc"/> is set, this is the resolution photo:
        /// the server shrinks it and burns that instant (Kenya time) into the JPEG. Timeline photos pass null and keep the previous save.
        /// </summary>
        public static Task<(string? Path, string? Error)> SavePhotoAsync(IUploadStorage uploads, IFormFile? file, DateTime? stampUtc) =>
            SavePhotoAsync(uploads, file, stampUtc, who: null);

        /// <summary>
        /// Saves a resolution or timeline photo with the two-line details strip: <paramref name="who"/> (for example "Resolved by Jane Doe"),
        /// then the date and time in Kenya time.
        /// </summary>
        public static async Task<(string? Path, string? Error)> SavePhotoAsync(IUploadStorage uploads, IFormFile? file, DateTime? stampUtc, string? who)
        {
            if (file == null || file.Length == 0) return (null, null);
            if (file.Length > MaxPhotoBytes) return (null, "Proof photo must be 2 MB or smaller.");
            var buf = new byte[file.Length];
            await using (var s = file.OpenReadStream())
            {
                var read = 0;
                while (read < buf.Length) { var n = await s.ReadAsync(buf.AsMemory(read)); if (n == 0) break; read += n; }
                if (read != buf.Length) return (null, "Could not read the proof photo.");
            }
            string? ext = null;
            if (buf.Length > 3 && buf[0] == 0xFF && buf[1] == 0xD8 && buf[2] == 0xFF) ext = ".jpg";
            else if (buf.Length > 8 && buf[0] == 0x89 && buf[1] == 0x50 && buf[2] == 0x4E && buf[3] == 0x47) ext = ".png";
            else if (buf.Length > 12 && buf[0] == 0x52 && buf[1] == 0x49 && buf[2] == 0x46 && buf[3] == 0x46 && buf[8] == 0x57 && buf[9] == 0x45 && buf[10] == 0x42 && buf[11] == 0x50) ext = ".webp";
            var ct = (file.ContentType ?? "").ToLower();
            if (ext == null || !(ct == "image/jpeg" || ct == "image/png" || ct == "image/webp" || ct == "image/jpg"))
                return (null, "Proof photo must be a JPEG, PNG or WebP image.");
            if (stampUtc == null)
            {
                var name = $"{Guid.NewGuid():N}{ext}";
                await File.WriteAllBytesAsync(System.IO.Path.Combine(uploads.GetSubdirectory(PhotoSubdir), name), buf);
                return ($"{PhotoWebDir}/{name}", null);
            }

            var stamped = CheckInPhoto.Prepare(buf, stampUtc.Value, who);
            if (stamped == null) return (null, "Proof photo could not be saved. Please retake it and try again.");
            var stampedName = string.IsNullOrWhiteSpace(who) ? $"{Guid.NewGuid():N}.jpg" : CheckInPhoto.StampedName($"{Guid.NewGuid():N}");
            await File.WriteAllBytesAsync(System.IO.Path.Combine(uploads.GetSubdirectory(PhotoSubdir), stampedName), stamped);
            return ($"{PhotoWebDir}/{stampedName}", null);
        }

        /// <summary>Physical file for a stored proof photo path, or null if invalid/missing.</summary>
        public static string? PhotoFile(IUploadStorage uploads, string? webPath)
        {
            if (string.IsNullOrWhiteSpace(webPath) || !webPath.StartsWith(PhotoWebDir + "/", StringComparison.OrdinalIgnoreCase)) return null;
            var name = System.IO.Path.GetFileName(webPath);
            if (name.Length == 0 || name.Contains("..")) return null;
            var full = System.IO.Path.Combine(uploads.GetSubdirectory(PhotoSubdir), name);
            return File.Exists(full) ? full : null;
        }

        public static string PhotoUrl(DigitalOB o) => $"{Link}?handler=Photo&id={o.Id}";

        /// <summary>Who may view an incident's proof photo: admins of the org, supervisors in scope, the assigned guard / logger / resolver.</summary>
        public static bool CanSeeIncident(Viewer v, DigitalOB e)
        {
            if (v.IsAdmin || v.IsSupervisor) return InScope(v, e);
            if (e.Property != null && e.Property.OrganizationId != v.OrgId) return false;
            return (!string.IsNullOrWhiteSpace(e.AssignedGuardId) && v.Keys.Contains(e.AssignedGuardId.Trim()))
                || (!string.IsNullOrWhiteSpace(e.GuardId) && v.Keys.Contains(e.GuardId.Trim()))
                || IsResolver(v, e);
        }

        // ── Who is looking ──
        public sealed class Viewer
        {
            public bool IsAdmin { get; init; }
            public bool IsSupervisor { get; init; }
            public int OrgId { get; init; }
            public string Name { get; init; } = "";
            public HashSet<string> Keys { get; init; } = new(StringComparer.OrdinalIgnoreCase);
            public HashSet<int> PropertyIds { get; init; } = new();
            public HashSet<string> SupervisorKeys { get; init; } = new(StringComparer.OrdinalIgnoreCase);
        }

        /// <summary>Viewer scope, cached per request.</summary>
        public static Viewer GetViewer(Security_firm_projectContext db, ClaimsPrincipal u, HttpContext? http = null)
        {
            const string key = "__incident_verify_viewer";
            if (http != null && http.Items.TryGetValue(key, out var cached) && cached is Viewer cv) return cv;
            var name = (u.FindFirstValue(ClaimTypes.Name) ?? u.Identity?.Name ?? "").Trim();
            var keys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if (name.Length > 0) keys.Add(name);
            var org = EmergencyExitService.OrgId(u);
            var isAdmin = u.IsInRole("Admin") || u.IsInRole("OpsAdmin");
            var isSup = !isAdmin && u.IsInRole("Supervisor");
            var propertyIds = new HashSet<int>();
            var supKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            try
            {
                var lname = name.ToLower();
                var me = lname.Length == 0 ? null : db.Users.FirstOrDefault(x => x.OrganizationId == org &&
                    ((x.Email != null && x.Email.ToLower() == lname) || (x.Username != null && x.Username.ToLower() == lname)));
                if (me != null)
                {
                    if (!string.IsNullOrWhiteSpace(me.Email)) keys.Add(me.Email.Trim());
                    if (!string.IsNullOrWhiteSpace(me.Username)) keys.Add(me.Username.Trim());
                    keys.Add(GuardIdentity.CanonicalId(me));
                }
                if (isSup)
                {
                    var (sup, properties) = IncidentAssignment.SupervisorScopeAsync(db, name).GetAwaiter().GetResult();
                    if (sup != null)
                    {
                        foreach (var s in properties) propertyIds.Add(s.Id);
                        foreach (var s in EmergencyExitService.SupervisorPropertyIds(db, sup)) propertyIds.Add(s);
                        foreach (var k in IncidentAssignment.SupervisorKeys(sup)) supKeys.Add(k);
                    }
                }
            }
            catch { /* scope lookup failure => no verify rights */ }
            var v = new Viewer { IsAdmin = isAdmin, IsSupervisor = isSup, OrgId = org, Name = name, Keys = keys, PropertyIds = propertyIds, SupervisorKeys = supKeys };
            if (http != null) http.Items[key] = v;
            return v;
        }

        public static bool IsResolver(Viewer v, DigitalOB e) =>
            !string.IsNullOrWhiteSpace(e.ResolvedBy) && v.Keys.Contains(e.ResolvedBy.Trim());

        /// <summary>Incident is in the viewer's verify scope (ignores the self-verification rule).</summary>
        public static bool InScope(Viewer v, DigitalOB e)
        {
            if (v.IsAdmin) return e.Property == null || e.Property.OrganizationId == v.OrgId;
            if (!v.IsSupervisor) return false;
            if (e.Property != null && e.Property.OrganizationId != v.OrgId) return false;
            return v.PropertyIds.Contains(e.PropertyId) ||
                   (!string.IsNullOrWhiteSpace(e.AssignedSupervisor) && v.SupervisorKeys.Contains(e.AssignedSupervisor.Trim().ToLower()));
        }

        public static string? CannotVerifyReason(Viewer v, DigitalOB e)
        {
            if (!IsAwaiting(e)) return "This incident is not awaiting verification.";
            if (!InScope(v, e)) return "Only an admin or a supervisor covering this property can verify it.";
            if (IsResolver(v, e)) return "You resolved this incident, so someone else must verify it.";
            return null;
        }

        /// <summary>Awaiting-verification incidents in the viewer's scope (org-wide query, filtered in memory for supervisors).</summary>
        public static async Task<List<DigitalOB>> AwaitingAsync(Security_firm_projectContext db, Viewer v)
        {
            if (!v.IsAdmin && !v.IsSupervisor) return new();
            var list = await ObPropertyLocation.WithPlace(db.DigitalOB)
                .Where(o => o.Property != null && o.Property.OrganizationId == v.OrgId && o.Status == "Resolved" && o.VerificationStatus == Pending)
                .OrderBy(o => o.FollowUpDueAt).Take(500).ToListAsync();
            return list.Where(o => InScope(v, o)).ToList();
        }

        /// <summary>Nav badge: awaiting verification in scope; Overdue = any past the follow-up time.</summary>
        public static (int Count, bool Overdue) NavBadge(Security_firm_projectContext db, ClaimsPrincipal u, HttpContext? http)
        {
            try
            {
                if (!u.IsInRole("Admin") && !u.IsInRole("Supervisor")) return (0, false);
                var v = GetViewer(db, u, http);
                var list = AwaitingAsync(db, v).GetAwaiter().GetResult();
                return (list.Count, list.Any(IsOverdue));
            }
            catch { return (0, false); }
        }

        // ── Recipients ──
        /// <summary>Supervisors who cover the incident's property (zone, property supervisor, assigned property, assigned supervisor); falls back to org supervisors without a fixed property.</summary>
        public static async Task<List<User>> SupervisorVerifiersAsync(Security_firm_projectContext db, DigitalOB e)
        {
            var property = e.Property ?? await db.Properties.IgnoreQueryFilters().FirstOrDefaultAsync(s => s.Id == e.PropertyId);
            if (property == null) return new();
            var list = EmergencyExitService.SupervisorsForProperty(db, property);
            var supKey = (e.AssignedSupervisor ?? "").Trim().ToLower();
            var more = await db.Users.Where(u => u.Role == "Supervisor" && u.OrganizationId == property.OrganizationId &&
                (u.AssignedPropertyId == property.Id ||
                 (supKey != "" && ((u.Email != null && u.Email.ToLower() == supKey) || (u.Username != null && u.Username.ToLower() == supKey))))).ToListAsync();
            list.AddRange(more);
            if (list.Count == 0)
                list = await db.Users.Where(u => u.Role == "Supervisor" && u.OrganizationId == property.OrganizationId && (u.AssignedPropertyId == null && (u.AssignedProperty == null || u.AssignedProperty == ""))).ToListAsync();
            var resolver = (e.ResolvedBy ?? "").Trim().ToLower();
            return list.GroupBy(u => u.Id).Select(g => g.First())
                .Where(u => resolver == "" || !(string.Equals(u.Email, resolver, StringComparison.OrdinalIgnoreCase) || string.Equals(u.Username, resolver, StringComparison.OrdinalIgnoreCase)
                                               || string.Equals(GuardIdentity.CanonicalId(u), resolver, StringComparison.OrdinalIgnoreCase)))
                .ToList();
        }

        private static async Task NotifyVerifiersAsync(Security_firm_projectContext db, IEmailSender email, ILogger logger, DigitalOB e,
            string type, string message, bool urgent, string subject, string heading, string actor)
        {
            var property = e.Property ?? await db.Properties.IgnoreQueryFilters().FirstOrDefaultAsync(s => s.Id == e.PropertyId);
            if (property?.OrganizationId == null) return;
            var org = property.OrganizationId;
            var sups = await SupervisorVerifiersAsync(db, e);
            var admins = await db.Users.Where(u => u.Role == "Admin" && u.OrganizationId == org).ToListAsync();
            var html = EmergencyExitService.Html(heading, new (string, string?)[]
            {
                ("Incident", $"{RefLabels.Ob(e)} ({e.Priority})"),
                ("Property", property.Name),
                ("Description", EmergencyExitService.Trunc(e.Description ?? "", 300)),
                ("Resolved by", e.ResolvedBy),
                ("Resolved at", EmergencyExitService.Eat(e.ResolvedAt)),
                ("Resolution note", e.ResolutionNotes),
                ("Proof photo", string.IsNullOrEmpty(e.ResolutionPhotoPath) ? null : "A proof photo was attached - view it in the app (Incidents > Verify)."),
                ("Verify by", EmergencyExitService.Eat(e.FollowUpDueAt)),
            }, "Open the app: Incidents > Verify to confirm or reopen.");
            await EmergencyExitService.NotifyUsersAsync(db, email, logger, org, sups, type, message, $"{Link}#ob-{e.Id}", urgent, subject, html);
            await EmergencyExitService.EmailAsync(email, logger, admins.Select(a => a.Email), subject, html);
        }

        /// <summary>After a resolve was saved: notify verifiers (in-app + email when configured). Never throws.</summary>
        public static async Task OnResolvedAsync(Security_firm_projectContext db, IEmailSender email, ILogger logger, DigitalOB e, string actor)
        {
            try
            {
                await NotifyVerifiersAsync(db, email, logger, e, NotifType,
                    $"{RefLabels.Ob(e)} resolved by {e.ResolvedBy} - please verify by {EmergencyExitService.Eat(e.FollowUpDueAt, "dd MMM HH:mm")}.",
                    false, $"Verify resolved incident {RefLabels.Ob(e)}", "An incident was marked resolved and needs verification", actor);
            }
            catch (Exception ex) { logger.LogWarning(ex, "Verification notifications for OB #{Id} failed", e.Id); }
        }

        /// <summary>Lazy overdue check (called on incident page loads): notifies once per overdue incident in the org.</summary>
        public static async Task CheckOverdueAsync(Security_firm_projectContext db, IEmailSender email, ILogger logger, int orgId)
        {
            if (orgId <= 0) return;
            try
            {
                var now = DateTime.UtcNow;
                var due = await db.DigitalOB.Include(o => o.Property)
                    .Where(o => o.Property != null && o.Property.OrganizationId == orgId && o.Status == "Resolved" && o.VerificationStatus == Pending
                             && o.FollowUpDueAt != null && o.FollowUpDueAt < now && o.OverdueNotifiedAt == null)
                    .Take(50).ToListAsync();
                foreach (var e in due)
                {
                    // Atomic claim so concurrent page loads notify only once.
                    var rows = await db.DigitalOB.Where(o => o.Id == e.Id && o.OverdueNotifiedAt == null)
                        .ExecuteUpdateAsync(s => s.SetProperty(o => o.OverdueNotifiedAt, now));
                    if (rows == 0) continue;
                    e.OverdueNotifiedAt = now;
                    await NotifyVerifiersAsync(db, email, logger, e, NotifType,
                        $"Verification overdue: {RefLabels.Ob(e)} (resolved by {e.ResolvedBy}) was due {EmergencyExitService.Eat(e.FollowUpDueAt, "dd MMM HH:mm")}.",
                        true, $"OVERDUE: verify resolved incident {RefLabels.Ob(e)}", "Verification of a resolved incident is overdue", "System");
                }
            }
            catch (Exception ex) { logger.LogWarning(ex, "Overdue verification check failed for org {Org}", orgId); }
            await CriticalIncidents.CheckEscalationsAsync(db, email, logger, orgId);
        }

        public static void Audit(Security_firm_projectContext db, string actor, string action, string detail, string status = "Success", int? organizationId = null, int? propertyId = null) =>
            AuditTrail.Add(db, "Incident", action, actor, detail, status, organizationId, propertyId);

        /// <summary>Confirm the resolution. Returns an error message or null.</summary>
        public static async Task<string?> ConfirmAsync(Security_firm_projectContext db, Viewer v, DigitalOB e, string? note)
        {
            var why = CannotVerifyReason(v, e);
            if (why != null) { Audit(db, v.Name, "Verify incident resolution", $"Denied: {RefLabels.Ob(e)}: {why}", "Failed"); await db.SaveChangesAsync(); return why; }
            note = (note ?? "").Trim();
            if (note.Length > 500) return "Note must be at most 500 characters.";
            var now = DateTime.UtcNow;
            var rows = await db.DigitalOB.Where(o => o.Id == e.Id && o.Status == "Resolved" && o.VerificationStatus == Pending)
                .ExecuteUpdateAsync(s => s.SetProperty(o => o.VerificationStatus, Verified).SetProperty(o => o.VerifiedBy, EmergencyExitService.Trunc(v.Name, 120))
                    .SetProperty(o => o.VerifiedAt, now).SetProperty(o => o.VerificationNote, note.Length == 0 ? null : note));
            if (rows == 0) return $"{RefLabels.Ob(e)} was already handled by someone else.";
            Audit(db, v.Name, "Verify incident resolution", $"{RefLabels.Ob(e)} resolution by {e.ResolvedBy} confirmed{(note.Length > 0 ? ": " + note : "")}");
            await CriticalIncidents.AddTimelineAsync(db, e, v.Name, v.IsAdmin ? "Admin" : "Supervisor", "Verified", note.Length > 0 ? note : null);
            foreach (var g in await GuardNotifications.InvolvedGuardsAsync(db, e, v.Name))
                GuardNotifications.Add(db, g, GuardNotifications.IncidentVerified,
                    $"Your resolution of {RefLabels.Ob(e)} was verified by {v.Name}.{(note.Length > 0 ? " " + note : "")}", GuardNotifications.IncidentLink(e.Id));
            await db.SaveChangesAsync();
            return null;
        }

        /// <summary>Not resolved: reopen (note required), notify the assignee, audit and OB history entry. Returns an error message or null.</summary>
        public static async Task<string?> ReopenAsync(Security_firm_projectContext db, IEmailSender email, ILogger logger, Viewer v, DigitalOB e, string? note)
        {
            var why = CannotVerifyReason(v, e);
            if (why != null) { Audit(db, v.Name, "Reopen unverified incident", $"Denied: {RefLabels.Ob(e)}: {why}", "Failed"); await db.SaveChangesAsync(); return why; }
            note = (note ?? "").Trim();
            if (note.Length < 5) return "Say why it is not resolved (at least 5 characters).";
            if (note.Length > 500) return "Note must be at most 500 characters.";
            var now = DateTime.UtcNow;
            var hasGuard = !string.IsNullOrWhiteSpace(e.AssignedGuardId);
            var newStatus = (!string.IsNullOrWhiteSpace(e.AssignedSupervisor) || !string.IsNullOrWhiteSpace(e.AssignedAdmin) || hasGuard) ? "Assigned" : "Open";
            var rows = await db.DigitalOB.Where(o => o.Id == e.Id && o.Status == "Resolved" && o.VerificationStatus == Pending)
                .ExecuteUpdateAsync(s => s.SetProperty(o => o.Status, newStatus).SetProperty(o => o.ResolvedAt, (DateTime?)null)
                    .SetProperty(o => o.VerificationStatus, Reopened).SetProperty(o => o.VerifiedBy, EmergencyExitService.Trunc(v.Name, 120))
                    .SetProperty(o => o.VerifiedAt, now).SetProperty(o => o.VerificationNote, note)
                    .SetProperty(o => o.ReopenCount, o => o.ReopenCount + 1)
                    .SetProperty(o => o.GuardStatus, o => o.AssignedGuardId != null ? "Assigned" : o.GuardStatus)
                    .SetProperty(o => o.GuardResolvedAt, o => o.AssignedGuardId != null ? (DateTime?)null : o.GuardResolvedAt));
            if (rows == 0) return $"{RefLabels.Ob(e)} was already handled by someone else.";

            var property = e.Property?.Name ?? "the property";
            var msg = $"{RefLabels.Ob(e)} was NOT verified as resolved and has been reopened by {v.Name}: {note}";
            Audit(db, v.Name, "Reopen unverified incident", $"{RefLabels.Ob(e)} resolution by {e.ResolvedBy} rejected; status -> {newStatus}: {note}");
            await CriticalIncidents.AddTimelineAsync(db, e, v.Name, v.IsAdmin ? "Admin" : "Supervisor", "Reopened", note);
            db.DigitalOB.Add(new DigitalOB
            {
                GuardId = EmergencyExitService.Trunc(v.Name, 120), PropertyId = e.PropertyId, IncidentType = "Incident Reopened", EntryType = "Incident",
                Priority = "Low", Shift = e.Shift, Timestamp = now, Status = "Resolved", ResolvedAt = now,
                ResolvedBy = "System", VerificationStatus = Verified, VerifiedBy = "System (auto log)", VerifiedAt = now,
                Description = EmergencyExitService.Trunc($"Follow-up verification: {RefLabels.Ob(e)} reopened by {v.Name} (resolved earlier by {e.ResolvedBy}). Reason: {note}", 1000),
                ResolutionNotes = $"Auto log for reopened {RefLabels.Ob(e)}."
            });
            await db.SaveChangesAsync();

            // Notify the assignee(s): assigned guard, else assigned supervisor, else admins (+ the resolver if they are a user).
            try
            {
                var org = v.OrgId;
                var keys = new[] { e.AssignedGuardId, e.AssignedSupervisor, e.ResolvedBy }
                    .Where(k => !string.IsNullOrWhiteSpace(k)).Select(k => k!.Trim().ToLower()).Distinct().ToList();
                var users = keys.Count == 0 ? new List<User>() : await db.Users.Where(u => u.OrganizationId == org &&
                    ((u.Email != null && keys.Contains(u.Email.ToLower())) || (u.Username != null && keys.Contains(u.Username.ToLower())))).ToListAsync();
                if (hasGuard)
                {
                    var g = await GuardIdentity.FindGuardAsync(db, e.AssignedGuardId);
                    if (g != null) users.Add(g);
                }
                users = users.Where(u => !v.Keys.Contains(u.Email ?? "\0") && !v.Keys.Contains(u.Username ?? "\0")).ToList();
                var html = EmergencyExitService.Html("An incident you handled was reopened", new (string, string?)[]
                {
                    ("Incident", $"{RefLabels.Ob(e)} ({e.Priority})"), ("Property", property), ("Reopened by", v.Name),
                    ("Reason", note), ("Status", newStatus)
                });
                var link = hasGuard ? "/Guard/MyIncidents" : "/Supervisor/Incidents";
                if (users.Count > 0)
                    await EmergencyExitService.NotifyUsersAsync(db, email, logger, org, users, NotifType, msg, link, true, $"Incident {RefLabels.Ob(e)} reopened", html);
            }
            catch (Exception ex) { logger.LogWarning(ex, "Reopen notifications for OB #{Id} failed", e.Id); }
            return null;
        }

        /// <summary>"Verified by X at 14:20 EAT" / "Pending verification (due ...)" / "Verified (legacy)".</summary>
        public static string StatusText(DigitalOB o)
        {
            if (o.VerificationStatus == Reopened) return $"Reopened by {o.VerifiedBy} at {EmergencyExitService.Eat(o.VerifiedAt, "dd MMM HH:mm")}";
            if (o.Status != "Resolved") return "";
            return o.VerificationStatus switch
            {
                Pending => IsOverdue(o) ? $"Pending verification - OVERDUE (due {EmergencyExitService.Eat(o.FollowUpDueAt, "dd MMM HH:mm")})"
                                        : $"Pending verification (due {EmergencyExitService.Eat(o.FollowUpDueAt, "dd MMM HH:mm")})",
                Verified when o.VerifiedAt == null => "Verified (legacy)",
                Verified => $"Verified by {o.VerifiedBy} at {EmergencyExitService.Eat(o.VerifiedAt, "HH:mm")}" + (o.VerifiedAt.HasValue ? $" ({EmergencyExitService.ToEat(o.VerifiedAt.Value):dd MMM})" : ""),
                _ => "Verified (legacy)"
            };
        }
    }
}
