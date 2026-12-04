using System.Globalization;
using System.IO.Compression;
using System.Security.Claims;
using Microsoft.EntityFrameworkCore;
using Security_firm_project.Data;
using Security_firm_project.Models;

namespace Security_firm_project.Services
{
    /// <summary>
    /// How long a property keeps its photos (check-in, check-out, incident, resolution, incident update and patrol), and the
    /// date-range download of those files. Guard profile photos are not part of this. Files stay in the existing /uploads tree.
    /// </summary>
    public static class PhotoRetention
    {
        public const int DefaultDays = 30;
        public const int MinDays = 1;
        public const int MaxDays = 90;
        public const string RemovedMessage = "Photo removed after the retention period.";

        public const string AttendanceFolder = "attendance";
        public const string IncidentFolder = "incidents";
        public const string ResolutionFolder = "incidents/resolutions";

        public static bool CanManagePhotos(ClaimsPrincipal? user)
        {
            if (user == null) return false;
            if (user.IsInRole("Guard") || user.IsInRole("Supervisor")) return false;
            return user.IsInRole(OpsAccess.OpsAdmin) || user.IsInRole(OpsAccess.PropertyAdmin);
        }

        /// <summary>
        /// Property the caller may change or download photos for.
        /// OpsAdmin: any property in their organisation. PropertyAdmin: only properties assigned to them.
        /// The organisation on the property must match the caller's organisation.
        /// </summary>
        public static async Task<Property?> AuthorizedPropertyAsync(Security_firm_projectContext db, ClaimsPrincipal user, int propertyId)
        {
            if (!CanManagePhotos(user)) return null;
            if (!int.TryParse(user.FindFirstValue(ClaimTypes.NameIdentifier), out var userId) || userId <= 0) return null;
            var orgId = OpsAccess.OrgId(user);
            if (orgId <= 0 || propertyId <= 0) return null;

            var property = await db.Properties.IgnoreQueryFilters()
                .FirstOrDefaultAsync(p => p.Id == propertyId && p.OrganizationId == orgId);
            if (property == null) return null;
            if (user.IsInRole(OpsAccess.OpsAdmin)) return property;

            var assigned = await db.PropertyAdmins.IgnoreQueryFilters().AnyAsync(a =>
                a.PropertyId == property.Id && a.UserId == userId
                && a.Property != null && a.Property.OrganizationId == orgId);
            return assigned ? property : null;
        }

        public static int DaysOrDefault(int days) =>
            days >= MinDays && days <= MaxDays ? days : DefaultDays;

        public static bool TryRange(string? from, string? to, out DateTime fromUtc, out DateTime toUtcExclusive, out string? error)
        {
            fromUtc = default;
            toUtcExclusive = default;
            error = null;
            if (!DateTime.TryParseExact((from ?? "").Trim(), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var start)
                || !DateTime.TryParseExact((to ?? "").Trim(), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var end))
            {
                error = "Choose a from date and a to date.";
                return false;
            }
            start = start.Date;
            end = end.Date;
            if (end < start)
            {
                error = "The end date must be on or after the start date.";
                return false;
            }
            if ((end - start).TotalDays > 89)
            {
                error = "Choose a date range of 90 days or less.";
                return false;
            }
            fromUtc = PatrolService.FromEat(start);
            toUtcExclusive = PatrolService.FromEat(end.AddDays(1));
            return true;
        }

        /// <summary>Physical file under wwwroot/uploads for a stored photo path, limited to one folder. Null when the path is not that folder.</summary>
        public static string? ResolveUploadFile(IUploadStorage uploads, string? webPath, string folderPrefix)
        {
            if (string.IsNullOrWhiteSpace(webPath) || string.IsNullOrWhiteSpace(folderPrefix)) return null;
            var relative = webPath.Trim().Replace('\\', '/');
            var q = relative.IndexOf('?', StringComparison.Ordinal);
            if (q >= 0) relative = relative[..q];
            const string rooted = "/uploads/";
            if (relative.StartsWith(rooted, StringComparison.OrdinalIgnoreCase))
                relative = relative[rooted.Length..];
            else if (relative.StartsWith("uploads/", StringComparison.OrdinalIgnoreCase))
                relative = relative["uploads/".Length..];
            else
                return null;

            if (relative.Contains("..", StringComparison.Ordinal) || relative.Contains(':')) return null;
            var folder = folderPrefix.Replace('\\', '/').Trim('/');
            if (!relative.StartsWith(folder + "/", StringComparison.OrdinalIgnoreCase)) return null;
            // An incident photo lives in incidents/, never in the resolution subfolder.
            if (string.Equals(folder, IncidentFolder, StringComparison.OrdinalIgnoreCase)
                && relative.StartsWith(ResolutionFolder + "/", StringComparison.OrdinalIgnoreCase))
                return null;

            var root = Path.GetFullPath(uploads.UploadsRoot);
            var full = Path.GetFullPath(Path.Combine(root, relative.Replace('/', Path.DirectorySeparatorChar)));
            var rootPrefix = root.TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
            if (!full.StartsWith(rootPrefix, StringComparison.OrdinalIgnoreCase)) return null;
            return full;
        }

        /// <summary>Deletes the file when it is present. True when the database path should be cleared (deleted or already gone).</summary>
        public static bool TryDeleteStoredFile(IUploadStorage uploads, string? webPath, string folderPrefix)
        {
            var full = ResolveUploadFile(uploads, webPath, folderPrefix);
            if (full == null) return false;
            if (!File.Exists(full)) return true;
            try
            {
                File.Delete(full);
                return !File.Exists(full);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                return false;
            }
        }

        /// <summary>
        /// Date-range zip for a property: check-in, check-out, incident, resolution, incident update and patrol photos still on file,
        /// in the same folders as Settings → Photos. The zip is built on request and is not stored.
        /// </summary>
        public static async Task<PhotoZip> BuildZipAsync(
            Security_firm_projectContext db, IUploadStorage uploads, Property property, DateTime fromUtc, DateTime toUtcExclusive, CancellationToken ct = default)
        {
            var id = property.Id;
            var items = await PhotoLibrary.ListAsync(db, uploads, new[] { id }, ct);
            var inRange = items.Where(i => i.Exists && i.OrganizationId == property.OrganizationId && i.TakenUtc >= fromUtc && i.TakenUtc < toUtcExclusive);
            var zip = await PhotoLibrary.ZipAsync(inRange, ct);
            var fromEat = PatrolService.ToEat(fromUtc).ToString("yyyyMMdd", CultureInfo.InvariantCulture);
            var toEat = PatrolService.ToEat(toUtcExclusive.AddTicks(-1)).ToString("yyyyMMdd", CultureInfo.InvariantCulture);
            return new PhotoZip(zip.Bytes, zip.Count, $"property-{id}-photos-{fromEat}-{toEat}.zip", zip.ByteCount);
        }

        /// <summary>"5 Nov 2026 – 6 Nov 2026" for the download log.</summary>
        public static string RangeLabel(DateTime fromUtc, DateTime toUtcExclusive) =>
            PatrolService.ToEat(fromUtc).ToString("d MMM yyyy", CultureInfo.InvariantCulture) + " \u2013 "
            + PatrolService.ToEat(toUtcExclusive.AddTicks(-1)).ToString("d MMM yyyy", CultureInfo.InvariantCulture);

        public sealed record PhotoZip(byte[] Bytes, int Count, string FileName, long ByteCount = 0);
    }
}
