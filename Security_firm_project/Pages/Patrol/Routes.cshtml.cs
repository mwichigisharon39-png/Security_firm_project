using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;
using Security_firm_project.Data;
using Security_firm_project.Models;
using Security_firm_project.Services;

namespace Security_firm_project.Pages.Patrol
{
    /// <summary>Routes &amp; checkpoints per site (admin: any site in the org; supervisor: sites in their region/zone/site scope).</summary>
    [Authorize(Roles = "Admin,Supervisor,Office")]
[HasPermission(PermissionKeys.PatrolConfigure)]
    public class RoutesModel : PageModel
    {
        private readonly Security_firm_projectContext _db;
        public RoutesModel(Security_firm_projectContext db) { _db = db; }

        public PatrolFilter F { get; set; } = new();
        [BindProperty(SupportsGet = true, Name = "siteId")] public int? SelectedSiteId { get; set; }
        public Site? Site { get; set; }
        public List<PatrolCheckpoint> Checkpoints { get; set; } = new();
        public List<PatrolRoute> Routes { get; set; } = new();
        public Dictionary<int, (int Cp, int Routes)> Counts { get; set; } = new();
        [TempData] public string? Msg { get; set; }
        [TempData] public bool MsgOk { get; set; }

        public async Task<IActionResult> OnGetAsync()
        {
            await TryUpdateModelAsync(F, "");
            F.SiteId ??= SelectedSiteId;
            await F.LoadAsync(_db, User);
            if (SelectedSiteId.HasValue)
            {
                Site = F.Sites.FirstOrDefault(s => s.Id == SelectedSiteId);
                if (Site == null) return Forbid();
                Checkpoints = await _db.PatrolCheckpoints.AsNoTracking().Where(c => c.SiteId == Site.Id).OrderBy(c => c.SortOrder).ThenBy(c => c.Name).ToListAsync();
                Routes = await _db.PatrolRoutes.AsNoTracking().Include(r => r.Checkpoints).Where(r => r.SiteId == Site.Id).OrderBy(r => r.Name).ToListAsync();
            }
            else
            {
                var ids = F.Sites.Select(s => s.Id).ToList();
                var cps = await _db.PatrolCheckpoints.Where(c => ids.Contains(c.SiteId) && c.IsActive).GroupBy(c => c.SiteId).Select(g => new { g.Key, N = g.Count() }).ToListAsync();
                var rts = await _db.PatrolRoutes.Where(r => ids.Contains(r.SiteId) && r.IsActive).GroupBy(r => r.SiteId).Select(g => new { g.Key, N = g.Count() }).ToListAsync();
                foreach (var s in F.Sites)
                    Counts[s.Id] = (cps.FirstOrDefault(x => x.Key == s.Id)?.N ?? 0, rts.FirstOrDefault(x => x.Key == s.Id)?.N ?? 0);
            }
            return Page();
        }

        private async Task<Site?> SiteInScopeAsync(int siteId)
        {
            var site = await _db.Site.FirstOrDefaultAsync(s => s.Id == siteId);
            if (!_db.IsInCurrentTenant(site)) return null;
            return await SupervisorScope.CanSeeSiteAsync(_db, User, site!.Id) ? site : null;
        }

        private IActionResult Back(int siteId, string msg, bool ok = true, string anchor = "")
        {
            Msg = msg; MsgOk = ok;
            return Redirect($"/Patrol/Routes?siteId={siteId}{anchor}");
        }

        private string Actor => User.Identity?.Name ?? "staff";

