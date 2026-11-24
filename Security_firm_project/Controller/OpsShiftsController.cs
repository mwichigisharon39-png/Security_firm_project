using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.EntityFrameworkCore;
using Security_firm_project.Data;
using Security_firm_project.Models;
using Security_firm_project.Services;
using ShiftBatchRow = Security_firm_project.Controllers.AdminController.ShiftBatchRow;

namespace Security_firm_project.Controllers
{
    public class OpsShiftsVm
    {
        public ShiftSchedule Schedule { get; set; } = new();
        public bool ScheduleSaved { get; set; }
        public List<Holiday> Holidays { get; set; } = new();
        public List<ShiftDefinition> DayShifts { get; set; } = new();
        public DayOfWeek SelectedDay { get; set; } = DayOfWeek.Monday;
        public ShiftResolver.CurrentShift Now { get; set; } = default!;
        /// <summary>Every property with the shifts it defined for itself (empty = it uses the company default shifts).</summary>
        public List<OpsPropertyShiftRow> PropertyRows { get; set; } = new();
        /// <summary>Definition id -> number of today/future roster assignments that use it.</summary>
        public Dictionary<int, int> InUse { get; set; } = new();

        public List<ShiftDefinition> ShiftsFor(DayOfWeek d) =>
            DayShifts.Where(s => s.DayOfWeek == d).OrderBy(s => s.DisplayOrder).ThenBy(s => s.StartTime).ToList();
    }

    public class OpsPropertyShiftRow
    {
        public Property Property { get; set; } = null!;
        public List<ShiftDefinition> Shifts { get; set; } = new();
    }

    public class OpsPropertyShiftsVm
    {
        public Property Property { get; set; } = null!;
        public List<ShiftDefinition> Shifts { get; set; } = new();
        public List<ShiftResolver.ShiftSlotOption> DefaultSlots { get; set; } = new();
        public Dictionary<int, int> InUse { get; set; } = new();
    }

    /// <summary>
    /// Ops portal shift management: default shift clock (ShiftSchedule, incl. holiday hours), per-weekday
    /// shift definitions (create, edit, copy, clear, delete) and public holidays with their own shifts.
    /// Same rules, messages and audit entries as staff /Admin/Shifts (batch validation is the staff
    /// AdminController.ValidateShiftBatch). Ops additionally blocks deleting, clearing, overwriting or
    /// renaming a definition that today's or future roster assignments use. Org-scoped throughout.
    /// </summary>
    [Authorize(Roles = "OpsAdmin,PropertyAdmin")]
    [Route("Ops")]
    public class OpsShiftsController : Controller
    {
        private readonly Security_firm_projectContext _db;
        public OpsShiftsController(Security_firm_projectContext db) { _db = db; }

        private int OrgId => OpsAccess.OrgId(User);
        private string Actor => OpsAccess.Actor(User);

        public override void OnActionExecuting(ActionExecutingContext context)
        {
            if (!OpsAccess.IsOpsAdmin(User))
            {
                context.Result = Redirect("/Ops/Properties");
                return;
            }
            ViewBag.OpsOrgName = OpsAccess.OrgName(User);
            ViewBag.OpsUserName = Actor;
            ViewBag.OpsRole = "Operations Admin";
            ViewBag.OpsNav = "shifts";
            base.OnActionExecuting(context);
        }

        private Task Audit(string action, string detail, string status = "Success") =>
            OpsSupport.LogAuditAsync(_db, Actor, "Shifts", action, detail, status);

        private IActionResult Back(DayOfWeek? day = null, string? anchor = null) =>
            Redirect("/Ops/Shifts" + (day.HasValue ? "?day=" + day.Value : "") + (anchor != null ? "#" + anchor : ""));

        private static string Hm(TimeSpan t) => t.ToString(@"hh\:mm");

        private static string RowErrors(IEnumerable<ShiftBatchRow> rows) =>
            string.Join(" ", rows.Select((r, i) => r.Error == null ? null : $"Row {i + 1}: {r.Error}").Where(x => x != null));

        // ---- in-use check -----------------------------------------------------------------

