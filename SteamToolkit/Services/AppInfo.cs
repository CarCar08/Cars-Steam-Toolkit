using System.Diagnostics;
using System.IO;

namespace SteamToolkit.Services;

/// <summary>
/// Version and build information about the running executable.
/// <para>
/// Values are resolved once and cached. V1 recomputed them on every property get, which meant
/// a <c>FileVersionInfo</c> lookup and a disk stat on every binding refresh of the About card.
/// </para>
/// <para>
/// Everything is read from <see cref="Environment.ProcessPath"/> rather than
/// <c>Assembly.Location</c>, which is empty under single-file publishing.
/// </para>
/// </summary>
public sealed class AppInfo
{
    private readonly Lazy<string> _version;
    private readonly Lazy<DateTime?> _buildDate;

    public AppInfo(AppPaths paths)
    {
        Paths = paths;
        _version = new Lazy<string>(ResolveVersion);
        _buildDate = new Lazy<DateTime?>(ResolveBuildDate);
    }

    public AppPaths Paths { get; }

    public string ProductName => AppPaths.ProductName;

    public string Version => _version.Value;

    public string VersionDisplay => $"Version {Version}";

    public DateTime? BuildDate => _buildDate.Value;

    public string BuildDateDisplay => BuildDate?.ToString("d MMM yyyy") ?? "Unknown";

    public string InstallPath => Paths.ExeDirectory;

    public string ModeDisplay => Paths.IsPortable ? "Portable" : "Installed";

    private static string ResolveVersion()
    {
        try
        {
            var path = Environment.ProcessPath;
            if (!string.IsNullOrEmpty(path))
            {
                var info = FileVersionInfo.GetVersionInfo(path);
                var version = info.ProductVersion ?? info.FileVersion;

                if (!string.IsNullOrWhiteSpace(version))
                {
                    // Single-file builds append a commit hash after '+'; trim it for display.
                    var plus = version.IndexOf('+');
                    return plus > 0 ? version[..plus] : version;
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or FileNotFoundException)
        {
            // Fall through.
        }

        return typeof(AppInfo).Assembly.GetName().Version?.ToString(3) ?? "2.0.0";
    }

    private static DateTime? ResolveBuildDate()
    {
        try
        {
            var path = Environment.ProcessPath;
            if (!string.IsNullOrEmpty(path) && File.Exists(path))
            {
                return File.GetLastWriteTime(path);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Fall through.
        }

        return null;
    }
}
