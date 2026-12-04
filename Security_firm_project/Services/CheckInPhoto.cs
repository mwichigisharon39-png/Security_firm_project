using ImageMagick;
using System.Globalization;
using Security_firm_project.Models;

namespace Security_firm_project.Services
{
    /// <summary>
    /// Turns a posted photo into the small JPEG that is stored, with the details strip burned into the bottom of the image.
    /// Check-in, incident, resolution, incident update and patrol photos all go through <see cref="Prepare"/> so a crafted client
    /// cannot skip the shrink or the stamp. Uses Magick.NET (Apache-2.0) so a Release build does not require a Six Labors commercial licence.
    /// </summary>
    public static class CheckInPhoto
    {
        public const int MaxLongEdgePx = 480;
        public const int JpegQuality = 45;

        /// <summary>
        /// Added before the extension of every file saved with the two-line details strip (who, then date and time).
        /// Files without it are older photos: the Photos page draws the same strip over them on screen only.
        /// </summary>
        public const string StampedSuffix = "_st";

        private static readonly TimeZoneInfo Eat =
            TimeZoneInfo.CreateCustomTimeZone("EAT", TimeSpan.FromHours(3), "Kenya time (EAT)", "EAT");

        /// <summary>Shrinks the photo and stamps the date and time only (Kenya time).</summary>
        public static byte[]? Prepare(byte[] jpeg, DateTime takenUtc) => Prepare(jpeg, takenUtc, null);

        /// <summary>
        /// Shrinks the photo and burns a bottom strip into it: <paramref name="who"/> on the first line (for example
        /// "Reported by Jane Doe" or "Jane Doe · Work ID 220"), then "03 Dec 2026 · 06:12 EAT". Returns null when the image cannot be read.
        /// </summary>
        public static byte[]? Prepare(byte[] jpeg, DateTime takenUtc, string? who)
        {
            if (jpeg == null || jpeg.Length < 800) return null;

            try
            {
                using var image = new MagickImage(jpeg);
                if (image.Width < 16 || image.Height < 16) return null;
                if ((long)image.Width * image.Height > 120_000_000) return null;
                image.AutoOrient();

                var longEdge = Math.Max(image.Width, image.Height);
                if (longEdge > MaxLongEdgePx)
                    image.Resize(new MagickGeometry($"{MaxLongEdgePx}x{MaxLongEdgePx}>"));

                image.Strip();
                var whoLine = Clean(who);
                var text = whoLine == null ? FormatWhen(takenUtc) : whoLine + "\n" + FormatWhen(takenUtc);
                var font = Math.Clamp(image.Width / 22.0, 13, 20);
                var lines = whoLine == null ? 1 : 2;
                var barHeight = (uint)Math.Clamp((int)Math.Ceiling(font * 1.35 * lines + 10), 28, (int)image.Height);
                using var bar = new MagickImage(new MagickColor(0, 0, 0, 220), image.Width, barHeight);
                image.Composite(bar, 0, (int)image.Height - (int)barHeight, CompositeOperator.Over);

                image.Settings.FontPointsize = font;
                image.Settings.FillColor = MagickColors.White;
                image.Settings.TextGravity = Gravity.Southwest;
                image.Annotate(text, new MagickGeometry(8, 5, 0, 0), Gravity.Southwest);

                image.Format = MagickFormat.Jpeg;
                image.Quality = (uint)JpegQuality;
                var stamped = image.ToByteArray();
                if (stamped.Length < 800 || stamped[0] != 0xFF || stamped[1] != 0xD8)
                    return null;
                return stamped;
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                return null;
            }
        }

        /// <summary>Second line of the strip: "03 Dec 2026 · 06:12 EAT" (Kenya time).</summary>
        public static string FormatWhen(DateTime takenUtc)
        {
            var eat = TimeZoneInfo.ConvertTimeFromUtc(AsUtc(takenUtc), Eat);
            return eat.ToString("dd MMM yyyy", CultureInfo.InvariantCulture) + " \u00B7 " + eat.ToString("HH:mm", CultureInfo.InvariantCulture) + " EAT";
        }

        public static DateTime AsUtc(DateTime t) => t.Kind switch
        {
            DateTimeKind.Utc => t,
            DateTimeKind.Local => t.ToUniversalTime(),
            _ => DateTime.SpecifyKind(t, DateTimeKind.Utc)
        };

        /// <summary>Display name of a guard: the username without its ".WorkId" ending (usernames are "Name.WorkId").</summary>
        public static string PersonName(User? u, string? fallback = null)
        {
            if (u == null) return Clean(fallback) ?? "Unknown";
            var name = u.Username ?? "";
            if (!string.IsNullOrEmpty(u.WorkId) && name.EndsWith("." + u.WorkId, StringComparison.OrdinalIgnoreCase))
                name = name[..^(u.WorkId.Length + 1)];
            name = name.Replace('.', ' ').Replace('_', ' ').Trim();
            return Clean(name) ?? Clean(u.Email) ?? "Unknown";
        }

        /// <summary>A signed-in name for the strip: "Jane.Doe.220" becomes "Jane Doe"; an email address is kept as it is.</summary>
        public static string Pretty(string? name)
        {
            var t = Clean(name) ?? "Unknown";
            if (t.Contains('@')) return t;
            var m = System.Text.RegularExpressions.Regex.Match(t, @"^(.+?)\.(\d+)$");
            if (m.Success) t = m.Groups[1].Value;
            return t.Replace('.', ' ').Replace('_', ' ').Trim();
        }

        /// <summary>First line of a check-in strip: "Jane Doe · Work ID 220".</summary>
        public static string GuardLine(User? u, string? fallbackId = null)
        {
            var name = PersonName(u, fallbackId);
            var work = u?.WorkId;
            return string.IsNullOrWhiteSpace(work) ? name : $"{name} \u00B7 Work ID {work.Trim()}";
        }

        /// <summary>Saved file name with the stamped marker, for example guard_x_20261203_061200_ab12cd_st.jpg.</summary>
        public static string StampedName(string stem) => stem + StampedSuffix + ".jpg";

        /// <summary>True when the stored file already carries the two-line details strip.</summary>
        public static bool HasDetailsStamp(string? path) =>
            !string.IsNullOrEmpty(path) && Path.GetFileNameWithoutExtension(path).EndsWith(StampedSuffix, StringComparison.OrdinalIgnoreCase);

        private static string? Clean(string? s)
        {
            if (string.IsNullOrWhiteSpace(s)) return null;
            var t = new string(s.Where(ch => !char.IsControl(ch)).ToArray()).Trim();
            if (t.Length == 0) return null;
            return t.Length <= 60 ? t : t[..57] + "...";
        }
    }
}