        /// <summary>
        /// Counts today's and future roster assignments (ShiftAssignments) that use each definition:
        /// same shift name, on the definition's weekday (weekday shifts) or on the holiday's date (holiday shifts).
        /// </summary>
        private async Task<Dictionary<int, int>> UsageAsync(int orgId, IEnumerable<ShiftDefinition> defs)
        {
            var list = defs.ToList();
            var result = list.ToDictionary(d => d.Id, _ => 0);
            if (list.Count == 0) return result;
            var today = KenyaTime.Today();
            var names = list.Select(d => d.ShiftName).Distinct().ToList();
            var future = await _db.ShiftAssignments.AsNoTracking()
                .Where(a => a.OrganizationId == orgId && a.Date >= today && names.Contains(a.ShiftName))
                .Select(a => new { a.Date, a.ShiftName }).ToListAsync();
            if (future.Count == 0) return result;
            var holidayIds = list.Where(d => d.HolidayId != null).Select(d => d.HolidayId!.Value).Distinct().ToList();
            var holidayDates = await _db.Holidays.AsNoTracking().Where(h => holidayIds.Contains(h.Id) && h.OrganizationId == orgId)
                .ToDictionaryAsync(h => h.Id, h => h.Date.Date);
            foreach (var d in list)
            {
                result[d.Id] = future.Count(a => string.Equals(a.ShiftName, d.ShiftName, StringComparison.OrdinalIgnoreCase)
                    && (d.HolidayId != null
                        ? holidayDates.TryGetValue(d.HolidayId.Value, out var hd) && a.Date.Date == hd
                        : d.DayOfWeek != null && a.Date.DayOfWeek == d.DayOfWeek));
            }
            return result;
        }

        private async Task<string?> BlockIfInUseAsync(int orgId, IEnumerable<ShiftDefinition> defs, string verb)
        {
            var usage = await UsageAsync(orgId, defs);
            var busy = defs.Where(d => usage.TryGetValue(d.Id, out var n) && n > 0).ToList();
            if (busy.Count == 0) return null;
            return $"Can't {verb}: " + string.Join(", ", busy.Select(d => $"'{d.ShiftName}' is used by {usage[d.Id]} roster assignment(s) from today on"))
                + ". Move or remove those assignments on the Roster first.";
        }

        // ---- page -------------------------------------------------------------------------

        [HttpGet("Shifts")]
        public async Task<IActionResult> Index(string? day)
        {
            var orgId = OrgId;
            var saved = orgId > 0 ? await _db.ShiftSchedules.AsNoTracking().FirstOrDefaultAsync(s => s.OrganizationId == orgId) : null;
            var holidays = orgId > 0
                ? await _db.Holidays.AsNoTracking().Include(h => h.Shifts).Where(h => h.OrganizationId == orgId).OrderBy(h => h.Date).ToListAsync()
                : new List<Holiday>();
            var dayShifts = orgId > 0
                ? await _db.ShiftDefinitions.AsNoTracking().Where(s => s.OrganizationId == orgId && s.DayOfWeek != null && s.HolidayId == null)
                    .OrderBy(s => s.DayOfWeek).ThenBy(s => s.DisplayOrder).ThenBy(s => s.StartTime).ToListAsync()
                : new List<ShiftDefinition>();
            var selected = !string.IsNullOrWhiteSpace(day) && Enum.TryParse<DayOfWeek>(day, true, out var pd) ? pd : KenyaTime.Today().DayOfWeek;
            var vm = new OpsShiftsVm
            {
                Schedule = saved ?? new ShiftSchedule(),
                ScheduleSaved = saved != null,
                Holidays = holidays,
                DayShifts = dayShifts,
                SelectedDay = selected,
                Now = await ShiftResolver.ResolveForOrgAsync(_db, orgId),
                PropertyRows = await PropertyRowsAsync(orgId),
                InUse = await UsageAsync(orgId, dayShifts.Concat(holidays.SelectMany(h => h.Shifts)))
            };
            return View(vm);
        }

        // ---- per-property shifts (ops can view every property's shifts and edit a specific property's own shifts) ----------

