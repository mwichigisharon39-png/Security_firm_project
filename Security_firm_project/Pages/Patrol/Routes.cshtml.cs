using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;
using Security_firm_project.Data;
using Security_firm_project.Models;
using Security_firm_project.Services;

namespace Security_firm_project.Pages.Patrol
{
    /// <summary>Routes &amp; checkpoints per property (admin: any property in the org; supervisor: properties in their region/zone/property scope).</summary>
    [Authorize(Roles = "Admin,Supervisor,Office")]
[HasPermission(PermissionKeys.PatrolConfigure)]
    public class RoutesModel : PageModel
    {
        private readonly Security_firm_projectContext _db;
        public RoutesModel(Security_firm_projectContext db) { _db = db; }

        public PatrolFilter F { get; set; } = new();
        [BindProperty(SupportsGet = true, Name = "propertyId")] public int? SelectedPropertyId { get; set; }
        public Property? Property { get; set; }
        public List<PatrolCheckpoint> Checkpoints { get; set; } = new();
        public List<PatrolRoute> Routes { get; set; } = new();
        public Dictionary<int, (int Cp, int Routes)> Counts { get; set; } = new();
        /// <summary>Guards tied to the selected property (the only ones a route can be allocated to).</summary>
        public List<User> TiedGuards { get; set; } = new();
        public Dictionary<int, List<int>> RouteGuardIds { get; set; } = new();
        public Dictionary<int, SecurityPost> CheckpointPosts { get; set; } = new();
        public Dictionary<int, List<PatrolPostLinks.RouteChip>> CheckpointRoutes { get; set; } = new();
        [TempData] public string? Msg { get; set; }
        [TempData] public bool MsgOk { get; set; }

        public async Task<IActionResult> OnGetAsync()
        {
            await TryUpdateModelAsync(F, "");
            F.PropertyId ??= SelectedPropertyId;
            await F.LoadAsync(_db, User);
            if (SelectedPropertyId.HasValue)
            {
                Property = F.Properties.FirstOrDefault(s => s.Id == SelectedPropertyId);
                if (Property == null) return Forbid();
                Checkpoints = await _db.PatrolCheckpoints.AsNoTracking().Where(c => c.PropertyId == Property.Id).OrderBy(c => c.SortOrder).ThenBy(c => c.Name).ToListAsync();
                Routes = await _db.PatrolRoutes.AsNoTracking().Include(r => r.Checkpoints).Where(r => r.PropertyId == Property.Id).OrderBy(r => r.Name).ToListAsync();
                TiedGuards = await PatrolAllocation.TiedGuardsAsync(_db, Property.OrganizationId, Property.Id);
                RouteGuardIds = await PatrolAllocation.RouteGuardMapAsync(_db, Routes);
                CheckpointPosts = await PatrolPostLinks.PostsByCheckpointAsync(_db, Checkpoints.Select(c => c.Id));
                CheckpointRoutes = await PatrolPostLinks.RouteChipsAsync(_db, Checkpoints.Select(c => c.Id));
            }
            else
            {
                var ids = F.Properties.Select(s => s.Id).ToList();
                var cps = await _db.PatrolCheckpoints.Where(c => ids.Contains(c.PropertyId) && c.IsActive).GroupBy(c => c.PropertyId).Select(g => new { g.Key, N = g.Count() }).ToListAsync();
                var rts = await _db.PatrolRoutes.Where(r => ids.Contains(r.PropertyId) && r.IsActive).GroupBy(r => r.PropertyId).Select(g => new { g.Key, N = g.Count() }).ToListAsync();
                foreach (var s in F.Properties)
                    Counts[s.Id] = (cps.FirstOrDefault(x => x.Key == s.Id)?.N ?? 0, rts.FirstOrDefault(x => x.Key == s.Id)?.N ?? 0);
            }
            return Page();
        }

        private async Task<Property?> PropertyInScopeAsync(int propertyId)
        {
            var property = await _db.Properties.FirstOrDefaultAsync(s => s.Id == propertyId);
            if (!_db.IsInCurrentTenant(property)) return null;
            return await SupervisorScope.CanSeePropertyAsync(_db, User, property!.Id) ? property : null;
        }

        private IActionResult Back(int propertyId, string msg, bool ok = true, string anchor = "")
        {
            Msg = msg; MsgOk = ok;
            return Redirect($"/Patrol/Routes?propertyId={propertyId}{anchor}");
        }

        private string Actor => User.Identity?.Name ?? "staff";

