using System.Linq.Expressions;
using Security_firm_project.Models;

namespace Security_firm_project.Services
{
    /// <summary>
    /// NAN-43: the ONE rule for "is this open check-in still on duty?", used by every page, picker and monitor.
    /// An open check-in is on duty until 12 hours past its end (the approved extension, else the planned shift end, else
    /// check-in + 12h for old rows), and never past 36 hours from check-in. So an unextended 12h shift stays on duty for
    /// up to 24h (unapproved extra time, alerted by the handover monitor) and only an approved extension reaches 36h.
    /// </summary>
    public static class OnDuty
    {
        /// <summary>System limit for any shift, extensions included.</summary>
        public const int HardCapHours = 36;
        /// <summary>Assumed shift length when a check-in has no planned end (rows from before NAN-43).</summary>
        public const int FallbackShiftHours = 12;
        /// <summary>How long past its (extended) end an open check-in still counts as on duty.</summary>
        public const int GraceHours = 12;
        /// <summary>Extra time below this is not reported as "not approved".</summary>
        public const int UnapprovedThresholdMinutes = 15;

        public static DateTime HardCutUtc(DateTime? nowUtc = null) => (nowUtc ?? DateTime.UtcNow).AddHours(-HardCapHours);
        public static DateTime GraceCutUtc(DateTime? nowUtc = null) => (nowUtc ?? DateTime.UtcNow).AddHours(-GraceHours);

        /// <summary>SQL-translatable: open check-ins on duty now.</summary>
        public static Expression<Func<Attendance, bool>> Open(DateTime? nowUtc = null)
        {
            var hard = HardCutUtc(nowUtc);
            var grace = GraceCutUtc(nowUtc);
            return a => a.CheckOutTimestamp == null && a.Timestamp >= hard
                && (a.ExtendedUntilUtc ?? a.PlannedEndUtc ?? a.Timestamp.AddHours(FallbackShiftHours)) >= grace;
        }

        /// <summary>SQL-translatable: on duty at a past instant (checked in before it, still in or checked out after it, and inside the rule then).</summary>
        public static Expression<Func<Attendance, bool>> OnDutyAt(DateTime atUtc)
        {
            var hard = atUtc.AddHours(-HardCapHours);
            var grace = atUtc.AddHours(-GraceHours);
            return a => a.Timestamp <= atUtc && a.Timestamp >= hard
                && (a.CheckOutTimestamp > atUtc
                    || (a.CheckOutTimestamp == null && (a.ExtendedUntilUtc ?? a.PlannedEndUtc ?? a.Timestamp.AddHours(FallbackShiftHours)) >= grace));
        }

        /// <summary>In-memory version of <see cref="Open"/>.</summary>
        public static bool IsOpen(Attendance a, DateTime? nowUtc = null)
        {
            var now = nowUtc ?? DateTime.UtcNow;
            return a.CheckOutTimestamp == null && a.Timestamp >= now.AddHours(-HardCapHours) && EndsAt(a) >= now.AddHours(-GraceHours);
        }

        /// <summary>An open check-in that no longer counts (forgotten check-out): it never blocks a new check-in; admin closes it.</summary>
        public static bool IsStale(Attendance a, DateTime? nowUtc = null) => a.CheckOutTimestamp == null && !IsOpen(a, nowUtc);

        public static DateTime PlannedEnd(Attendance a) => a.PlannedEndUtc ?? a.Timestamp.AddHours(FallbackShiftHours);
        public static DateTime EndsAt(Attendance a) => a.ExtendedUntilUtc ?? PlannedEnd(a);
        public static bool IsExtended(Attendance a) => a.ExtendedUntilUtc != null;

        /// <summary>Minutes worked after the planned end for a check-out at <paramref name="checkOutUtc"/>.</summary>
        public static int ExtraMinutesAt(Attendance a, DateTime checkOutUtc) =>
            Math.Max(0, (int)Math.Round((checkOutUtc - PlannedEnd(a)).TotalMinutes));

        /// <summary>Extra minutes (stored, or worked out for rows closed before NAN-43).</summary>
        public static int ExtraMinutes(Attendance a) =>
            a.ExtraMinutes ?? (a.CheckOutTimestamp is DateTime o && a.PlannedEndUtc != null ? ExtraMinutesAt(a, o) : 0);

        public static double NormalHours(Attendance a) =>
            a.WorkedDuration is TimeSpan d ? Math.Max(0, d.TotalMinutes - ExtraMinutes(a)) / 60.0 : 0;
        public static double ExtraHours(Attendance a) => ExtraMinutes(a) / 60.0;
        public static bool ExtraNotApproved(Attendance a) => a.ExtendedUntilUtc == null && ExtraMinutes(a) >= UnapprovedThresholdMinutes;

        /// <summary>Company maximum shift length in hours, always 1-36.</summary>
        public static int MaxHours(Organization? org) => Math.Clamp(org?.MaxShiftHours is int h && h > 0 ? h : HardCapHours, 1, HardCapHours);
        public static int RestHours(Organization? org) => Math.Clamp(org?.RestAfterLongShiftHours ?? 12, 0, 72);

        // Extension reasons.
        public const string ReliefNoShow = "ReliefNoShow", ReliefLate = "ReliefLate", Incident = "Incident", ClientRequest = "ClientRequest", Other = "Other";
        public static readonly string[] Reasons = { ReliefNoShow, ReliefLate, Incident, ClientRequest, Other };
        public static string ReasonLabel(string? r) => r switch
        {
            ReliefNoShow => "Relief no-show", ReliefLate => "Relief late", Incident => "Incident on site", ClientRequest => "Client request", Other => "Other", _ => ""
        };
        /// <summary>Lower-case label for "extended to 14:00 (relief late)".</summary>
        public static string ReasonShort(string? r) => ReasonLabel(r).ToLowerInvariant();

        public const string Agreed = "Agreed", Declined = "Declined";

        /// <summary>Hours report cells (mockup 6): normal hrs, extra hrs, extension reason, approved by ("Not approved" when extra time had no extension).</summary>
        public static (string Normal, string Extra, string Reason, string ApprovedBy) ReportCells(Attendance a)
        {
            if (a.CheckOutTimestamp == null)
                return ("", "", ReasonLabel(a.ExtensionReason), a.ExtendedBy ?? "");
            var extra = ExtraMinutes(a);
            var inv = System.Globalization.CultureInfo.InvariantCulture;
            return (NormalHours(a).ToString("0.00", inv), (extra / 60.0).ToString("0.00", inv), ReasonLabel(a.ExtensionReason),
                a.ExtendedBy ?? (ExtraNotApproved(a) ? "Not approved" : ""));
        }
    }
}