        private async Task<List<OpsPropertyShiftRow>> PropertyRowsAsync(int orgId)
        {
            if (orgId <= 0) return new();
            var props = await _db.Properties.AsNoTracking().Where(p => p.OrganizationId == orgId).OrderBy(p => p.Name).ToListAsync();
            var own = await _db.ShiftDefinitions.AsNoTracking()
                .Where(d => d.OrganizationId == orgId && d.PropertyId != null && d.HolidayId == null && d.DayOfWeek == null)
                .OrderBy(d => d.DisplayOrder).ThenBy(d => d.StartTime).ToListAsync();
            return props.Select(p => new OpsPropertyShiftRow { Property = p, Shifts = own.Where(d => d.PropertyId == p.Id).ToList() }).ToList();
        }

        private async Task<Property?> PropertyAsync(int propertyId)
        {
            var p = await _db.Properties.FirstOrDefaultAsync(x => x.Id == propertyId && x.OrganizationId == OrgId);
            return _db.IsInCurrentTenant(p) ? p : null;
        }

        private IActionResult BackProperty(int propertyId) => Redirect("/Ops/Shifts/Property/" + propertyId);

        private static bool TryHm(string? raw, out TimeSpan t)
        {
            t = default;
            if (!TimeSpan.TryParseExact((raw ?? "").Trim(), new[] { @"hh\:mm", @"h\:mm", @"hh\:mm\:ss" }, System.Globalization.CultureInfo.InvariantCulture, out var v)) return false;
            if (v < TimeSpan.Zero || v >= TimeSpan.FromDays(1)) return false;
            t = new TimeSpan(v.Hours, v.Minutes, 0);
            return true;
        }

        /// <summary>Roster assignments from today on that use this property's shift name (blocks rename / delete).</summary>
        private async Task<Dictionary<int, int>> PropertyUsageAsync(int propertyId, IEnumerable<ShiftDefinition> defs)
        {
            var today = KenyaTime.Today();
            var rows = await _db.ShiftAssignments.AsNoTracking().Where(a => a.PropertyId == propertyId && a.Date >= today).Select(a => a.ShiftName).ToListAsync();
            return defs.ToDictionary(d => d.Id, d => rows.Count(n => string.Equals(n, d.ShiftName, StringComparison.OrdinalIgnoreCase)));
        }

        [HttpGet("Shifts/Property/{propertyId:int}")]
        public async Task<IActionResult> PropertyShifts(int propertyId)
        {
            var p = await PropertyAsync(propertyId);
            if (p == null) { TempData["Error"] = "Property not found."; return Back(); }
            var shifts = await ShiftResolver.PropertyShiftsAsync(_db, OrgId, p.Id);
            var slots = await ShiftRoster.SlotsForDateAsync(_db, OrgId, KenyaTime.Today());
            return View("Property", new OpsPropertyShiftsVm
            {
                Property = p,
                Shifts = shifts,
                DefaultSlots = slots.Select(x => new ShiftResolver.ShiftSlotOption(x.Name, x.Start, x.End)).ToList(),
                InUse = await PropertyUsageAsync(p.Id, shifts)
            });
        }

