using System.Text.Json;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;
using Security_firm_project.Controllers;
using Security_firm_project.Data;
using Security_firm_project.Models;
using Security_firm_project.Services;

namespace Security_firm_project.Pages.Supervisor
{
    /// <summary>
    /// Bulk inspection: one grid for every guard on a property. Saves one SupervisorVisit per present guard (GuardOnPost = guard,
    /// ChecklistJson = per-item Pass/Fail + optional note) tied together by a "[batch:GUID]" marker in Remarks. No schema change.
    /// Absent guards get no visit row; they are listed in each batch row's Remarks and in the audit row.
    /// </summary>
    [Authorize(Roles = "Supervisor,Admin")]
    public class BulkInspectionModel : PageModel
    {
        public const string BatchPrefix = "[batch:";
        private readonly Security_firm_projectContext _db;
        public BulkInspectionModel(Security_firm_projectContext db) => _db = db;

        public List<Property> Properties { get; set; } = new();
        public Property? Selected { get; set; }
        public List<PropertyInspectionItem> Items { get; set; } = new();
        public List<GuardRow> Guards { get; set; } = new();
        public List<string> ShiftNames { get; set; } = new();
        public string? Shift { get; set; }
        [TempData] public string? StatusMessage { get; set; }
        [TempData] public bool IsSuccess { get; set; }

        public sealed class GuardRow { public string Id { get; set; } = ""; public string Label { get; set; } = ""; public string? Shift { get; set; } }

        /// <summary>Batch id inside a visit's Remarks, or null for a normal visit.</summary>
        public static string? BatchOf(string? remarks)
        {
            if (string.IsNullOrEmpty(remarks)) return null;
            var i = remarks.IndexOf(BatchPrefix, StringComparison.Ordinal);
            if (i < 0) return null;
            var j = remarks.IndexOf(']', i);
            return j < 0 ? null : remarks.Substring(i + BatchPrefix.Length, j - i - BatchPrefix.Length);
        }

        /// <summary>Remarks without the "[batch:...]" marker, for display.</summary>
        public static string CleanRemarks(string? remarks) =>
            System.Text.RegularExpressions.Regex.Replace(remarks ?? "", @"\s*\[batch:[0-9a-fA-F]+\]", "").Trim();

        public async Task<IActionResult> OnGetAsync(int? propertyId, string? shift)
        {
            await LoadAsync(propertyId, shift);
            return Page();
        }

        public async Task<IActionResult> OnPostAsync(int propertyId, string? shift, string? remarks)
        {
            var scope = await SupervisorPortal.LoadAsync(_db, User);
            if (!scope.PropertyIds.Contains(propertyId)) return Forbid();
            var property = scope.Properties.First(p => p.Id == propertyId);
            var items = await ItemsForAsync(property);
            if (items.Count == 0) { StatusMessage = "This property has no checklist items. Add items first or use the single inspection form."; IsSuccess = false; return RedirectToPage(new { propertyId, shift }); }

            var guards = await GuardsAsync(property, shift);
            var byId = guards.ToDictionary(g => g.User.Id);
            int.TryParse(Request.Form["count"], out var count);
            var present = new List<(GuardCtx G, List<PropertyPortalController.ChecklistAnswer> A)>();
            var absent = new List<string>();
            for (var i = 0; i < count && i < 500; i++)
            {
                if (!int.TryParse(Request.Form[$"u_{i}"], out var uid) || !byId.TryGetValue(uid, out var g)) continue;
                if (Request.Form[$"absent_{i}"] == "1")
                {
                    var why = Request.Form[$"why_{i}"].ToString().Trim();
                    absent.Add(g.Label + (why.Length > 0 ? $" ({EmergencyExitService.Trunc(why, 60)})" : ""));
                    continue;
                }
                var answers = new List<PropertyPortalController.ChecklistAnswer>();
                foreach (var it in items)
                {
                    var res = Request.Form[$"r_{i}_{it.Id}"].ToString() == "Fail" ? "Fail" : "Pass";
                    var note = Request.Form[$"n_{i}_{it.Id}"].ToString().Trim();
                    answers.Add(new PropertyPortalController.ChecklistAnswer
                    {
                        ItemId = it.Id, Item = it.Name, Result = res,
                        Note = res == "Fail" && note.Length > 0 ? EmergencyExitService.Trunc(note, 300) : null
                    });
                }
                present.Add((g, answers));
            }
            if (present.Count + absent.Count == 0) { StatusMessage = "No guards to inspect."; IsSuccess = false; return RedirectToPage(new { propertyId, shift }); }

            var batch = Guid.NewGuid().ToString("N");
            var now = DateTime.UtcNow;
            var actor = EmergencyExitService.Trunc(User.Identity?.Name ?? "supervisor", 256);
            var extra = (remarks ?? "").Trim();
            var head = $"Bulk inspection: {present.Count} inspected, {absent.Count} absent. {BatchPrefix}{batch}]";
            if (absent.Count > 0) head += " Absent: " + string.Join(", ", absent) + ".";
            if (extra.Length > 0) head += " " + extra;
            head = EmergencyExitService.Trunc(head, 2000);

            var failedGuards = 0;
            foreach (var (g, answers) in present)
            {
                var fails = answers.Where(a => a.Result == "Fail").ToList();
                _db.Supervisorvisits.Add(new SupervisorVisit
                {
                    SupervisorId = actor, PropertyId = propertyId, VisitTime = now,
                    GuardsOnDuty = present.Count, Remarks = head,
                    IsPropertySatisfactory = fails.Count == 0,
                    ChecklistJson = JsonSerializer.Serialize(answers),
                    GuardOnPost = EmergencyExitService.Trunc(g.CanonicalId, 120),
                    InspectorRole = "Supervisor"
                });
                if (fails.Count > 0)
                {
                    failedGuards++;
                    GuardNotifications.Add(_db, g.User, "InspectionException",
                        $"Inspection at {property.Name}: {string.Join(", ", fails.Select(f => f.Item))} flagged.", null);
                }
            }
            _db.AuditLogs.Add(new AuditLog
            {
                Actor = actor, Category = "Supervision", Action = "Bulk Property Inspection Recorded",
                Detail = EmergencyExitService.Trunc($"Bulk inspection at {property.Name}, batch {batch}: {present.Count} inspected, {failedGuards} with exceptions, {absent.Count} absent.", 1000),
                Status = failedGuards == 0 ? "Success" : "Warning", Timestamp = now
            });
            await _db.SaveChangesAsync(); // one SaveChanges = one DB transaction for all rows
            StatusMessage = $"Bulk inspection recorded: {present.Count} guard(s) inspected, {failedGuards} with exceptions, {absent.Count} absent.";
            IsSuccess = true;
            return RedirectToPage("Inspections", new { propertyId });
        }

