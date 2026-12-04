using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Security_firm_project.Data;
using Security_firm_project.Models;

namespace Security_firm_project.Services
{
    /// <summary>
    /// Staff close an open check-in when the guard forgot to sign out.
    /// Allowed only after that guard has submitted the shift handover for this check-in
    /// (a ShiftHandover whose OutgoingAttendanceId is this row and SubmittedAt is set).
    /// The time is now (server), and the row is marked closed by staff so it stays distinct from a guard check-out.
    /// </summary>
    public static class AttendanceSignOut
    {
        /// <summary>True when a handover for this check-in has been submitted by the outgoing guard.</summary>
        public static Task<bool> HasSubmittedHandoverAsync(Security_firm_projectContext db, int attendanceId) =>
            db.ShiftHandovers.AnyAsync(h => h.OutgoingAttendanceId == attendanceId && h.SubmittedAt != null);

        /// <summary>Attendance ids in <paramref name="attendanceIds"/> that already have a submitted outgoing handover.</summary>
        public static async Task<HashSet<int>> SubmittedOutgoingIdsAsync(Security_firm_projectContext db, IEnumerable<int> attendanceIds)
        {
            var ids = attendanceIds.Distinct().ToList();
            if (ids.Count == 0) return new HashSet<int>();
            var found = await db.ShiftHandovers.AsNoTracking()
                .Where(h => h.OutgoingAttendanceId != null && ids.Contains(h.OutgoingAttendanceId.Value) && h.SubmittedAt != null)
                .Select(h => h.OutgoingAttendanceId!.Value)
                .ToListAsync();
            return found.ToHashSet();
        }

        /// <summary>Attendance ids in <paramref name="attendanceIds"/> that are the incoming side of a handover not yet accepted or approved.</summary>
        public static async Task<HashSet<int>> UnacceptedIncomingIdsAsync(Security_firm_projectContext db, IEnumerable<int> attendanceIds)
        {
            var ids = attendanceIds.Distinct().ToList();
            if (ids.Count == 0) return new HashSet<int>();
            var found = await db.ShiftHandovers.AsNoTracking()
                .Where(h => h.IncomingAttendanceId != null && ids.Contains(h.IncomingAttendanceId.Value) && h.TakenOverAt == null && h.OverriddenAt == null
                    && (h.Status == ShiftHandoverService.Pending || h.Status == ShiftHandoverService.Submitted
                        || h.Status == ShiftHandoverService.AwaitingSupervisor || h.Status == ShiftHandoverService.HeldBySupervisor))
                .Select(h => h.IncomingAttendanceId!.Value)
                .ToListAsync();
            return found.ToHashSet();
        }

        /// <param name="reason">Required when the guard is the incoming guard on a handover that was never accepted: the handover is then marked Covered and the outgoing guard released.</param>
        public static async Task<(bool Ok, string Message)> CloseForgottenAsync(
            Security_firm_projectContext db, ILogger logger, Attendance att, string actor, string? reason = null)
        {
            if (att.CheckOutTimestamp != null)
            {
                return (false, $"{att.GuardId} already signed out at {ShiftHandoverService.Eat(att.CheckOutTimestamp)} EAT.");
            }

            // Incoming guard who never accepted the handover: staff sign-out needs a reason and covers the handover.
            var unaccepted = await db.ShiftHandovers.FirstOrDefaultAsync(h => h.IncomingAttendanceId == att.Id && h.TakenOverAt == null && h.OverriddenAt == null
                && (h.Status == ShiftHandoverService.Pending || h.Status == ShiftHandoverService.Submitted
                        || h.Status == ShiftHandoverService.AwaitingSupervisor || h.Status == ShiftHandoverService.HeldBySupervisor));
            reason = (reason ?? "").Trim();
            if (unaccepted != null)
            {
                if (reason.Length < 3)
                    return (false, $"{att.GuardId} is the incoming guard on a handover from {unaccepted.OutgoingGuardId} that was never accepted. Give a reason to sign them out; the handover will be marked Covered and {unaccepted.OutgoingGuardId} released.");
            }
            else if (!await HasSubmittedHandoverAsync(db, att.Id))
                return (false, $"{att.GuardId} must submit the shift handover before they can be signed out.");

            var now = DateTime.UtcNow;
            actor = EmergencyExitService.Trunc(string.IsNullOrWhiteSpace(actor) ? "staff" : actor.Trim(), 256);
            const string note = "Signed out by staff. The guard did not sign out.";

            var rows = await db.Attendance
                .Where(a => a.Id == att.Id && a.CheckOutTimestamp == null)
                .ExecuteUpdateAsync(s => s
                    .SetProperty(a => a.CheckOutTimestamp, now)
                    .SetProperty(a => a.ExtraMinutes, OnDuty.ExtraMinutesAt(att, now))
                    .SetProperty(a => a.CheckOutByAdmin, true)
                    .SetProperty(a => a.CheckOutClosedBy, actor)
                    .SetProperty(a => a.CheckOutNote, note));

            if (rows == 0)
                return (false, $"{att.GuardId} was signed out by someone else just now.");

            await ShiftHandoverService.OnGuardCheckedOutAsync(db, logger, att.Id, now);
            if (unaccepted != null)
            {
                unaccepted.Status = ShiftHandoverService.Covered;
                unaccepted.OverriddenBy = actor;
                unaccepted.OverriddenAt = now;
                unaccepted.OverrideReason = EmergencyExitService.Trunc(reason, 500);
                unaccepted.UpdatedAt = now;
                db.AuditLogs.Add(new AuditLog
                {
                    Actor = actor, Category = "Handover", Action = "Handover Covered (relief left)",
                    Detail = EmergencyExitService.Trunc($"Handover at {att.Property?.Name} ({unaccepted.ShiftName} shift, {unaccepted.ShiftDate:dd MMM}): incoming {att.GuardId} was signed out by {actor} without accepting; {unaccepted.OutgoingGuardId} released to check out. Reason: {unaccepted.OverrideReason}", 1000),
                    Status = "Warning", Timestamp = now, OrganizationId = unaccepted.OrganizationId > 0 ? unaccepted.OrganizationId : att.Property?.OrganizationId, PropertyId = unaccepted.PropertyId
                });
                await ShiftHandoverService.NotifyGuardAsync(db, unaccepted.OutgoingGuardUserId, unaccepted,
                    $"Your relief {att.GuardId} left without accepting; {actor} covered the handover at {att.Property?.Name}. You can check out now.",
                    $"/AttendancePages/CheckOut#handover-{unaccepted.Id}-released", urgent: true);
            }
            db.AuditLogs.Add(new AuditLog
            {
                Actor = actor,
                Category = "Attendance",
                Action = "Staff Signed Out Guard",
                Detail = $"Guard: {att.GuardId} | Property: {att.Property?.Name} | Check-in: {att.Timestamp:O} | Sign-out: {now:O}. Guard forgot to sign out.",
                Status = "Success",
                OrganizationId = att.Property?.OrganizationId,
                PropertyId = att.PropertyId,
                Timestamp = now
            });
            await db.SaveChangesAsync();

            var property = att.Property?.Name ?? "the property";
            return (true, $"Signed {att.GuardId} out at {property} at {ShiftHandoverService.Eat(now)} EAT. Marked as signed out by staff.");
        }
    }
}