        [HttpPost("Shifts/Property/{propertyId:int}/Save")]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> SavePropertyShift(int propertyId, int? id, string? shiftName, string? startTime, string? endTime, int displayOrder = 0)
        {
            var p = await PropertyAsync(propertyId);
            if (p == null) { TempData["Error"] = "Property not found."; return Back(); }
            var name = (shiftName ?? "").Trim();
            if (name.Length == 0 || name.Length > 60) { TempData["Error"] = "Shift name is required (up to 60 characters)."; return BackProperty(p.Id); }
            if (!TryHm(startTime, out var start) || !TryHm(endTime, out var end)) { TempData["Error"] = "Enter start and end times as HH:mm, e.g. 07:00."; return BackProperty(p.Id); }
            if (start == end) { TempData["Error"] = "Start and end time cannot be the same."; return BackProperty(p.Id); }
            var mine = await _db.ShiftDefinitions.Where(s => s.OrganizationId == OrgId && s.PropertyId == p.Id && s.HolidayId == null && s.DayOfWeek == null).ToListAsync();
            if (mine.Any(s => s.Id != id && string.Equals(s.ShiftName, name, StringComparison.OrdinalIgnoreCase))) { TempData["Error"] = $"{p.Name} already has a shift named '{name}'."; return BackProperty(p.Id); }
            ShiftDefinition? shift; string? oldName = null;
            if (id.HasValue)
            {
                shift = mine.FirstOrDefault(s => s.Id == id);
                if (shift == null) { TempData["Error"] = "Shift not found for this property."; return BackProperty(p.Id); }
                oldName = shift.ShiftName;
                if (!string.Equals(oldName, name, StringComparison.OrdinalIgnoreCase))
                {
                    var used = (await PropertyUsageAsync(p.Id, new[] { shift })).GetValueOrDefault(shift.Id);
                    if (used > 0) { TempData["Error"] = $"Can't rename '{oldName}': {used} roster assignment(s) from today on use it. Move or remove them on the Roster first."; return BackProperty(p.Id); }
                }
            }
            else
            {
                if (mine.Count >= 6) { TempData["Error"] = "A property can have up to 6 shifts."; return BackProperty(p.Id); }
                shift = new ShiftDefinition { OrganizationId = OrgId, PropertyId = p.Id, DayOfWeek = null, HolidayId = null, CreatedAt = DateTime.UtcNow };
                _db.ShiftDefinitions.Add(shift);
            }
            shift.ShiftName = name; shift.StartTime = start; shift.EndTime = end; shift.DisplayOrder = Math.Clamp(displayOrder, 0, 99);
            await _db.SaveChangesAsync();
            await Audit(id.HasValue ? "Property Shift Updated" : "Property Shift Added", $"{p.Name}: {name} {Hm(start)}-{Hm(end)}" + (oldName != null && oldName != name ? $" (was {oldName})" : ""));
            TempData["Success"] = $"Shift '{name}' saved for {p.Name}. It replaces the company default shifts there.";
            return BackProperty(p.Id);
        }

        [HttpPost("Shifts/Property/{propertyId:int}/{id:int}/Delete")]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> DeletePropertyShift(int propertyId, int id)
        {
            var p = await PropertyAsync(propertyId);
            if (p == null) { TempData["Error"] = "Property not found."; return Back(); }
            var shift = await _db.ShiftDefinitions.FirstOrDefaultAsync(s => s.Id == id && s.OrganizationId == OrgId && s.PropertyId == p.Id);
            if (shift == null) { TempData["Error"] = "Shift not found for this property."; return BackProperty(p.Id); }
            var used = (await PropertyUsageAsync(p.Id, new[] { shift })).GetValueOrDefault(shift.Id);
            if (used > 0) { TempData["Error"] = $"Can't delete '{shift.ShiftName}': {used} roster assignment(s) from today on use it. Move or remove them on the Roster first."; return BackProperty(p.Id); }
            var routes = await _db.PatrolRoutes.Where(r => r.PropertyId == p.Id && r.ShiftDefinitionId == id).Select(r => r.Name).ToListAsync();
            if (routes.Count > 0) { TempData["Error"] = $"'{shift.ShiftName}' is used by patrol route(s) {string.Join(", ", routes)}. Change their schedule first."; return BackProperty(p.Id); }
            _db.ShiftDefinitions.Remove(shift);
            await _db.SaveChangesAsync();
            await Audit("Property Shift Deleted", $"{p.Name}: {shift.ShiftName}");
            var left = await _db.ShiftDefinitions.CountAsync(s => s.OrganizationId == OrgId && s.PropertyId == p.Id);
            TempData["Success"] = $"Shift '{shift.ShiftName}' removed from {p.Name}." + (left == 0 ? " It now uses the company default shifts." : "");
            return BackProperty(p.Id);
        }

        // ---- default shift clock -----------------------------------------------------------

