using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;
using Security_firm_project.Data;
using Security_firm_project.Models;
using Security_firm_project.Services;

namespace Security_firm_project.Pages.EmergencyExits
{
    /// <summary>
    /// Admin (whole organization) and Supervisor (properties in their zones / directly assigned properties; none = sees nothing)
    /// review of guard emergency exit requests: approve (auto check-out + Digital OB), reject, and assign a replacement guard.
    /// </summary>
    [Authorize(Roles = "Admin,Supervisor,OpsAdmin")]
    public class ReviewModel : PageModel
    {
        private readonly Security_firm_projectContext _db;
        private readonly IEmailSender _email;
        private readonly ILogger<ReviewModel> _logger;

        public ReviewModel(Security_firm_projectContext db, IEmailSender email, ILogger<ReviewModel> logger)
        {
            _db = db; _email = email; _logger = logger;
        }

        public record Candidate(string Id, int UserId, string Name, string Group, string Detail, double? DistanceKm, bool SameZone);

        public List<EmergencyExitRequest> Pending { get; set; } = new();
        public List<EmergencyExitRequest> NeedsCover { get; set; } = new();
        public List<EmergencyExitRequest> AwaitingCheckIn { get; set; } = new();
        public List<EmergencyExitRequest> History { get; set; } = new();
        public bool IsAdmin => User.IsInRole("Admin") || User.IsInRole("OpsAdmin");
        public bool NoScope { get; set; }

        [TempData] public string StatusMessage { get; set; } = string.Empty;
        [TempData] public bool IsSuccess { get; set; }

        private int OrgId => EmergencyExitService.OrgId(User);
        private List<int>? _propertyIds;
        private string Actor => EmergencyExitService.Trunc(User.FindFirstValue(ClaimTypes.Name) ?? User.Identity?.Name ?? (IsAdmin ? "admin" : "supervisor"), 256);

        private IQueryable<EmergencyExitRequest> Scoped()
        {
            _propertyIds ??= EmergencyExitService.ScopePropertyIds(_db, User);
            return EmergencyExitService.InScope(_db.EmergencyExitRequests, OrgId, _propertyIds);
        }

        public async Task OnGetAsync()
        {
            var q = Scoped().Include(r => r.Property);
            NoScope = _propertyIds != null && _propertyIds.Count == 0;
            var pending = await q.Where(r => r.Status == "Pending").ToListAsync();
            Pending = pending.OrderByDescending(r => r.IsUrgent).ThenBy(r => r.RequestedAt).ToList();
            NeedsCover = await q.Where(r => r.Status == "Approved" && r.ReliefGuardId == null).OrderBy(r => r.ReviewedAt).ToListAsync();
            AwaitingCheckIn = await q.Where(r => r.Status == "Approved" && r.ReliefGuardId != null && r.ReliefCheckedInAt == null).OrderBy(r => r.ReliefAssignedAt).ToListAsync();
            History = await q.Where(r => r.Status != "Pending").OrderByDescending(r => r.RequestedAt).Take(100).ToListAsync();
            await LoadPoolAsync();

            // Viewing the page reads this user's emergency notifications.
            if (!IsAdmin && EmergencyExitService.FindSupervisor(_db, User) is User sup)
                await _db.UserNotifications.Where(n => n.UserId == sup.Id && n.ReadAt == null && n.Type == EmergencyExitService.NotifType)
                    .ExecuteUpdateAsync(u => u.SetProperty(n => n.ReadAt, DateTime.UtcNow));
        }

        /// <summary>
        /// Replacement pool: OFF-DUTY guards in scope (on-duty guards and guards who are themselves leaving are excluded).
        /// Admin: all org guards. Supervisor: guards assigned to their properties, plus guards with no assigned property.
        /// </summary>
        private sealed class PoolGuard
        {
            public required User User { get; init; }
            public required string Id { get; init; }
            public Property? Property { get; init; }
            public DateTime? LastOutUtc { get; init; }
            public int CoversToday { get; init; }
        }

        private List<PoolGuard>? _pool;