        public async Task<IActionResult> OnPostSaveCheckpointAsync(int? id, int siteId, string? name, string? description, int sortOrder,
            string? latitude, string? longitude, int radiusMeters = 30, bool isActive = false)
        {
            var site = await SiteInScopeAsync(siteId);
            if (site == null) return Forbid();
            name = (name ?? "").Trim();
            if (name.Length == 0) return Back(siteId, "Checkpoint name is required.", false);
            double? lat = double.TryParse(latitude, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var la) ? la : null;
            double? lng = double.TryParse(longitude, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var lo) ? lo : null;
            if (lat.HasValue != lng.HasValue || (lat is double a && (a < -90 || a > 90)) || (lng is double b && (b < -180 || b > 180)))
                return Back(siteId, "Enter both latitude and longitude (or leave both empty).", false);

            PatrolCheckpoint cp;
            if (id.HasValue)
            {
                cp = await _db.PatrolCheckpoints.FirstOrDefaultAsync(c => c.Id == id && c.SiteId == siteId) ?? throw new InvalidOperationException();
            }
            else
            {
                cp = new PatrolCheckpoint { SiteId = site.Id, OrganizationId = site.OrganizationId ?? 0, Token = await PatrolService.UniqueTokenAsync(_db), IsActive = true };
                _db.PatrolCheckpoints.Add(cp);
            }
            cp.Name = EmergencyExitService.Trunc(name, 150);
            cp.Description = string.IsNullOrWhiteSpace(description) ? null : EmergencyExitService.Trunc(description.Trim(), 500);
            cp.SortOrder = sortOrder;
            cp.Latitude = lat; cp.Longitude = lng;
            cp.RadiusMeters = Math.Clamp(radiusMeters, 5, 1000);
            if (id.HasValue) cp.IsActive = isActive;
            await _db.SaveChangesAsync();
            EmergencyExitService.Audit(_db, Actor, id.HasValue ? "Patrol Checkpoint Updated" : "Patrol Checkpoint Added", $"{cp.Name} at {site.Name} (#{cp.Id}).");
            await _db.SaveChangesAsync();
            return Back(siteId, id.HasValue ? $"Checkpoint \"{cp.Name}\" saved." : $"Checkpoint \"{cp.Name}\" added. Print its QR code from the QR sheet.", true, "#checkpoints");
        }

        public async Task<IActionResult> OnPostDeleteCheckpointAsync(int id)
        {
            var cp = await _db.PatrolCheckpoints.FirstOrDefaultAsync(c => c.Id == id);
            if (cp == null || await SiteInScopeAsync(cp.SiteId) == null) return Forbid();
            if (await _db.PatrolScans.AnyAsync(s => s.PatrolCheckpointId == id))
            {
                cp.IsActive = false;
                await _db.SaveChangesAsync();
                return Back(cp.SiteId, $"\"{cp.Name}\" has patrol history, so it was switched off instead of deleted.", true, "#checkpoints");
            }
            _db.PatrolRouteCheckpoints.RemoveRange(_db.PatrolRouteCheckpoints.Where(l => l.PatrolCheckpointId == id));
            _db.PatrolCheckpoints.Remove(cp);
            EmergencyExitService.Audit(_db, Actor, "Patrol Checkpoint Deleted", $"{cp.Name} (#{cp.Id}).");
            await _db.SaveChangesAsync();
            return Back(cp.SiteId, $"Checkpoint \"{cp.Name}\" deleted.", true, "#checkpoints");
        }

        public async Task<IActionResult> OnPostNewCodeAsync(int id)
        {
            var cp = await _db.PatrolCheckpoints.FirstOrDefaultAsync(c => c.Id == id);
            if (cp == null || await SiteInScopeAsync(cp.SiteId) == null) return Forbid();
            cp.Token = await PatrolService.UniqueTokenAsync(_db);
            EmergencyExitService.Audit(_db, Actor, "Patrol QR Replaced", $"{cp.Name} (#{cp.Id}) got a new QR code.");
            await _db.SaveChangesAsync();
            return Back(cp.SiteId, $"New QR code for \"{cp.Name}\". Print and replace the old sticker; the old one no longer works.", true, "#checkpoints");
        }