        [HttpPost("Shifts/Hours")]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> SaveHours(string? dayStart, string? dayEnd, string? nightStart, string? nightEnd,
            bool useHolidayTimes, string? holidayDayStart, string? holidayDayEnd, string? holidayNightStart, string? holidayNightEnd)
        {
            var orgId = OrgId;
            if (orgId <= 0) { TempData["Error"] = "Your account has no company attached, so shift hours can't be saved."; return Back(); }

            var times = new[] { dayStart, dayEnd, nightStart, nightEnd };
            if (useHolidayTimes) times = times.Concat(new[] { holidayDayStart, holidayDayEnd, holidayNightStart, holidayNightEnd }).ToArray();
            if (!times.All(t => TimeSpan.TryParse(t, out _)))
            { TempData["Error"] = "Every shift time needs a value, e.g. 07:00."; return Back(anchor: "hours"); }
            if (TimeSpan.Parse(dayStart!) == TimeSpan.Parse(dayEnd!) || TimeSpan.Parse(nightStart!) == TimeSpan.Parse(nightEnd!))
            { TempData["Error"] = "A shift's start and end can't be the same time - that would make it last 24 hours."; return Back(anchor: "hours"); }
            if (useHolidayTimes && (TimeSpan.Parse(holidayDayStart!) == TimeSpan.Parse(holidayDayEnd!) || TimeSpan.Parse(holidayNightStart!) == TimeSpan.Parse(holidayNightEnd!)))
            { TempData["Error"] = "A holiday shift's start and end can't be the same time."; return Back(anchor: "hours"); }

            var schedule = await _db.ShiftSchedules.FirstOrDefaultAsync(s => s.OrganizationId == orgId);
            if (schedule == null) { schedule = new ShiftSchedule { OrganizationId = orgId }; _db.ShiftSchedules.Add(schedule); }
            schedule.DayStart = TimeSpan.Parse(dayStart!);
            schedule.DayEnd = TimeSpan.Parse(dayEnd!);
            schedule.NightStart = TimeSpan.Parse(nightStart!);
            schedule.NightEnd = TimeSpan.Parse(nightEnd!);
            schedule.UseHolidayTimes = useHolidayTimes;
            if (useHolidayTimes)
            {
                schedule.HolidayDayStart = TimeSpan.Parse(holidayDayStart!);
                schedule.HolidayDayEnd = TimeSpan.Parse(holidayDayEnd!);
                schedule.HolidayNightStart = TimeSpan.Parse(holidayNightStart!);
                schedule.HolidayNightEnd = TimeSpan.Parse(holidayNightEnd!);
            }
            schedule.UpdatedAt = DateTime.UtcNow;
            schedule.UpdatedBy = EmergencyExitService.Trunc(Actor, 120);
            await _db.SaveChangesAsync();
            await Audit("Shift Hours Updated",
                $"Day {Hm(schedule.DayStart)}-{Hm(schedule.DayEnd)}, night {Hm(schedule.NightStart)}-{Hm(schedule.NightEnd)}" +
                (schedule.UseHolidayTimes ? ", holiday hours on" : ", holiday hours off (ordinary times apply)"));
            TempData["Success"] = "Shift hours saved. Guard check-in now pre-picks the shift from this clock.";
            return Back(anchor: "hours");
        }

        // ---- weekday shift definitions -------------------------------------------------------

        [HttpPost("Shifts/Day/Add")]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> AddDayShifts(DayOfWeek dayOfWeek, List<ShiftBatchRow>? rows)
        {
            rows ??= new();
            var orgId = OrgId;
            if (orgId <= 0) { TempData["Error"] = "Your account has no company attached."; return Back(dayOfWeek); }
            var existing = await _db.ShiftDefinitions.Where(s => s.OrganizationId == orgId && s.DayOfWeek == dayOfWeek && s.HolidayId == null)
                .Select(s => s.ShiftName).ToListAsync();
            var valid = AdminController.ValidateShiftBatch(rows, existing);
            if (valid == null) { TempData["Error"] = "Nothing was saved. " + RowErrors(rows); return Back(dayOfWeek); }
            if (valid.Count == 0) { TempData["Error"] = "Fill in at least one shift row (blank rows are ignored)."; return Back(dayOfWeek); }
            var order = existing.Count;
            foreach (var (name, start, end) in valid)
                _db.ShiftDefinitions.Add(new ShiftDefinition
                {
                    OrganizationId = orgId, DayOfWeek = dayOfWeek, ShiftName = name, StartTime = start, EndTime = end,
                    DisplayOrder = order++, CreatedAt = DateTime.UtcNow
                });
            await _db.SaveChangesAsync();
            await Audit("Day Shifts Added", $"{dayOfWeek}: {valid.Count} shift(s): {AdminController.DescribeShifts(valid)}");
            TempData["Success"] = $"Saved {valid.Count} shift(s) for {dayOfWeek}.";
            return Back(dayOfWeek);
        }