        private async Task LoadPoolAsync()
        {
            if (_pool != null) return;
            var org = OrgId;
            _propertyIds ??= EmergencyExitService.ScopePropertyIds(_db, User);
            var properties = await _db.Properties.Where(s => s.OrganizationId == org && (_propertyIds == null || _propertyIds.Contains(s.Id))).ToListAsync();
            var byId = properties.ToDictionary(s => s.Id);
            var guards = await _db.Users.Where(u => u.Role == "Guard" && u.OrganizationId == org).ToListAsync();
            if (_propertyIds != null)
                guards = guards.Where(g => g.AssignedPropertyId == null || byId.ContainsKey(g.AssignedPropertyId.Value)).ToList();

            var nowUtc = DateTime.UtcNow;
            var since = nowUtc.AddHours(-16);
            var todayStartUtc = KenyaTime.Today().AddHours(-3); // EAT midnight in UTC (Attendance basis)
            var open = await _db.Attendance.Where(a => a.CheckOutTimestamp == null && a.Timestamp >= OnDuty.HardCutUtc() && (a.ExtendedUntilUtc ?? a.PlannedEndUtc ?? a.Timestamp.AddHours(OnDuty.FallbackShiftHours)) >= OnDuty.GraceCutUtc()).Select(a => a.GuardId.ToLower()).ToListAsync();
            var outs = await _db.Attendance.Where(a => a.CheckOutTimestamp != null && a.CheckOutTimestamp >= todayStartUtc)
                .Select(a => new { G = a.GuardId.ToLower(), a.CheckOutTimestamp }).ToListAsync();
            var leaving = await _db.EmergencyExitRequests.Where(r => r.OrganizationId == org && (r.Status == "Pending" ||
                    (r.Status == "Approved" && r.ReviewedAt >= since))).Select(r => r.GuardId).ToListAsync();
            var covers = await _db.EmergencyExitRequests.Where(r => r.OrganizationId == org && r.ReliefGuardId != null && r.ReliefAssignedAt >= todayStartUtc)
                .Select(r => r.ReliefGuardId!).ToListAsync();

            _pool = new List<PoolGuard>();
            foreach (var g in guards)
            {
                var id = GuardIdentity.CanonicalId(g);
                var keys = EmergencyExitService.GuardKeys(g);
                if (leaving.Contains(id) || open.Any(k => keys.Contains(k))) continue; // on duty or leaving: not offered
                Property? property = null;
                if (g.AssignedPropertyId != null) byId.TryGetValue(g.AssignedPropertyId.Value, out property);
                _pool.Add(new PoolGuard
                {
                    User = g, Id = id, Property = property,
                    LastOutUtc = outs.Where(o => keys.Contains(o.G)).Max(o => o.CheckOutTimestamp),
                    CoversToday = covers.Count(c => c == id)
                });
            }
        }

        /// <summary>Great-circle distance in km (Haversine). Null when either property has no coordinates (0,0).</summary>
        private static double? DistanceKm(Property a, Property b)
        {
            if ((a.Latitude == 0 && a.Longitude == 0) || (b.Latitude == 0 && b.Longitude == 0)) return null;
            static double Rad(double d) => d * Math.PI / 180;
            var dLat = Rad(b.Latitude - a.Latitude); var dLon = Rad(b.Longitude - a.Longitude);
            var h = Math.Sin(dLat / 2) * Math.Sin(dLat / 2) + Math.Cos(Rad(a.Latitude)) * Math.Cos(Rad(b.Latitude)) * Math.Sin(dLon / 2) * Math.Sin(dLon / 2);
            return 6371.0 * 2 * Math.Atan2(Math.Sqrt(h), Math.Sqrt(1 - h));
        }