        public async Task<IActionResult> OnPostSaveCheckpointAsync(int? id, int propertyId, string? name, string? description, int sortOrder,
            string? latitude, string? longitude, int radiusMeters = 30, bool isActive = false,
            int[]? routeIds = null)
        {
            var property = await PropertyInScopeAsync(propertyId);
            if (property == null) return Forbid();
            name = (name ?? "").Trim();
            if (name.Length == 0) return Back(propertyId, "Checkpoint name is required.", false);
            // Only a posted company-admin map form may change the position. Name and QR saves leave it as it is.
            var canMap = User.IsInRole("Admin") && Request.HasFormContentType && Request.Form.ContainsKey("latitude");
            double? lat = double.TryParse(latitude, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var la) ? la : null;
            double? lng = double.TryParse(longitude, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var lo) ? lo : null;
            if (canMap && (lat.HasValue != lng.HasValue || (lat is double a && (a < -90 || a > 90)) || (lng is double b && (b < -180 || b > 180))))
                return Back(propertyId, "Enter both latitude and longitude (or leave both empty).", false);

            PatrolCheckpoint cp;
            if (id.HasValue)
            {
                cp = await _db.PatrolCheckpoints.FirstOrDefaultAsync(c => c.Id == id && c.PropertyId == propertyId) ?? throw new InvalidOperationException();
            }
            else
            {
                cp = new PatrolCheckpoint { PropertyId = property.Id, OrganizationId = property.OrganizationId, Token = await PatrolService.UniqueTokenAsync(_db), IsActive = true };
                _db.PatrolCheckpoints.Add(cp);
            }
            cp.Name = EmergencyExitService.Trunc(name, 150);
            cp.Description = string.IsNullOrWhiteSpace(description) ? null : EmergencyExitService.Trunc(description.Trim(), 500);
            cp.SortOrder = sortOrder;
            if (canMap)
            {
                cp.Latitude = lat; cp.Longitude = lng;
                cp.RadiusMeters = Math.Clamp(radiusMeters, 5, 1000);
            }
            if (id.HasValue) cp.IsActive = isActive;
            await _db.SaveChangesAsync();
            var addedTo = await PatrolPostLinks.AddToRoutesAsync(_db, cp, routeIds);
            EmergencyExitService.Audit(_db, Actor, id.HasValue ? "Patrol Checkpoint Updated" : "Patrol Checkpoint Added", $"{cp.Name} at {property.Name} (#{cp.Id}){(addedTo > 0 ? $"; added to {addedTo} route(s)" : "")}.");
            await _db.SaveChangesAsync();
            return Back(propertyId, id.HasValue ? $"Checkpoint \"{cp.Name}\" saved." : $"Checkpoint \"{cp.Name}\" added. Print its QR code from the QR sheet.", true, "#checkpoints");
        }

        public async Task<IActionResult> OnPostDeleteCheckpointAsync(int id)
        {
            var cp = await _db.PatrolCheckpoints.FirstOrDefaultAsync(c => c.Id == id);
            if (cp == null || await PropertyInScopeAsync(cp.PropertyId) == null) return Forbid();
            if (cp.HasGps && !User.IsInRole("Admin"))
                return Back(cp.PropertyId, "Only a company admin can remove a mapped checkpoint.", false, "#checkpoints");
            if (await _db.PatrolScans.AnyAsync(s => s.PatrolCheckpointId == id))
            {
                cp.IsActive = false;
                await _db.SaveChangesAsync();
                return Back(cp.PropertyId, $"\"{cp.Name}\" has patrol history, so it was switched off instead of deleted.", true, "#checkpoints");
            }
            await PatrolPostLinks.DeletedAsync(_db, cp); // clears the legacy "located at" link (the post itself is left alone)
            _db.PatrolRouteCheckpoints.RemoveRange(_db.PatrolRouteCheckpoints.Where(l => l.PatrolCheckpointId == id));
            _db.PatrolCheckpoints.Remove(cp);
            EmergencyExitService.Audit(_db, Actor, "Patrol Checkpoint Deleted", $"{cp.Name} (#{cp.Id}).");
            await _db.SaveChangesAsync();
            return Back(cp.PropertyId, $"Checkpoint \"{cp.Name}\" deleted.", true, "#checkpoints");
        }

        public async Task<IActionResult> OnPostNewCodeAsync(int id)
        {
            var cp = await _db.PatrolCheckpoints.FirstOrDefaultAsync(c => c.Id == id);
            if (cp == null || await PropertyInScopeAsync(cp.PropertyId) == null) return Forbid();
            cp.Token = await PatrolService.UniqueTokenAsync(_db);
            EmergencyExitService.Audit(_db, Actor, "Patrol QR Replaced", $"{cp.Name} (#{cp.Id}) got a new QR code.");
            await _db.SaveChangesAsync();
            return Back(cp.PropertyId, $"New QR code for \"{cp.Name}\". Print and replace the old sticker; the old one no longer works.", true, "#checkpoints");
        }