        /// <summary>Edit one weekday or holiday shift definition (name and times).</summary>
        [HttpPost("Shifts/Definitions/{id:int}/Edit")]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> EditDefinition(int id, string? shiftName, string? startTime, string? endTime)
        {
            var orgId = OrgId;
            var shift = await _db.ShiftDefinitions.Include(s => s.Holiday).FirstOrDefaultAsync(s => s.Id == id && s.OrganizationId == orgId);
            if (shift == null) return NotFound();
            DayOfWeek? back = shift.DayOfWeek;
            var anchor = shift.HolidayId != null ? "holidays" : null;
            if (string.IsNullOrWhiteSpace(shiftName)) { TempData["Error"] = "Shift name is required (e.g. Morning, Afternoon, Night)."; return Back(back, anchor); }
            var clean = shiftName.Trim();
            if (clean.Length > 60) { TempData["Error"] = "Shift name must be at most 60 characters."; return Back(back, anchor); }
            if (!TimeSpan.TryParse(startTime, out var start) || !TimeSpan.TryParse(endTime, out var end) || start < TimeSpan.Zero || start >= TimeSpan.FromDays(1) || end < TimeSpan.Zero || end >= TimeSpan.FromDays(1))
            { TempData["Error"] = "Valid start and end times are required (e.g. 06:00, 14:00)."; return Back(back, anchor); }
            if (start == end) { TempData["Error"] = "A shift's start and end can't be the same time."; return Back(back, anchor); }

            var dup = await _db.ShiftDefinitions.AnyAsync(s => s.OrganizationId == orgId && s.Id != id && s.ShiftName == clean
                && s.DayOfWeek == shift.DayOfWeek && s.HolidayId == shift.HolidayId);
            if (dup) { TempData["Error"] = $"A shift named '{clean}' already exists here."; return Back(back, anchor); }

            if (!string.Equals(clean, shift.ShiftName, StringComparison.OrdinalIgnoreCase))
            {
                var block = await BlockIfInUseAsync(orgId, new[] { shift }, "rename this shift");
                if (block != null) { TempData["Error"] = block; return Back(back, anchor); }
            }
            var scope = shift.HolidayId != null ? (shift.Holiday?.Name ?? "Holiday") : shift.DayOfWeek?.ToString();
            shift.ShiftName = clean;
            shift.StartTime = start;
            shift.EndTime = end;
            await _db.SaveChangesAsync();
            await Audit(shift.HolidayId != null ? "Holiday Shift Updated" : "Day Shift Updated", $"{scope}: {clean} ({Hm(start)} - {Hm(end)})");
            TempData["Success"] = $"Updated {clean} shift for {scope}.";
            return Back(back, anchor);
        }

        [HttpPost("Shifts/Definitions/{id:int}/Delete")]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> DeleteDefinition(int id)
        {
            var orgId = OrgId;
            var shift = await _db.ShiftDefinitions.FirstOrDefaultAsync(s => s.Id == id && s.OrganizationId == orgId);
            if (shift == null) return NotFound();
            DayOfWeek? back = shift.DayOfWeek;
            var anchor = shift.HolidayId != null ? "holidays" : null;
            var block = await BlockIfInUseAsync(orgId, new[] { shift }, "delete this shift");
            if (block != null) { TempData["Error"] = block; return Back(back, anchor); }
            var name = shift.ShiftName;
            _db.ShiftDefinitions.Remove(shift);
            await _db.SaveChangesAsync();
            await Audit("Shift Removed", $"Removed shift '{name}'", "Warning");
            TempData["Success"] = $"Removed shift '{name}'.";
            return Back(back, anchor);
        }

