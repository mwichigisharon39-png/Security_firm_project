using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Security_firm_project.Data;
using Security_firm_project.Models;

namespace Security_firm_project.Services
{
    /// <summary>
    /// Guard photos: the guard's registered (profile) photo. Stored in wwwroot/uploads/guard-profile, which is never served as a
    /// static file (Program.cs returns 404); pictures go out only through routes that check who is asking. The photo cleaner does
    /// not touch this folder: the photo stays while the guard is employed.
    /// </summary>
    public static class GuardProfilePhotos
    {
        public const string Folder = "guard-profile";
        public const string WebDir = "/uploads/guard-profile";
        public const int MaxCapturedBytes = 2 * 1024 * 1024;   // camera capture / compressed by camera-capture.js
        public const int MaxUploadBytes = 10 * 1024 * 1024;    // raw "Upload existing photo" when the browser could not compress it

        /// <summary>A photo read from a form, already checked to be a real JPEG, PNG or WebP image.</summary>
        public sealed record Photo(byte[] Bytes, string Ext);

        /// <summary>
        /// Reads the optional photo posted by the shared camera box (_CameraCapture: file input, base64 fallback, raw upload).
        /// Returns (null, null) when nothing was posted, (null, error) when something was posted but is not a usable image.
        /// </summary>
        public static async Task<(Photo? Photo, string? Error)> ReadAsync(IFormFile? file, string? base64, IFormFile? upload)
        {
            byte[]? bytes = null;
            var limit = MaxCapturedBytes;
            if (file != null && file.Length > 0)
            {
                if (file.Length > MaxCapturedBytes) return (null, "The guard photo must be 2 MB or smaller.");
                bytes = await ReadAllAsync(file);
            }
            else if (!string.IsNullOrWhiteSpace(base64))
            {
                var b64 = base64.Trim();
                var comma = b64.IndexOf("base64,", StringComparison.Ordinal);
                if (comma >= 0) b64 = b64[(comma + 7)..];
                if (b64.Length > (MaxCapturedBytes / 3 + 1) * 4) return (null, "The guard photo must be 2 MB or smaller.");
                try { bytes = Convert.FromBase64String(b64); }
                catch (FormatException) { return (null, "The guard photo could not be read. Retake it or leave it out."); }
            }
            else if (upload != null && upload.Length > 0)
            {
                limit = MaxUploadBytes;
                if (upload.Length > MaxUploadBytes) return (null, "The uploaded guard photo must be 10 MB or smaller.");
                bytes = await ReadAllAsync(upload);
            }
            if (bytes == null || bytes.Length == 0) return (null, null);
            if (bytes.Length > limit) return (null, "The guard photo is too large.");
            if (bytes.Length < 800) return (null, "The guard photo is empty. Retake it or leave it out.");
            var ext = Sniff(bytes);
            if (ext == null) return (null, "The guard photo must be a JPEG, PNG or WebP image.");
            return (new Photo(bytes, ext), null);
        }

        // ---- Keeping the photo when the create-user form comes back with an error ----
        // The checked photo is parked in a private folder under the server's temp directory (outside wwwroot, never served),
        // named by a random 128-bit token plus a tag of the signed-in user, so only the same user can pick it back up.
        // The page gets the token in a hidden field and an inline preview. A parked photo is used once, and anything older
        // than HeldLifetime is deleted whenever photos are parked or picked up.
        private static readonly string HeldDir = Path.Combine(Path.GetTempPath(), "nanosec-guard-photo-held");
        public static readonly TimeSpan HeldLifetime = TimeSpan.FromHours(2);
        private static readonly Regex TokenRx = new("^[0-9a-f]{32}$", RegexOptions.CultureInvariant);

