using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;
using Security_firm_project.Data;
using Security_firm_project.Models;
using Security_firm_project.Services;
using System.Security.Claims;

namespace Security_firm_project.Pages.Supervisor
{
    /// <summary>
    /// Shift cover: per property, guards required this shift (Property.Day/NightGuardsRequired) vs guards on site now
    /// (open check-in at the property). When short, a supervisor (or admin) assigns another guard of the same property
    /// (User.AssignedProperty) who is not checked in anywhere. No schema change: the cover is recorded as a
    /// Digital OB entry (Category "Guard Cover"), audited, and the cover / missing guard / admins are notified.
    /// </summary>
    [Authorize(Roles = "Supervisor,Admin")]
    public class CoverageModel : PageModel
    {
        public const string Category = "Guard Cover";
        private readonly Security_firm_projectContext _db;
        public CoverageModel(Security_firm_projectContext db) => _db = db;

        public sealed class GuardRow { public User User = null!; public string Id = ""; public string Name = ""; public Attendance? Open; public string? Warning; }
        public sealed class PropertyRow
        {
            public Property Property = null!; public int Required; public List<GuardRow> OnProperty = new();
            public List<GuardRow> NotOnProperty = new(); public List<GuardRow> Candidates = new(); public List<DigitalOB> Covers = new();
            public int Missing => Math.Max(0, Required - OnProperty.Count);
        }

        public List<PropertyRow> Rows { get; set; } = new();
        public ShiftResolver.CurrentShift? Shift { get; set; }
        [TempData] public string? StatusMessage { get; set; }
        [TempData] public bool IsSuccess { get; set; }

        public async Task OnGetAsync() => await LoadAsync(null);

                public async Task<IActionResult> OnPostAssignAsync(int propertyId, int coverUserId, int? missingUserId, string? note, bool confirmCover)
        {
            if (!await SupervisorScope.CanSeePropertyAsync(_db, User, propertyId)) return Forbid();
            // Reuse shared Guard Cover Digital OB + audit + notify; never changes AssignedProperty.
            var (ok, msg) = await GuardCoverAssignment.AssignAsync(_db, User, propertyId, coverUserId, missingUserId, note,
                allowCrossProperty: false, confirmed: confirmCover);
            IsSuccess = ok;
            StatusMessage = msg;
            return RedirectToPage();
        }

        private async Task LoadAsync(int? onlyPropertyId)
        {
            var orgId = await ShiftResolver.ResolveOrgIdAsync(_db, User);
            Shift = await ShiftResolver.ResolveForOrgAsync(_db, orgId);
            var night = Shift.Name.Contains("night", StringComparison.OrdinalIgnoreCase);

            var properties = await (await SupervisorScope.ApplyAsync(_db, User, _db.Properties.Where(s => s.OrganizationId == orgId)))
                .Where(s => onlyPropertyId == null || s.Id == onlyPropertyId).OrderBy(s => s.Name).ToListAsync();
            if (properties.Count == 0) return;
            var propertyIds = properties.Select(s => s.Id).ToList();
            var shiftByProp = new Dictionary<int, string>();
            foreach (var sp in properties)
            {
                try { shiftByProp[sp.Id] = (await ShiftResolver.ResolveForOrgAsync(_db, orgId, null, sp.Id)).Name; } catch { shiftByProp[sp.Id] = Shift.Name; }
            }
            var requiredNow = await GuardAllocationService.RequiredNowAsync(_db, properties, shiftByProp, KenyaTime.Today());

            // Include every org guard so rostered cross-site covers appear in expected/missing math.
            var guards = await _db.Users.Where(u => u.Role == "Guard" && u.OrganizationId == orgId).ToListAsync();
            var open = await _db.Attendance.Where(a => a.CheckOutTimestamp == null && a.Timestamp >= OnDuty.HardCutUtc() && (a.ExtendedUntilUtc ?? a.PlannedEndUtc ?? a.Timestamp.AddHours(OnDuty.FallbackShiftHours)) >= OnDuty.GraceCutUtc()).ToListAsync();
            var shiftStartUtc = DateTime.UtcNow.AddHours(-16);
            var covers = await _db.DigitalOB.Where(o => o.IncidentType == Category && propertyIds.Contains(o.PropertyId)
                && o.Timestamp >= shiftStartUtc && o.Shift == Shift.Name).OrderByDescending(o => o.Timestamp).ToListAsync();
            var coveringIds = covers.Select(c => c.GuardId.ToLower()).ToHashSet();

            GuardRow ToRow(User g)
            {
                var keys = EmergencyExitService.GuardKeys(g);
                return new GuardRow { User = g, Id = GuardIdentity.CanonicalId(g), Name = g.Username ?? g.Email ?? GuardIdentity.CanonicalId(g),
                    Open = open.Where(a => keys.Contains(a.GuardId.ToLower())).OrderByDescending(a => a.Timestamp).FirstOrDefault() };
            }
            var all = guards.Select(ToRow).ToList();
            // NAN-43: disabled / suspended guards are never cover candidates; off day, leave and resting are amber warnings.
            var nowEatCov = PatrolService.ToEat(DateTime.UtcNow);
            var avail = await GuardAvailability.ForAsync(_db, orgId, guards, nowEatCov, nowEatCov.AddHours(OnDuty.FallbackShiftHours));
            foreach (var r in all) if (avail.TryGetValue(r.User.Id, out var av) && !av.Blocked) r.Warning = av.Warning;

            foreach (var s in properties)
            {
                var myShift = shiftByProp.TryGetValue(s.Id, out var msn) ? msn : (Shift?.Name ?? (night ? "Night" : "Day"));
                var expected = await ShiftRoster.ExpectedGuardsAsync(_db, s, KenyaTime.Today(), myShift);
                var expectedIds = expected.Select(e => e.Id).ToHashSet();
                var mine = expectedIds.Count > 0
                    ? all.Where(g => expectedIds.Contains(g.User.Id)).ToList()
                    : all.Where(g => g.User.AssignedPropertyId == s.Id).ToList();
                var row = new PropertyRow { Property = s, Required = requiredNow.TryGetValue(s.Id, out var rqn) ? rqn : (night ? s.NightGuardsRequired : s.DayGuardsRequired) };
                // On site = anyone with an open check-in at this property (includes covers from this property).
                var onPropertyIds = open.Where(a => a.PropertyId == s.Id).Select(a => a.GuardId.ToLower()).ToHashSet();
                row.OnProperty = all.Where(g => g.Open?.PropertyId == s.Id).ToList();
                foreach (var gid in onPropertyIds.Where(id => row.OnProperty.All(r => !EmergencyExitService.GuardKeys(r.User).Contains(id))))
                    row.OnProperty.Add(new GuardRow { Id = gid, Name = gid, User = new User { Role = "Guard" } });
                row.NotOnProperty = mine.Where(g => g.Open?.PropertyId != s.Id).ToList();
                row.Candidates = mine.Where(g => g.Open == null && !coveringIds.Contains(g.Id.ToLower()) && !g.User.IsDisabled
                    && !(avail.TryGetValue(g.User.Id, out var avb) && avb.Blocked)).ToList();
                row.Covers = covers.Where(c => c.PropertyId == s.Id).ToList();
                Rows.Add(row);
            }
        }
    }
}