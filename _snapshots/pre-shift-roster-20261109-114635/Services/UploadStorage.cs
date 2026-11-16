using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.Hosting;

namespace Security_firm_project.Services
{
    /// <summary>
    /// Resolves a stable physical uploads directory that matches what Static Web Assets
    /// and UseStaticFiles serve in Development.
    ///
    /// Problem this fixes: when the host is started as
    ///   dotnet bin/Debug/netX.0/Security_firm_project.dll
    /// IWebHostEnvironment.WebRootPath points at bin/.../wwwroot, so check-in photos
    /// are written there. Meanwhile Development Static Web Assets serve from the
    /// project wwwroot — so admin dashboard img srcs 404 for the newest photos.
    ///
    /// Strategy: walk up from ContentRoot until we find the .csproj, then use that
    /// project's wwwroot/uploads. Fallback to env.WebRootPath/uploads.
    /// </summary>
    public interface IUploadStorage
    {
        /// <summary>Absolute path to wwwroot/uploads (creates it if missing).</summary>
        string UploadsRoot { get; }

        /// <summary>Absolute path to a subfolder under uploads (e.g. "attendance").</summary>
        string GetSubdirectory(string relativeSubfolder);

        /// <summary>True when a PhotoPath/URL like /uploads/attendance/x.jpg exists on disk.</summary>
        bool Exists(string? webRelativePath);
    }

    public sealed class UploadStorage : IUploadStorage
    {
        public string UploadsRoot { get; }

        public UploadStorage(IWebHostEnvironment env)
        {
            UploadsRoot = ResolveUploadsRoot(env);
            Directory.CreateDirectory(UploadsRoot);
            Directory.CreateDirectory(Path.Combine(UploadsRoot, "attendance"));
            Directory.CreateDirectory(Path.Combine(UploadsRoot, "audio"));
        }

        public string GetSubdirectory(string relativeSubfolder)
        {
            var dir = Path.Combine(UploadsRoot, relativeSubfolder.Replace('/', Path.DirectorySeparatorChar).TrimStart(Path.DirectorySeparatorChar));
            Directory.CreateDirectory(dir);
            return dir;
        }

        public bool Exists(string? webRelativePath)
        {
            if (string.IsNullOrWhiteSpace(webRelativePath)) return false;
            var relative = webRelativePath.Trim().Replace('\\', '/');
            // Accept "/uploads/..." or "uploads/..."
            const string prefix = "/uploads/";
            if (relative.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                relative = relative[prefix.Length..];
            else if (relative.StartsWith("uploads/", StringComparison.OrdinalIgnoreCase))
                relative = relative["uploads/".Length..];
            else
                return false;

            // Strip cache-buster query if somehow present
            var q = relative.IndexOf('?', StringComparison.Ordinal);
            if (q >= 0) relative = relative[..q];

            var full = Path.Combine(UploadsRoot, relative.Replace('/', Path.DirectorySeparatorChar));
            return File.Exists(full);
        }

        private static string ResolveUploadsRoot(IWebHostEnvironment env)
        {
            // Prefer the project directory that owns the .csproj (source wwwroot),
            // even when ContentRoot is bin/Debug/netX.0.
            var probe = new DirectoryInfo(env.ContentRootPath);
            while (probe != null)
            {
                var hasCsproj = probe.GetFiles("*.csproj").Length > 0;
                if (hasCsproj)
                {
                    return Path.Combine(probe.FullName, "wwwroot", "uploads");
                }
                probe = probe.Parent;
            }

            var webRoot = !string.IsNullOrWhiteSpace(env.WebRootPath)
                ? env.WebRootPath
                : Path.Combine(env.ContentRootPath, "wwwroot");
            return Path.Combine(webRoot, "uploads");
        }
    }
}