        private static string ActorTag(string? actor) =>
            Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes((actor ?? "").Trim().ToLowerInvariant())))[..16].ToLowerInvariant();

        private static void CleanupHeld()
        {
            try
            {
                if (!Directory.Exists(HeldDir)) return;
                foreach (var f in Directory.EnumerateFiles(HeldDir))
                    if (DateTime.UtcNow - File.GetLastWriteTimeUtc(f) > HeldLifetime) { try { File.Delete(f); } catch { } }
            }
            catch { }
        }

        /// <summary>Parks a checked photo for the form round trip. Returns (token, preview data URL), or nulls when it can't be kept.</summary>
        public static (string? Token, string? Preview) Hold(Photo? photo, string? actor)
        {
            if (photo == null || photo.Bytes.Length < 800 || photo.Bytes.Length > MaxUploadBytes) return (null, null);
            var ext = Sniff(photo.Bytes);
            if (ext == null) return (null, null);
            try
            {
                CleanupHeld();
                Directory.CreateDirectory(HeldDir);
                var token = Convert.ToHexString(RandomNumberGenerator.GetBytes(16)).ToLowerInvariant();
                File.WriteAllBytes(Path.Combine(HeldDir, $"{token}_{ActorTag(actor)}{ext}"), photo.Bytes);
                var mime = ext == ".png" ? "image/png" : ext == ".webp" ? "image/webp" : "image/jpeg";
                return (token, $"data:{mime};base64,{Convert.ToBase64String(photo.Bytes)}");
            }
            catch { return (null, null); }
        }

        /// <summary>Picks up (and removes) a parked photo. Null when the token is bad, belongs to someone else or has expired.</summary>
        public static Photo? TakeHeld(string? token, string? actor)
        {
            CleanupHeld();
            token = (token ?? "").Trim();
            if (!TokenRx.IsMatch(token)) return null;
            foreach (var ext in new[] { ".jpg", ".png", ".webp" })
            {
                var path = Path.Combine(HeldDir, $"{token}_{ActorTag(actor)}{ext}");
                if (!File.Exists(path)) continue;
                try
                {
                    var bytes = File.ReadAllBytes(path);
                    File.Delete(path);
                    if (bytes.Length < 800 || bytes.Length > MaxUploadBytes || Sniff(bytes) != ext) return null;
                    return new Photo(bytes, ext);
                }
                catch { return null; }
            }
            return null;
        }

        /// <summary>
        /// ReadAsync plus the kept photo: a newly posted photo always wins; otherwise the photo kept from the last try is used.
        /// </summary>
        public static async Task<(Photo? Photo, string? Error)> ReadOrKeptAsync(IFormFile? file, string? base64, IFormFile? upload, string? keepToken, string? actor)
        {
            var (photo, err) = await ReadAsync(file, base64, upload);
            if (photo != null || err != null) { TakeHeld(keepToken, actor); return (photo, err); }
            if (string.IsNullOrWhiteSpace(keepToken)) return (null, null);
            var kept = TakeHeld(keepToken, actor);
            return kept != null ? (kept, null) : (null, "The photo kept from your last try has expired. Take it again or leave it out.");
        }

        private static async Task<byte[]> ReadAllAsync(IFormFile f)
        {
            using var ms = new MemoryStream();
            await f.CopyToAsync(ms);
            return ms.ToArray();
        }

        /// <summary>Real image type from the first bytes (never trusts the file name or content type).</summary>
        public static string? Sniff(byte[] b)
        {
            if (b.Length > 3 && b[0] == 0xFF && b[1] == 0xD8 && b[2] == 0xFF) return ".jpg";
            if (b.Length > 8 && b[0] == 0x89 && b[1] == 0x50 && b[2] == 0x4E && b[3] == 0x47) return ".png";
            if (b.Length > 12 && b[0] == 0x52 && b[1] == 0x49 && b[2] == 0x46 && b[3] == 0x46 && b[8] == 0x57 && b[9] == 0x45 && b[10] == 0x42 && b[11] == 0x50) return ".webp";
            return null;
        }

        /// <summary>Physical file for a stored profile photo path, or null when the path is not ours or the file is gone.</summary>
        public static string? FileFor(IUploadStorage uploads, string? webPath)
        {
            if (string.IsNullOrWhiteSpace(webPath) || !webPath.StartsWith(WebDir + "/", StringComparison.OrdinalIgnoreCase)) return null;
            var name = Path.GetFileName(webPath);
            if (name.Length == 0 || name.Contains("..") || name != webPath[(WebDir.Length + 1)..]) return null;
            var full = Path.Combine(uploads.GetSubdirectory(Folder), name);
            return File.Exists(full) ? full : null;
        }

        public static string MimeFor(string path) => Path.GetExtension(path).ToLowerInvariant() switch
        {
            ".png" => "image/png",
            ".webp" => "image/webp",
            _ => "image/jpeg"
        };

        /// <summary>
        /// Saves the photo for the guard and records who did it (caller saves the DbContext). The previous file is deleted after the new
        /// one is written. Returns the old web path so the caller can log it.
        /// </summary>
        public static async Task<string?> ApplyAsync(Security_firm_projectContext db, IUploadStorage uploads, User guard, Photo photo, string actor, string how)
        {
            var name = $"g{guard.Id}_{DateTime.UtcNow:yyyyMMddHHmmss}_{Guid.NewGuid():N}"[..40] + photo.Ext;
            var full = Path.Combine(uploads.GetSubdirectory(Folder), name);
            await File.WriteAllBytesAsync(full, photo.Bytes);
            var old = guard.ProfilePhotoPath;
            guard.ProfilePhotoPath = $"{WebDir}/{name}";
            guard.ProfilePhotoUpdatedAt = DateTime.UtcNow;
            guard.ProfilePhotoUpdatedBy = EmergencyExitService.Trunc(string.IsNullOrWhiteSpace(actor) ? "unknown" : actor, 256);
            var oldFile = FileFor(uploads, old);
            if (oldFile != null) { try { File.Delete(oldFile); } catch { /* left behind; harmless, never served */ } }
            AuditTrail.Add(db, "Administration", string.IsNullOrEmpty(old) ? "Guard Photo Added" : "Guard Photo Replaced", actor,
                $"Guard {guard.Username ?? guard.Email} (user {guard.Id}) profile photo {(string.IsNullOrEmpty(old) ? "added" : "replaced")} {how}.",
                "Success", guard.OrganizationId, guard.AssignedPropertyId);
            return old;
        }

        public static string Eat(DateTime? utc) => utc.HasValue ? KenyaTime.ToEat(utc.Value).ToString("d MMM yyyy HH:mm") + " EAT" : "";
    }

    /// <summary>Model for Views/Shared/_GuardPhotoCard.cshtml.</summary>
    public sealed class GuardPhotoCardModel
    {
        public User Guard { get; init; } = null!;
        /// <summary>Access-checked picture URL (only used when the guard has a photo).</summary>
        public string PhotoUrl { get; init; } = "";
        /// <summary>Where the Replace / Add form posts (multipart). Null = read-only.</summary>
        public string? PostUrl { get; init; }
        public string? ReturnUrl { get; init; }
        /// <summary>"ops" = Ops / property admin styling (ops-card), "bs" = Bootstrap card (supervisor pages).</summary>
        public string Style { get; init; } = "ops";
    }
}
