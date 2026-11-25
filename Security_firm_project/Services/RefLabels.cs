using System.Linq;
using System.Text.RegularExpressions;
using Security_firm_project.Models;

namespace Security_firm_project.Services
{
    /// <summary>
    /// NAN-18: screens, notifications, emails and audit text never show database ids ("#12").
    /// These helpers build readable labels (type, property, guard, date) instead. Ids stay in URLs and form values only.
    /// </summary>
    public static class RefLabels
    {
        private static string Join(params string?[] parts) => string.Join(", ", parts.Where(p => !string.IsNullOrWhiteSpace(p)));

        /// <summary>"OB entry (Theft at Beven, 24 Nov 14:05 EAT)".</summary>
        public static string Ob(DigitalOB? e)
        {
            if (e == null) return "the OB entry";
            var what = string.IsNullOrWhiteSpace(e.IncidentType) ? e.EntryType : e.IncidentType;
            var where = e.Property?.Name;
            var head = string.IsNullOrWhiteSpace(where) ? what : $"{what} at {where}";
            return $"OB entry ({Join(head, EmergencyExitService.Eat(e.Timestamp))})";
        }

        /// <summary>"handover at Manifest (Day shift, 24 Nov)".</summary>
        public static string Handover(ShiftHandover h, string? propertyName = null) =>
            $"handover at {propertyName ?? h.Property?.Name ?? "the property"} ({Join(string.IsNullOrWhiteSpace(h.ShiftName) ? null : h.ShiftName + " shift", h.ShiftDate.ToString("dd MMM"))})";

        /// <summary>"emergency exit request from FrancisWekesa.204 (24 Nov 14:05 EAT)".</summary>
        public static string ExitRequest(EmergencyExitRequest r) =>
            $"emergency exit request from {r.GuardId} ({EmergencyExitService.Eat(r.RequestedAt)})";

        /// <summary>"patrol round "Night loop" (24 Nov 14:05 EAT)".</summary>
        public static string Round(PatrolRound r) =>
            $"patrol round \"{(string.IsNullOrWhiteSpace(r.RouteName) ? "Patrol" : r.RouteName)}\" ({EmergencyExitService.Eat(r.StartedAt ?? r.ScheduledFor)})";

        /// <summary>"check-in of KevinMaina.208 at 24 Nov 14:05 EAT".</summary>
        public static string CheckIn(Attendance a) => $"check-in of {a.GuardId} at {EmergencyExitService.Eat(a.Timestamp)}";

        /// <summary>Name for a user whose username and email are both missing.</summary>
        public const string NoName = "(no name)";

        // Display-time scrub for system text stored before NAN-18 (audit Detail, notification messages)
        // and for the internal link tags that must stay in stored text ("Attendance #12;", "[CC#5]").
        private static readonly Regex InternalTags = new(@"\s*\[CC#\d+\]\s*|\s*\b[Aa]ttendance #\d+;", RegexOptions.Compiled);
        private static readonly Regex ParenId = new(@"\s*\(#\d+\)", RegexOptions.Compiled);
        private static readonly Regex WordId = new(@"(?<=[A-Za-z])\s+#\d+\b|^#\d+\b\s*", RegexOptions.Compiled);
        private static readonly Regex Spaces = new(@" {2,}", RegexOptions.Compiled);

        /// <summary>Removes "#123" database references from system-generated text before it is shown.</summary>
        public static string NoIds(string? s)
        {
            if (string.IsNullOrEmpty(s)) return s ?? "";
            s = InternalTags.Replace(s, " ");
            s = ParenId.Replace(s, "");
            s = WordId.Replace(s, "");
            return Spaces.Replace(s, " ").Trim();
        }
    }
}
