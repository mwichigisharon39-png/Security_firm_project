using ImageMagick;
using System.Globalization;

namespace Security_firm_project.Services
{
    /// <summary>
    /// Turns a posted photo into the small JPEG that is stored.
    /// Check-in, incident, and resolution photos all go through <see cref="Prepare"/> so a crafted client cannot skip the shrink or the stamp.
    /// Uses Magick.NET (Apache-2.0) so a Release build does not require a Six Labors commercial licence.
    /// </summary>
    public static class CheckInPhoto
    {
        public const int MaxLongEdgePx = 480;
        public const int JpegQuality = 45;

        private static readonly TimeZoneInfo Eat =
            TimeZoneInfo.CreateCustomTimeZone("EAT", TimeSpan.FromHours(3), "Kenya time (EAT)", "EAT");

        public static byte[]? Prepare(byte[] jpeg, DateTime checkInUtc)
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
                var text = FormatStamp(checkInUtc);
                var barHeight = (uint)Math.Clamp((int)Math.Max(28, image.Height / 14), 28, (int)image.Height);
                using var bar = new MagickImage(new MagickColor(0, 0, 0, 220), image.Width, barHeight);
                image.Composite(bar, 0, (int)image.Height - (int)barHeight, CompositeOperator.Over);

                image.Settings.FontPointsize = Math.Clamp(image.Width / 20.0, 14, 22);
                image.Settings.FillColor = MagickColors.White;
                image.Settings.TextGravity = Gravity.South;
                image.Annotate(text, Gravity.South);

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

        private static string FormatStamp(DateTime checkInUtc)
        {
            var utc = checkInUtc.Kind switch
            {
                DateTimeKind.Utc => checkInUtc,
                DateTimeKind.Local => checkInUtc.ToUniversalTime(),
                _ => DateTime.SpecifyKind(checkInUtc, DateTimeKind.Utc)
            };
            var eat = TimeZoneInfo.ConvertTimeFromUtc(utc, Eat);
            return eat.ToString("dd MMM yyyy HH:mm", CultureInfo.InvariantCulture);
        }
    }
}
