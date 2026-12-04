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
    /// Record a property inspection as a SupervisorVisit. When the property has PropertyInspectionItems,
    /// answers are stored on ChecklistJson the same way the property portal does.
    /// </summary>
    [Authorize(Roles = "Supervisor,Admin")]
    public class InspectionsModel : PageModel
    {
        private readonly Security_firm_projectContext _db;
        public InspectionsModel(Security_firm_projectContext db) => _db = db;

        public List<Property> Properties { get; set; } = new();
        public Property? Selected { get; set; }
        public List<PropertyInspectionItem> Items { get; set; } = new();
        public List<string> GuardsOnPost { get; set; } = new();
        public List<SupervisorVisit> Recent { get; set; } = new();
        public int OpenCount { get; set; }
        [TempData] public string? StatusMessage { get; set; }
        [TempData] public bool IsSuccess { get; set; }

        public async Task OnGetAsync(int? propertyId) => await LoadAsync(propertyId);

        public async Task<IActionResult> OnPostAsync(int propertyId, int guardsOnDuty, string? remarks, bool isPropertySatisfactory, string? guardOnPost)
        {
            var scope = await SupervisorPortal.LoadAsync(_db, User);
            if (!scope.PropertyIds.Contains(propertyId)) return Forbid();
            var property = scope.Properties.First(p => p.Id == propertyId);
            var items = await ItemsForAsync(property);
            remarks = (remarks ?? "").Trim();
            string? checklist = null;
            if (items.Count > 0)
            {
                var answers = new List<PropertyPortalController.ChecklistAnswer>();
                foreach (var i in items)
                {
                    var result = Request.Form[$"result_{i.Id}"].ToString();
                    if (result is not ("Pass" or "Fail" or "NA"))
                    {
                        StatusMessage = $"Answer every check (\"{i.Name}\" is missing)."; IsSuccess = false;
                        return RedirectToPage(new { propertyId });
                    }
                    var note = Request.Form[$"note_{i.Id}"].ToString().Trim();
                    answers.Add(new PropertyPortalController.ChecklistAnswer
                    {
                        ItemId = i.Id, Item = i.Name, Result = result,
                        Note = note.Length == 0 ? null : EmergencyExitService.Trunc(note, 300)
                    });
                }
                isPropertySatisfactory = answers.All(a => a.Result != "Fail");
                checklist = JsonSerializer.Serialize(answers);
                if (remarks.Length == 0) remarks = "No remarks.";
            }
            else if (remarks.Length == 0)
            {
                StatusMessage = "Remarks are required."; IsSuccess = false;
                return RedirectToPage(new { propertyId });
            }

            var allowed = await GuardIdsAsync(propertyId);
            guardOnPost = string.IsNullOrWhiteSpace(guardOnPost) ? null : guardOnPost.Trim();
            if (guardOnPost != null && !allowed.Contains(guardOnPost))
            {
                StatusMessage = "Choose the guard on post from the list."; IsSuccess = false;
                return RedirectToPage(new { propertyId });
            }

            var visit = new SupervisorVisit
            {
                SupervisorId = EmergencyExitService.Trunc(User.Identity?.Name ?? "supervisor", 256),
                PropertyId = propertyId,
                VisitTime = DateTime.UtcNow,
                GuardsOnDuty = guardsOnDuty < 0 ? 0 : guardsOnDuty,
                Remarks = EmergencyExitService.Trunc(remarks, 2000),
                IsPropertySatisfactory = isPropertySatisfactory,
                ChecklistJson = checklist,
                GuardOnPost = guardOnPost == null ? null : EmergencyExitService.Trunc(guardOnPost, 120),
                InspectorRole = "Supervisor"
            };
            _db.Supervisorvisits.Add(visit);
            _db.AuditLogs.Add(new AuditLog
            {
                Actor = visit.SupervisorId, Category = "Supervision", Action = "Property Inspection Recorded",
                Detail = $"Inspection at {property.Name}.", Status = visit.IsPropertySatisfactory ? "Success" : "Warning",
                OrganizationId = property.OrganizationId > 0 ? property.OrganizationId : null, PropertyId = property.Id, // NAN-25
                Timestamp = DateTime.UtcNow
            });
            await _db.SaveChangesAsync();
            StatusMessage = "Inspection recorded."; IsSuccess = true;
            return RedirectToPage(new { propertyId });
        }

        public static string Summary(SupervisorVisit v)
        {
            var answers = PropertyPortalController.ParseChecklist(v.ChecklistJson);
            if (answers.Count == 0) return v.IsPropertySatisfactory ? "Satisfactory" : "Not satisfactory";
            var scored = answers.Count(a => a.Result != "NA");
            var passed = answers.Count(a => a.Result == "Pass");
            return $"{passed}/{scored} passed" + (v.IsPropertySatisfactory ? "" : " · not satisfactory");
        }

        private async Task LoadAsync(int? propertyId)
        {
            var scope = await SupervisorPortal.LoadAsync(_db, User);
            Properties = scope.Properties;
            if (scope.PropertyIds.Count == 0) return;
            Selected = propertyId is int pid && scope.PropertyIds.Contains(pid)
                ? scope.Properties.FirstOrDefault(p => p.Id == pid)
                : scope.Properties.FirstOrDefault(p => p.Id == scope.SelectedPropertyId) ?? scope.Properties.FirstOrDefault();   // NAN-26: default = "Viewing" choice
            if (Selected != null)
            {
                Items = await ItemsForAsync(Selected);
                GuardsOnPost = (await GuardIdsAsync(Selected.Id)).OrderBy(g => g).ToList();
                OpenCount = GuardsOnPost.Count;
            }
            Recent = await _db.Supervisorvisits.AsNoTracking().Include(v => v.Property)
                .Where(v => v.PropertyId != null && scope.PropertyIds.Contains(v.PropertyId.Value))
                .OrderByDescending(v => v.VisitTime).Take(30).ToListAsync();
        }

        private Task<List<PropertyInspectionItem>> ItemsForAsync(Property property) =>
            _db.PropertyInspectionItems.AsNoTracking()
                .Where(i => i.PropertyId == property.Id && i.OrganizationId == property.OrganizationId && i.IsActive)
                .OrderBy(i => i.SortOrder).ThenBy(i => i.Name).ToListAsync();

        private async Task<HashSet<string>> GuardIdsAsync(int propertyId)
        {
            var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var open = await _db.Attendance.AsNoTracking()
                .Where(a => a.PropertyId == propertyId && a.CheckOutTimestamp == null && a.Timestamp >= OnDuty.HardCutUtc() && (a.ExtendedUntilUtc ?? a.PlannedEndUtc ?? a.Timestamp.AddHours(OnDuty.FallbackShiftHours)) >= OnDuty.GraceCutUtc())
                .Select(a => a.GuardId).ToListAsync();
            foreach (var id in open) if (!string.IsNullOrWhiteSpace(id)) set.Add(id.Trim());
            var assigned = await _db.Users.AsNoTracking()
                .Where(u => u.Role == "Guard" && u.AssignedPropertyId == propertyId).ToListAsync();
            foreach (var g in assigned)
                foreach (var k in SupervisorPortal.KeysOf(g)) set.Add(k);
            return set;
        }
    }
}