        /// <summary>Replacement options for one request: "same" (off duty, assigned to the request's property), "nearby"
        /// (off duty at other in-scope properties: same zone first, then by distance; unknown distance last), "unassigned".</summary>
        public List<Candidate> CandidatesFor(EmergencyExitRequest r)
        {
            if (_pool == null) return new();
            var list = new List<Candidate>();
            foreach (var p in _pool)
            {
                var group = p.Property == null ? "unassigned" : (r.PropertyId.HasValue && p.Property.Id == r.PropertyId ? "same" : "nearby");
                double? km = group == "nearby" && r.Property != null ? DistanceKm(r.Property, p.Property!) : null;
                var sameZone = group == "nearby" && r.Property?.ZoneId != null && p.Property!.ZoneId == r.Property.ZoneId;
                var parts = new List<string>();
                if (!string.IsNullOrWhiteSpace(p.User.PhoneNumber)) parts.Add(p.User.PhoneNumber!.Trim());
                if (p.Property != null) parts.Add(p.Property.Name);
                if (group == "nearby") parts.Add((km.HasValue ? $"{km.Value:0.0} km" : "distance unknown") + (sameZone ? ", same zone" : ""));
                parts.Add(p.LastOutUtc.HasValue ? $"off duty since {EmergencyExitService.Eat(p.LastOutUtc, "HH:mm")}" : "not checked in today");
                if (p.CoversToday > 0) parts.Add($"{p.CoversToday} cover(s) today");
                list.Add(new Candidate(p.Id, p.User.Id, p.Id, group, string.Join(" · ", parts), km, sameZone));
            }
            return list.OrderBy(c => c.Group == "same" ? 0 : c.Group == "nearby" ? 1 : 2)
                .ThenByDescending(c => c.SameZone).ThenBy(c => c.DistanceKm.HasValue ? 0 : 1).ThenBy(c => c.DistanceKm).ThenBy(c => c.Name).ToList();
        }

        private IActionResult Done(bool ok, string msg) { IsSuccess = ok; StatusMessage = msg; return RedirectToPage(); }

        private async Task NotifyGuardAsync(EmergencyExitRequest r, string message, bool urgent, string subject, string html)
        {
            var guard = r.GuardUserId.HasValue ? await _db.Users.FirstOrDefaultAsync(u => u.Id == r.GuardUserId.Value) : null;
            if (guard == null) return;
            try
            {
                await EmergencyExitService.NotifyUsersAsync(_db, _email, _logger, r.OrganizationId, new[] { guard },
                    EmergencyExitService.NotifType, message, EmergencyExitService.GuardLink, urgent, subject, html);
            }
            catch (Exception ex) { _logger.LogWarning(ex, "Notifying guard for emergency exit {Id} failed", r.Id); }
        }

