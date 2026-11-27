using Microsoft.EntityFrameworkCore;
using Security_firm_project.Data;
using Security_firm_project.Models;

namespace Security_firm_project.Services
{
    /// <summary>
    /// Properties a guard may check in at or log an OB entry for: their allocated property, plus cover
    /// (roster today/yesterday, emergency relief, supervisor-held handover substitute).
    /// </summary>
    public static class GuardDutyScope
    {
        public static async Task<HashSet<int>> AllowedPropertyIdsAsync(Security_firm_projectContext db, User guard)
        {
            var ids = new HashSet<int>();
            if (guard.AssignedPropertyId is int home) ids.Add(home);
            var today = KenyaTime.Today();
            var roster = await db.ShiftAssignments.IgnoreQueryFilters().AsNoTracking()
                .Where(a => a.GuardUserId == guard.Id && a.Date >= today.AddDays(-1) && a.Date <= today.AddDays(7))
                .Select(a => a.PropertyId).ToListAsync();
            foreach (var id in roster) ids.Add(id);
            var since = DateTime.UtcNow.AddHours(-36);
            var relief = await db.EmergencyExitRequests.IgnoreQueryFilters().AsNoTracking()
                .Where(r => r.Status == "Approved" && r.ReliefCheckedInAt == null && r.ReliefGuardUserId == guard.Id && r.PropertyId != null)
                .Select(r => r.PropertyId!.Value).ToListAsync();
            foreach (var id in relief) ids.Add(id);
            var handovers = await db.ShiftHandovers.IgnoreQueryFilters().AsNoTracking()
                .Where(h => h.SubstituteGuardUserId == guard.Id && h.IncomingAttendanceId == null && h.TakenOverAt == null
                    && h.OverriddenAt == null && h.ShiftEndUtc >= since
                    && (h.Status == ShiftHandoverService.AwaitingSupervisor || h.Status == ShiftHandoverService.HeldBySupervisor))
                .Select(h => h.PropertyId).ToListAsync();
            foreach (var id in handovers) ids.Add(id);
            return ids;
        }

        public static async Task<bool> MayUsePropertyAsync(Security_firm_projectContext db, User guard, int propertyId) =>
            (await AllowedPropertyIdsAsync(db, guard)).Contains(propertyId);
    }
}