        public async Task<IActionResult> OnPostSaveRouteAsync(int? id, int siteId, string? name, string? shift, string? frequencyMode,
            int? intervalHours, string? anchorTime, string? fixedTimes, int allowedMinutes = 30, bool isActive = false, int[]? cpIds = null)
        {
            var site = await SiteInScopeAsync(siteId);
            if (site == null) return Forbid();
            name = (name ?? "").Trim();
            if (name.Length == 0) return Back(siteId, "Route name is required.", false, "#routes");
            var mode = frequencyMode == "Fixed" ? "Fixed" : "Interval";
            var times = PatrolService.ParseTimes(fixedTimes);
            if (mode == "Fixed" && times.Count == 0) return Back(siteId, "Add at least one fixed time, e.g. 08:00, 12:00, 22:00.", false, "#routes");
            var validCps = await _db.PatrolCheckpoints.Where(c => c.SiteId == siteId).Select(c => c.Id).ToListAsync();
            var chosen = (cpIds ?? Array.Empty<int>()).Where(validCps.Contains).Distinct().ToList();
            if (chosen.Count == 0) return Back(siteId, "Tick at least one checkpoint for the route.", false, "#routes");

            PatrolRoute route;
            if (id.HasValue)
            {
                route = await _db.PatrolRoutes.Include(r => r.Checkpoints).FirstOrDefaultAsync(r => r.Id == id && r.SiteId == siteId) ?? throw new InvalidOperationException();
                route.IsActive = isActive;
            }
            else
            {
                route = new PatrolRoute { SiteId = site.Id, OrganizationId = site.OrganizationId ?? 0, IsActive = true };
                _db.PatrolRoutes.Add(route);
            }
            route.Name = EmergencyExitService.Trunc(name, 150);
            route.Shift = shift is "Day" or "Night" ? shift : "Any";
            route.FrequencyMode = mode;
            route.IntervalHours = Math.Clamp(intervalHours ?? 2, 1, 24);
            route.AnchorTime = TimeSpan.TryParse(anchorTime, out var at) && at < TimeSpan.FromDays(1) ? new TimeSpan(at.Hours, at.Minutes, 0) : TimeSpan.Zero;
            route.FixedTimes = times.Count == 0 ? null : string.Join(",", times.Select(t => t.ToString(@"hh\:mm")));
            route.AllowedMinutes = Math.Clamp(allowedMinutes, 5, 600);

            // Order: "order_{cpId}" inputs (falls back to checkpoint default order).
            var defaults = await _db.PatrolCheckpoints.Where(c => chosen.Contains(c.Id)).ToDictionaryAsync(c => c.Id, c => c.SortOrder);
            var ordered = chosen.Select(cid => (Id: cid, Ord: int.TryParse(Request.Form[$"order_{cid}"], out var o) ? o : defaults.GetValueOrDefault(cid)))
                .OrderBy(x => x.Ord).ThenBy(x => x.Id).ToList();
            _db.PatrolRouteCheckpoints.RemoveRange(route.Checkpoints);
            var i = 1;
            foreach (var x in ordered) route.Checkpoints.Add(new PatrolRouteCheckpoint { PatrolCheckpointId = x.Id, Order = i++ });
            await _db.SaveChangesAsync();
            EmergencyExitService.Audit(_db, Actor, id.HasValue ? "Patrol Route Updated" : "Patrol Route Added", $"{route.Name} at {site.Name} (#{route.Id}): {PatrolService.ScheduleLabel(route)}; {ordered.Count} checkpoint(s).");
            await _db.SaveChangesAsync();
            return Back(siteId, $"Route \"{route.Name}\" saved.", true, "#routes");
        }

        public async Task<IActionResult> OnPostDeleteRouteAsync(int id)
        {
            var route = await _db.PatrolRoutes.FirstOrDefaultAsync(r => r.Id == id);
            if (route == null || await SiteInScopeAsync(route.SiteId) == null) return Forbid();
            if (await _db.PatrolRounds.AnyAsync(r => r.PatrolRouteId == id && r.Status == PatrolService.InProgress))
                return Back(route.SiteId, "A patrol on this route is in progress. Close it first, or switch the route off.", false, "#routes");
            // History keeps the route name snapshot; only the link is cleared.
            await _db.PatrolRounds.Where(r => r.PatrolRouteId == id).ExecuteUpdateAsync(u => u.SetProperty(r => r.PatrolRouteId, (int?)null));
            _db.PatrolRouteCheckpoints.RemoveRange(_db.PatrolRouteCheckpoints.Where(l => l.PatrolRouteId == id));
            _db.PatrolRoutes.Remove(route);
            EmergencyExitService.Audit(_db, Actor, "Patrol Route Deleted", $"{route.Name} (#{route.Id}).");
            await _db.SaveChangesAsync();
            return Back(route.SiteId, $"Route \"{route.Name}\" deleted. Its patrol history is kept.", true, "#routes");
        }
    }
}