        public async Task<IActionResult> OnPostApproveAsync(int id, string? note, string? reliefGuardId)
        {
            var r = await Scoped().Include(x => x.Property).FirstOrDefaultAsync(x => x.Id == id);
            if (r == null) return Done(false, "Request not found or outside your properties.");
            note = string.IsNullOrWhiteSpace(note) ? null : EmergencyExitService.Trunc(note.Trim(), 1000);
            var now = DateTime.UtcNow; var actor = Actor;
            var claimed = await _db.EmergencyExitRequests.Where(x => x.Id == id && x.Status == "Pending")
                .ExecuteUpdateAsync(u => u.SetProperty(x => x.Status, "Approved").SetProperty(x => x.ReviewedBy, actor)
                    .SetProperty(x => x.ReviewedAt, now).SetProperty(x => x.ResolvedAt, now).SetProperty(x => x.ReviewerNote, note));
            if (claimed == 0) return Done(false, "This request is no longer pending (already decided or cancelled).");
            await _db.Entry(r).ReloadAsync();

            // Auto check-out of the guard's open check-in.
            var guard = r.GuardUserId.HasValue ? await _db.Users.FirstOrDefaultAsync(u => u.Id == r.GuardUserId.Value) : null;
            var keys = guard != null ? EmergencyExitService.GuardKeys(guard) : new List<string> { r.GuardId.ToLower() };
            var att = r.AttendanceId.HasValue
                ? await _db.Attendance.Include(a => a.Property).FirstOrDefaultAsync(a => a.Id == r.AttendanceId.Value && a.CheckOutTimestamp == null)
                : null;
            att ??= await EmergencyExitService.OpenCheckInAsync(_db, keys);
            if (att != null)
            {
                var rows = await _db.Attendance.Where(a => a.Id == att.Id && a.CheckOutTimestamp == null)
                    .ExecuteUpdateAsync(u => u.SetProperty(a => a.CheckOutTimestamp, now).SetProperty(a => a.ExtraMinutes, OnDuty.ExtraMinutesAt(att, now)).SetProperty(a => a.CheckOutByAdmin, true)
                        .SetProperty(a => a.CheckOutClosedBy, actor).SetProperty(a => a.CheckOutNote, "Emergency exit (approved request)"));
                if (rows > 0) { r.CheckedOutAt = now; r.CheckedOutAttendanceId = att.Id; }
            }

            // Digital OB entry (needs a property).
            var propertyId = r.PropertyId ?? att?.PropertyId;
            if (propertyId.HasValue)
            {
                var ob = new DigitalOB
                {
                    GuardId = r.GuardId, PropertyId = propertyId.Value, IncidentType = "Emergency Exit", EntryType = "Incident",
                    Priority = r.IsUrgent ? "High" : "Medium", Shift = att?.Shift ?? "Day", Timestamp = now,
                    Description = EmergencyExitService.Trunc($"Emergency exit approved for {r.GuardId} ({r.Type}{(r.NeedsMedicalHelp ? ", needs medical help" : "")}). " +
                        $"Reason: {r.Description}. Approved by {actor}{(note != null ? $": {note}" : "")}." +
                        (r.CheckedOutAt.HasValue ? $" Checked out at {EmergencyExitService.Eat(r.CheckedOutAt)}." : " No open check-in to close."), 1000),
                    Status = "Resolved", ResolvedAt = now, ResolutionNotes = $"Emergency exit request from {r.GuardId} approved."
                };
                _db.DigitalOB.Add(ob);
                await _db.SaveChangesAsync();
                r.DigitalOBId = ob.Id;
            }
            EmergencyExitService.Audit(_db, actor, "Emergency Exit Approved",
                $"Guard: {r.GuardId} | Property: {r.Property?.Name ?? "-"} | Checked out: {(r.CheckedOutAt.HasValue ? $"yes, at {EmergencyExitService.Eat(r.CheckedOutAt)}" : "no open check-in")} | Note: {note ?? "-"}");
            await _db.SaveChangesAsync();
            // NAN-21: record the check-out on the guard's handover (if any); the replacement is that handover's expected relief until the next shift.
            if (r.CheckedOutAttendanceId is int coId && r.CheckedOutAt is DateTime coAt)
                await ShiftHandoverService.OnGuardCheckedOutAsync(_db, _logger, coId, coAt);

            await NotifyGuardAsync(r, $"Your emergency exit request was APPROVED by {actor}.{(note != null ? $" Note: {note}" : "")}{(r.CheckedOutAt.HasValue ? " You have been checked out." : "")}",
                false, "Emergency exit approved",
                EmergencyExitService.Html("Your emergency exit request was approved", new (string, string?)[]
                    { ("Property", r.Property?.Name), ("Approved by", actor), ("Note", note), ("Checked out", r.CheckedOutAt.HasValue ? EmergencyExitService.Eat(r.CheckedOutAt) : null) }));

            var msg = $"Approved emergency exit for {r.GuardId}." + (r.CheckedOutAt.HasValue ? " Their check-in was closed." : " They had no open check-in.");
            if (!string.IsNullOrWhiteSpace(reliefGuardId))
            {
                var err = await AssignReliefCoreAsync(r, reliefGuardId);
                msg += err == null ? $" Replacement: {r.ReliefGuardId}." : $" Replacement not assigned: {err}";
            }
            else msg += " Needs cover: assign a replacement guard.";
            return Done(true, msg);
        }

        public async Task<IActionResult> OnPostRejectAsync(int id, string? note)
        {
            note = (note ?? "").Trim();
            if (note.Length == 0) return Done(false, "A note is required to reject a request.");
            note = EmergencyExitService.Trunc(note, 1000);
            var r = await Scoped().Include(x => x.Property).FirstOrDefaultAsync(x => x.Id == id);
            if (r == null) return Done(false, "Request not found or outside your properties.");
            var now = DateTime.UtcNow; var actor = Actor;
            var claimed = await _db.EmergencyExitRequests.Where(x => x.Id == id && x.Status == "Pending")
                .ExecuteUpdateAsync(u => u.SetProperty(x => x.Status, "Rejected").SetProperty(x => x.ReviewedBy, actor)
                    .SetProperty(x => x.ReviewedAt, now).SetProperty(x => x.ResolvedAt, now).SetProperty(x => x.ReviewerNote, note));
            if (claimed == 0) return Done(false, "This request is no longer pending (already decided or cancelled).");
            EmergencyExitService.Audit(_db, actor, "Emergency Exit Rejected", $"Guard: {r.GuardId} | Property: {r.Property?.Name ?? "-"} | Note: {note}", "Warning");
            await _db.SaveChangesAsync();
            await NotifyGuardAsync(r, $"Your emergency exit request was REJECTED by {actor}: {note}", true, "Emergency exit rejected",
                EmergencyExitService.Html("Your emergency exit request was rejected", new (string, string?)[] { ("Property", r.Property?.Name), ("Rejected by", actor), ("Reason", note) },
                    "Contact your supervisor if this is still an emergency."));
            return Done(true, $"Rejected emergency exit for {r.GuardId}.");
        }

