using SixLabors.Fonts;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.Drawing.Processing;
using SixLabors.ImageSharp.Formats.Jpeg;
using SixLabors.ImageSharp.PixelFormats;
using SixLabors.ImageSharp.Processing;
using System.Globalization;

namespace Security_firm_project.Services
{
    /// <summary>
    /// Turns a posted photo into the small JPEG that is stored.
    /// Check-in, incident, and resolution photos all go through <see cref="Prepare"/> so a crafted client cannot skip the shrink or the stamp.
    /// Size and the burned-in time are applied here. The clock is the server instant in Kenya time (EAT, UTC+3), not a string from the browser.
    /// </summary>
    public static class CheckInPhoto
    {
        /// <summary>Longest side of the stored face photo. Smaller frames are left at their own size.</summary>
        public const int MaxLongEdgePx = 480;

        /// <summary>JPEG quality (1-100). Low enough to stay small, high enough that a face stays recognizable.</summary>
        public const int JpegQuality = 45;

        private static readonly TimeZoneInfo Eat =
            TimeZoneInfo.CreateCustomTimeZone("EAT", TimeSpan.FromHours(3), "Kenya time (EAT)", "EAT");

        private static readonly JpegEncoder Encoder = new() { Quality = JpegQuality };

        private static readonly Color BarColor = Color.FromPixel(new Rgba32(0, 0, 0, 220));
        private static readonly Color TextColor = Color.FromPixel(new Rgba32(255, 255, 255, 255));

        /// <summary>
        /// Downscales <paramref name="jpeg"/>, stamps <paramref name="checkInUtc"/>, and returns a new JPEG.
        /// Returns null when the bytes are not a usable image or the stamp cannot be drawn.
        /// </summary>
        public static byte[]? Prepare(byte[] jpeg, DateTime checkInUtc)
        {
            if (jpeg == null || jpeg.Length < 800) return null;

            try
            {
                var info = Image.Identify(jpeg);
                if (info == null || info.Width < 16 || info.Height < 16) return null;
                // A phone frame is fine; reject payloads large enough to exhaust the process while decoding.
                if ((long)info.Width * info.Height > 120_000_000) return null;

                using var image = Image.Load(jpeg);
                image.Mutate(ctx => ctx.AutoOrient());

                var (width, height) = Fit(image.Width, image.Height);
                if (width != image.Width || height != image.Height)
                    image.Mutate(ctx => ctx.Resize(width, height));

                // Drop camera metadata so the file is only the small frame (no full-resolution EXIF thumbnail).
                image.Metadata.ExifProfile = null;
                image.Metadata.IccProfile = null;
                image.Metadata.IptcProfile = null;
                image.Metadata.XmpProfile = null;

                var text = FormatStamp(checkInUtc);
                var layout = LayoutStamp(text, image.Width);
                if (layout == null) return null;

                var font = layout.Value.Font;
                var textWidth = layout.Value.TextWidth;
                var textHeight = layout.Value.TextHeight;
                var barHeight = Math.Clamp((int)Math.Ceiling(textHeight) + 12, 28, image.Height);
                var barY = image.Height - barHeight;
                var textX = Math.Max(8f, (image.Width - textWidth) / 2f);
                var textY = barY + Math.Max(0f, (barHeight - textHeight) / 2f);

                image.Mutate(ctx => ctx.Paint(canvas =>
                {
                    var bounds = canvas.Bounds;
                    canvas.Fill(Brushes.Solid(BarColor), new Rectangle(0, barY, bounds.Width, barHeight));
                    canvas.DrawText(
                        new RichTextOptions(font)
                        {
                            Origin = new PointF(textX, textY),
                            WrappingLength = -1,
                            HorizontalAlignment = HorizontalAlignment.Left,
                            VerticalAlignment = VerticalAlignment.Top
                        },
                        text,
                        Brushes.Solid(TextColor),
                        pen: null);
                }));

                using var output = new MemoryStream();
                image.SaveAsJpeg(output, Encoder);
                var stamped = output.ToArray();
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

        private static (int Width, int Height) Fit(int width, int height)
        {
            var longEdge = Math.Max(width, height);
            if (longEdge <= MaxLongEdgePx || longEdge <= 0)
                return (Math.Max(1, width), Math.Max(1, height));

            var scale = MaxLongEdgePx / (double)longEdge;
            return (
                Math.Max(1, (int)Math.Round(width * scale)),
                Math.Max(1, (int)Math.Round(height * scale)));
        }

        private static (Font Font, float TextWidth, float TextHeight)? LayoutStamp(string text, int imageWidth)
        {
            var size = Math.Clamp(imageWidth / 20f, 14f, 22f);
            var font = StampFont.Create(size);
            if (font == null) return null;

            var metrics = Measure(text, font);
            var textWidth = Math.Max(metrics.Advance.Width, metrics.Bounds.Width);
            var textHeight = Math.Max(metrics.Advance.Height, metrics.RenderableBounds.Height);
            var maxWidth = Math.Max(48f, imageWidth - 16f);
            if (textWidth > maxWidth && textWidth > 1f)
            {
                size = Math.Max(12f, size * maxWidth / textWidth);
                font = StampFont.Create(size);
                if (font == null) return null;
                metrics = Measure(text, font);
                textWidth = Math.Max(metrics.Advance.Width, metrics.Bounds.Width);
                textHeight = Math.Max(metrics.Advance.Height, metrics.RenderableBounds.Height);
            }

            if (textHeight < 1f) textHeight = size;
            return (font, textWidth, textHeight);
        }

        private static TextMetrics Measure(string text, Font font) =>
            TextMeasurer.Measure(text, new TextOptions(font)
            {
                Origin = PointF.Empty,
                WrappingLength = -1,
                HorizontalAlignment = HorizontalAlignment.Left,
                VerticalAlignment = VerticalAlignment.Top
            });

        private static class StampFont
        {
            private static readonly FontCollection Files = new();
            private static readonly FontFamily? Family = Resolve();

            public static Font? Create(float size)
            {
                // FontFamily is a struct, so FontFamily? has no CreateFont. Construct Font directly.
                if (Family is not FontFamily family) return null;
                try { return new Font(family, size, FontStyle.Bold); }
                catch (Exception ex) when (ex is not OutOfMemoryException)
                {
                    return new Font(family, size);
                }
            }

            private static FontFamily? Resolve()
            {
                foreach (var name in new[] { "Arial", "Tahoma", "Segoe UI", "Calibri", "Verdana" })
                {
                    try
                    {
                        if (SystemFonts.TryGet(name, out var family))
                            return family;
                    }
                    catch (Exception ex) when (ex is not OutOfMemoryException)
                    {
                    }
                }

                var dir = Environment.GetFolderPath(Environment.SpecialFolder.Fonts);
                if (string.IsNullOrEmpty(dir)) return null;
                foreach (var file in new[] { "arial.ttf", "tahoma.ttf", "segoeui.ttf", "calibri.ttf", "verdana.ttf" })
                {
                    var path = Path.Combine(dir, file);
                    if (!File.Exists(path)) continue;
                    try { return Files.Add(path); }
                    catch (Exception ex) when (ex is not OutOfMemoryException)
                    {
                    }
                }

                return null;
            }
        }
    }
}