        [HttpPost("Shifts/Day/Clear")]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> ClearDay(DayOfWeek dayOfWeek)
        {
            var orgId = OrgId;
            if (orgId <= 0) return Back();
            var shifts = await _db.ShiftDefinitions.Where(s => s.OrganizationId == orgId && s.DayOfWeek == dayOfWeek && s.HolidayId == null).ToListAsync();
            if (shifts.Count == 0) { TempData["Error"] = $"{dayOfWeek} already uses the default shift hours."; return Back(dayOfWeek); }
            var block = await BlockIfInUseAsync(orgId, shifts, $"reset {dayOfWeek}");
            if (block != null) { TempData["Error"] = block; return Back(dayOfWeek); }
            _db.ShiftDefinitions.RemoveRange(shifts);
            await _db.SaveChangesAsync();
            await Audit("Day Shifts Cleared", $"Reset {dayOfWeek} to default schedule", "Warning");
            TempData["Success"] = $"Reset {dayOfWeek} to use default shift hours.";
            return Back(dayOfWeek);
        }

        [HttpPost("Shifts/Day/Copy")]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> CopyDay(DayOfWeek sourceDay, string? target)
        {
            var orgId = OrgId;
            if (orgId <= 0) return Back();
            var source = await _db.ShiftDefinitions.Where(s => s.OrganizationId == orgId && s.DayOfWeek == sourceDay && s.HolidayId == null)
                .OrderBy(s => s.DisplayOrder).ThenBy(s => s.StartTime).ToListAsync();
            if (source.Count == 0) { TempData["Error"] = $"{sourceDay} has no custom shifts configured to copy."; return Back(sourceDay); }

            List<DayOfWeek> targets;
            if (string.Equals(target, "all", StringComparison.OrdinalIgnoreCase)) targets = Enum.GetValues<DayOfWeek>().Where(d => d != sourceDay).ToList();
            else if (Enum.TryParse<DayOfWeek>(target, true, out var td) && td != sourceDay) targets = new() { td };
            else { TempData["Error"] = "Invalid target day for copying."; return Back(sourceDay); }

            var sourceNames = new HashSet<string>(source.Select(s => s.ShiftName), StringComparer.OrdinalIgnoreCase);
            var replaced = await _db.ShiftDefinitions.Where(s => s.OrganizationId == orgId && s.HolidayId == null && s.DayOfWeek != null && targets.Contains(s.DayOfWeek.Value)).ToListAsync();
            // Shifts that will disappear from a target day (names not in the source) must not be in use.
            var block = await BlockIfInUseAsync(orgId, replaced.Where(r => !sourceNames.Contains(r.ShiftName)), "copy over those days");
            if (block != null) { TempData["Error"] = block; return Back(sourceDay); }

            _db.ShiftDefinitions.RemoveRange(replaced);
            foreach (var d in targets)
                foreach (var s in source)
                    _db.ShiftDefinitions.Add(new ShiftDefinition
                    {
                        OrganizationId = orgId, DayOfWeek = d, ShiftName = s.ShiftName, StartTime = s.StartTime, EndTime = s.EndTime,
                        DisplayOrder = s.DisplayOrder, CreatedAt = DateTime.UtcNow
                    });
            await _db.SaveChangesAsync();
            var label = targets.Count > 1 ? "all days" : targets[0].ToString();
            await Audit("Shifts Copied", $"Copied {source.Count} shifts from {sourceDay} to {label}");
            TempData["Success"] = $"Copied shifts from {sourceDay} to {(targets.Count > 1 ? "all other days of the week" : label)}.";
            return Back(sourceDay);
        }

        // ---- holidays -------------------------------------------------------------------------

        [HttpPost("Shifts/Holidays/Add")]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> AddHoliday(string? date, string? name)
        {
            var orgId = OrgId;
            if (orgId <= 0 || string.IsNullOrWhiteSpace(name) || !DateTime.TryParse(date, out var picked))
            { TempData["Error"] = "Pick a date and name the holiday first."; return Back(anchor: "holidays"); }
            var clean = name.Trim();
            if (clean.Length > 100) { TempData["Error"] = "Holiday name must be at most 100 characters."; return Back(anchor: "holidays"); }
            var day = picked.Date;
            if (await _db.Holidays.AnyAsync(h => h.OrganizationId == orgId && h.Date == day))
            { TempData["Error"] = $"{day:dd MMM yyyy} is already on the holiday list."; return Back(anchor: "holidays"); }
            _db.Holidays.Add(new Holiday { OrganizationId = orgId, Date = day, Name = clean, CreatedAt = DateTime.UtcNow });
            await _db.SaveChangesAsync();
            await Audit("Holiday Added", $"{clean} on {day:dd MMM yyyy}");
            TempData["Success"] = $"Added {clean} ({day:dd MMM yyyy}).";
            return Back(anchor: "holidays");
        }