        public async Task<IActionResult> OnPostSaveRouteAsync(int? id, int propertyId, string? name, string? shift, string? frequencyMode,
            int? intervalHours, string? anchorTime, string? fixedTimes, int allowedMinutes = 30, bool isActive = false, int[]? cpIds = null, bool guardForm = false, int[]? guardIds = null)
        {
            var property = await PropertyInScopeAsync(propertyId);
            if (property == null) return Forbid();
            name = (name ?? "").Trim();
            if (name.Length == 0) return Back(propertyId, "Route name is required.", false, "#routes");
            var mode = frequencyMode == "Fixed" ? "Fixed" : "Interval";
            var times = PatrolService.ParseTimes(fixedTimes);
            if (mode == "Fixed" && times.Count == 0) return Back(propertyId, "Add at least one fixed time, e.g. 08:00, 12:00, 22:00.", false, "#routes");
            var validCps = await _db.PatrolCheckpoints.Where(c => c.PropertyId == propertyId).Select(c => c.Id).ToListAsync();
            var chosen = (cpIds ?? Array.Empty<int>()).Where(validCps.Contains).Distinct().ToList();
            if (chosen.Count == 0) return Back(propertyId, "Tick at least one checkpoint for the route.", false, "#routes");

            PatrolRoute route;
            if (id.HasValue)
            {
                route = await _db.PatrolRoutes.Include(r => r.Checkpoints).FirstOrDefaultAsync(r => r.Id == id && r.PropertyId == propertyId) ?? throw new InvalidOperationException();
                route.IsActive = isActive;
            }
            else
            {
                route = new PatrolRoute { PropertyId = property.Id, OrganizationId = property.OrganizationId, IsActive = true };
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
            var oldLinks = route.Checkpoints.ToList();
            _db.PatrolRouteCheckpoints.RemoveRange(oldLinks);
            route.Checkpoints.Clear();
            if (oldLinks.Count > 0) await _db.SaveChangesAsync();
            var i = 1;
            foreach (var x in ordered) route.Checkpoints.Add(new PatrolRouteCheckpoint { PatrolCheckpointId = x.Id, Order = i++ });
            await _db.SaveChangesAsync();
            // Guards on the route (admin or a supervisor covering the property): several allowed, tied guards only; none = any guard on duty.
            var alloc = guardForm ? await PatrolAllocation.SetRouteGuardsAsync(_db, route, property, guardIds, Actor) : null;
            EmergencyExitService.Audit(_db, Actor, id.HasValue ? "Patrol Route Updated" : "Patrol Route Added", $"{route.Name} at {property.Name} (#{route.Id}): {PatrolService.ScheduleLabel(route)}; {ordered.Count} checkpoint(s)" + (alloc != null ? $"; guards: {alloc.Added} added, {alloc.Removed} removed." : "."));
            await _db.SaveChangesAsync();
            return Back(propertyId, $"Route \"{route.Name}\" saved." + (alloc is { Rejected: > 0 } ? $" {alloc.Rejected} guard(s) skipped: only guards tied to {property.Name} can be allocated." : ""), true, "#routes");
        }

        public async Task<IActionResult> OnPostDeleteRouteAsync(int id)
        {
            var route = await _db.PatrolRoutes.FirstOrDefaultAsync(r => r.Id == id);
            if (route == null || await PropertyInScopeAsync(route.PropertyId) == null) return Forbid();
            if (await _db.PatrolRounds.AnyAsync(r => r.PatrolRouteId == id && r.Status == PatrolService.InProgress))
                return Back(route.PropertyId, "A patrol on this route is in progress. Close it first, or switch the route off.", false, "#routes");
            // History keeps the route name snapshot; only the link is cleared.
            await _db.PatrolRounds.Where(r => r.PatrolRouteId == id).ExecuteUpdateAsync(u => u.SetProperty(r => r.PatrolRouteId, (int?)null));
            _db.PatrolRouteCheckpoints.RemoveRange(_db.PatrolRouteCheckpoints.Where(l => l.PatrolRouteId == id));
            _db.PatrolRoutes.Remove(route);
            EmergencyExitService.Audit(_db, Actor, "Patrol Route Deleted", $"{route.Name} (#{route.Id}).");
            await _db.SaveChangesAsync();
            return Back(route.PropertyId, $"Route \"{route.Name}\" deleted. Its patrol history is kept.", true, "#routes");
        }
    }
}
