namespace Security_firm_project.Services
{
    /// <summary>
    /// Kenya wall-clock (EAT). The visitor log stores EAT wall-clock times, so every "now"
    /// it reads must come from here rather than DateTime.Now, which follows the server's
    /// zone and would silently turn the log into UTC on a hosted (UTC) server.
    /// Kenya has observed no DST since 1948, so a fixed +03:00 offset is exact and portable.
    /// </summary>
    public static class KenyaTime
    {
        public const string Label = "EAT";

        private static readonly TimeZoneInfo Eat =
            TimeZoneInfo.CreateCustomTimeZone("EAT", TimeSpan.FromHours(3), "Kenya time (EAT)", "EAT");

        /// <summary>Current Kenya time, Kind=Unspecified so it round-trips to SQL Server unchanged.</summary>
        public static DateTime Now() => DateTime.SpecifyKind(TimeZoneInfo.ConvertTimeFromUtc(DateTime.UtcNow, Eat), DateTimeKind.Unspecified);

        /// <summary>Current Kenya time truncated to whole minutes, for datetime-local inputs whose step is 60.</summary>
        public static DateTime NowMinute()
        {
            var n = Now();
            return new DateTime(n.Year, n.Month, n.Day, n.Hour, n.Minute, 0);
        }

        /// <summary>Midnight of the current Kenya day; the visitor columns are stored in that same basis.</summary>
        public static DateTime Today() => Now().Date;

        /// <summary>UTC instant shown as Kenya wall time. Unspecified values are treated as UTC, which is how AuditLog.Timestamp is stored.</summary>
        public static DateTime ToEat(DateTime utc)
        {
            var u = utc.Kind switch
            {
                DateTimeKind.Local => utc.ToUniversalTime(),
                DateTimeKind.Utc => utc,
                _ => DateTime.SpecifyKind(utc, DateTimeKind.Utc)
            };
            return DateTime.SpecifyKind(TimeZoneInfo.ConvertTimeFromUtc(u, Eat), DateTimeKind.Unspecified);
        }

        /// <summary>UTC instant of midnight at the start of TODAY in Kenya: the "today" boundary for UTC-stored timestamps (Attendance, OB ...).</summary>
        public static DateTime TodayStartUtc() => EatDateStartUtc(Today());

        /// <summary>UTC instant of midnight at the start of a Kenya calendar day.</summary>
        public static DateTime EatDateStartUtc(DateTime eatDate) =>
            TimeZoneInfo.ConvertTimeToUtc(DateTime.SpecifyKind(eatDate.Date, DateTimeKind.Unspecified), Eat);
    }
}