        [HttpPost("Shifts/Holidays/{id:int}/Delete")]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> DeleteHoliday(int id)
        {
            var orgId = OrgId;
            var holiday = await _db.Holidays.Include(h => h.Shifts).FirstOrDefaultAsync(h => h.Id == id && h.OrganizationId == orgId);
            if (holiday == null) return NotFound();
            var block = await BlockIfInUseAsync(orgId, holiday.Shifts, $"remove {holiday.Name}");
            if (block != null) { TempData["Error"] = block; return Back(anchor: "holidays"); }
            _db.ShiftDefinitions.RemoveRange(holiday.Shifts);
            _db.Holidays.Remove(holiday);
            await _db.SaveChangesAsync();
            await Audit("Holiday Removed", $"{holiday.Name} on {holiday.Date:dd MMM yyyy}", "Warning");
            TempData["Success"] = $"Removed {holiday.Name} ({holiday.Date:dd MMM yyyy}).";
            return Back(anchor: "holidays");
        }

        [HttpPost("Shifts/Holidays/{id:int}/Shifts/Add")]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> AddHolidayShifts(int id, List<ShiftBatchRow>? rows)
        {
            rows ??= new();
            var orgId = OrgId;
            var holiday = await _db.Holidays.Include(h => h.Shifts).FirstOrDefaultAsync(h => h.Id == id && h.OrganizationId == orgId);
            if (holiday == null) return NotFound();
            var valid = AdminController.ValidateShiftBatch(rows, holiday.Shifts.Select(s => s.ShiftName));
            if (valid == null) { TempData["Error"] = $"Nothing was saved for {holiday.Name}. " + RowErrors(rows); return Back(anchor: "holidays"); }
            if (valid.Count == 0) { TempData["Error"] = "Fill in at least one shift row (blank rows are ignored)."; return Back(anchor: "holidays"); }
            var order = holiday.Shifts.Count;
            foreach (var (name, start, end) in valid)
                _db.ShiftDefinitions.Add(new ShiftDefinition
                {
                    OrganizationId = orgId, HolidayId = id, ShiftName = name, StartTime = start, EndTime = end,
                    DisplayOrder = order++, CreatedAt = DateTime.UtcNow
                });
            await _db.SaveChangesAsync();
            await Audit("Holiday Shifts Added", $"{holiday.Name} ({holiday.Date:dd MMM yyyy}): {valid.Count} shift(s): {AdminController.DescribeShifts(valid)}");
            TempData["Success"] = $"Saved {valid.Count} shift(s) for {holiday.Name} ({holiday.Date:dd MMM yyyy}).";
            return Back(anchor: "holidays");
        }

        [HttpPost("Shifts/Holidays/{id:int}/Shifts/Clear")]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> ClearHolidayShifts(int id)
        {
            var orgId = OrgId;
            var holiday = await _db.Holidays.Include(h => h.Shifts).FirstOrDefaultAsync(h => h.Id == id && h.OrganizationId == orgId);
            if (holiday == null) return NotFound();
            if (holiday.Shifts.Count == 0) return Back(anchor: "holidays");
            var block = await BlockIfInUseAsync(orgId, holiday.Shifts, $"reset {holiday.Name}");
            if (block != null) { TempData["Error"] = block; return Back(anchor: "holidays"); }
            _db.ShiftDefinitions.RemoveRange(holiday.Shifts);
            await _db.SaveChangesAsync();
            await Audit("Holiday Shifts Reset", $"Reset custom shifts for {holiday.Name}", "Warning");
            TempData["Success"] = $"Reset {holiday.Name} to use general holiday hours.";
            return Back(anchor: "holidays");
        }
    }
}