        private sealed class GuardCtx
        {
            public User User { get; init; } = null!;
            public string CanonicalId => GuardIdentity.CanonicalId(User);
            public string Label => SupervisorPortal.GuardLabel(User);
            public string? Shift { get; set; }
        }

        private async Task LoadAsync(int? propertyId, string? shift)
        {
            var scope = await SupervisorPortal.LoadAsync(_db, User);
            Properties = scope.Properties;
            if (scope.PropertyIds.Count == 0) return;
            Selected = propertyId is int pid && scope.PropertyIds.Contains(pid)
                ? scope.Properties.FirstOrDefault(p => p.Id == pid) : scope.Properties.FirstOrDefault();
            if (Selected == null) return;
            Items = await ItemsForAsync(Selected);
            var today = PatrolService.ToEat(DateTime.UtcNow).Date;
            ShiftNames = await _db.ShiftAssignments.AsNoTracking()
                .Where(a => a.PropertyId == Selected.Id && a.Date == today).Select(a => a.ShiftName).Distinct().OrderBy(n => n).ToListAsync();
            Shift = !string.IsNullOrWhiteSpace(shift) && ShiftNames.Contains(shift) ? shift : null;
            Guards = (await GuardsAsync(Selected, Shift)).OrderBy(g => g.Label)
                .Select(g => new GuardRow { Id = g.User.Id.ToString(), Label = g.Label, Shift = g.Shift }).ToList();
        }

        /// <summary>Guards for the grid: same sources as the single form (open attendance + assigned to the property). With a shift, only guards rostered on it today.</summary>
        private async Task<List<GuardCtx>> GuardsAsync(Property property, string? shift)
        {
            var list = new Dictionary<int, GuardCtx>();
            var open = await _db.Attendance.AsNoTracking()
                .Where(a => a.PropertyId == property.Id && a.CheckOutTimestamp == null && a.Timestamp >= OnDuty.HardCutUtc() && (a.ExtendedUntilUtc ?? a.PlannedEndUtc ?? a.Timestamp.AddHours(OnDuty.FallbackShiftHours)) >= OnDuty.GraceCutUtc()).Select(a => a.GuardId).Distinct().ToListAsync();
            foreach (var id in open)
            {
                if (string.IsNullOrWhiteSpace(id)) continue;
                var u = await GuardIdentity.FindGuardAsync(_db, id.Trim());
                if (u != null) list.TryAdd(u.Id, new GuardCtx { User = u });
            }
            foreach (var u in await _db.Users.Where(u => u.Role == "Guard" && u.AssignedPropertyId == property.Id).ToListAsync())
                list.TryAdd(u.Id, new GuardCtx { User = u });

            var today = PatrolService.ToEat(DateTime.UtcNow).Date;
            var roster = await _db.ShiftAssignments.AsNoTracking()
                .Where(a => a.PropertyId == property.Id && a.Date == today).ToListAsync();
            foreach (var a in roster)
            {
                if (list.TryGetValue(a.GuardUserId, out var g)) g.Shift = a.ShiftName;
                else if (!string.IsNullOrWhiteSpace(shift) && a.ShiftName == shift)
                {
                    var u = await _db.Users.FirstOrDefaultAsync(x => x.Id == a.GuardUserId && x.Role == "Guard");
                    if (u != null) list[u.Id] = new GuardCtx { User = u, Shift = a.ShiftName };
                }
            }
            var all = list.Values.ToList();
            return string.IsNullOrWhiteSpace(shift) ? all : all.Where(g => g.Shift == shift).ToList();
        }

        private Task<List<PropertyInspectionItem>> ItemsForAsync(Property property) =>
            _db.PropertyInspectionItems.AsNoTracking()
                .Where(i => i.PropertyId == property.Id && i.OrganizationId == property.OrganizationId && i.IsActive)
                .OrderBy(i => i.SortOrder).ThenBy(i => i.Name).ToListAsync();
    }
}