        public async Task<IActionResult> OnPostAssignReliefAsync(int id, string? reliefGuardId)
        {
            var r = await Scoped().Include(x => x.Property).FirstOrDefaultAsync(x => x.Id == id);
            if (r == null) return Done(false, "Request not found or outside your properties.");
            if (r.Status != "Approved") return Done(false, "A replacement can only be assigned to an approved request.");
            var err = await AssignReliefCoreAsync(r, reliefGuardId);
            return err == null ? Done(true, $"{r.ReliefGuardId} assigned to cover for {r.GuardId} at {r.Property?.Name ?? "the property"}.") : Done(false, err);
        }

        /// <summary>Records the replacement on the request (there is no per-guard shift roster to reassign) and notifies them.</summary>
        private async Task<string?> AssignReliefCoreAsync(EmergencyExitRequest r, string? reliefGuardId)
        {
            await LoadPoolAsync();
            var cand = CandidatesFor(r).FirstOrDefault(c => c.Id == reliefGuardId);
            if (cand == null) return "Choose an off-duty replacement guard from the list (in your scope, not the leaving guard).";
            var previous = r.ReliefGuardId;
            var now = DateTime.UtcNow; var actor = Actor;
            r.ReliefGuardId = cand.Id; r.ReliefGuardUserId = cand.UserId; r.ReliefAssignedAt = now; r.ReliefAssignedBy = actor;
            r.ReliefCheckedInAt = null; r.ReliefAttendanceId = null; // reassignment clears the previous replacement's check-in
            EmergencyExitService.Audit(_db, actor, previous == null ? "Emergency Cover Assigned" : "Emergency Cover Reassigned",
                $"Leaving guard: {r.GuardId} | Replacement: {cand.Id} ({cand.Detail}){(previous != null ? $" | Previous: {previous}" : "")} | Property: {r.Property?.Name ?? "-"}");
            await _db.SaveChangesAsync();

            var relief = await _db.Users.FirstOrDefaultAsync(u => u.Id == cand.UserId);
            if (relief != null && r.PropertyId.HasValue)
            {
                // Already checked in at this property? Link that check-in straight away.
                var open = await EmergencyExitService.OpenCheckInAsync(_db, EmergencyExitService.GuardKeys(relief));
                if (open != null && open.PropertyId == r.PropertyId)
                    await EmergencyExitService.LinkReliefCheckInAsync(_db, _email, _logger, r, open, actor);
            }
            if (relief != null)
            {
                var property = r.Property;
                var loc = property == null ? null : (string.IsNullOrWhiteSpace(property.Address) ? $"{property.Latitude:0.00000}, {property.Longitude:0.00000}" : $"{property.Address} ({property.Latitude:0.00000}, {property.Longitude:0.00000})");
                try
                {
                    await EmergencyExitService.NotifyUsersAsync(_db, _email, _logger, r.OrganizationId, new[] { relief }, EmergencyExitService.ReliefNotifType,
                        $"You are assigned to cover for {r.GuardId} at {property?.Name ?? "property"} from {EmergencyExitService.Eat(now, "HH:mm")} for the rest of the shift.",
                        EmergencyExitService.GuardLink, true, $"Cover assignment: {property?.Name ?? "property"} now",
                        EmergencyExitService.Html("You have been assigned to cover a shift", new (string, string?)[]
                        {
                            ("Property", property?.Name), ("Location", loc), ("Start", EmergencyExitService.Eat(now, "ddd dd MMM yyyy HH:mm")),
                            ("Covering for", r.GuardId), ("Assigned by", actor)
                        }, "Please report to the property and check in on arrival."));
                }
                catch (Exception ex) { _logger.LogWarning(ex, "Notifying replacement for emergency exit {Id} failed", r.Id); }
            }
            return null;
        }
    }
}
