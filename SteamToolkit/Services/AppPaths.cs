using System.IO;

namespace SteamToolkit.Services;

/// <summary>
/// Resolves where this instance keeps its data.
/// <para>
/// Two modes. Installed builds store settings, logs and backups under
/// <c>%LOCALAPPDATA%\Car's Steam Toolkit</c> - deliberately <b>separate</b> from the install
/// directory. In V1 the install directory and the settings directory were the same folder, and
/// the uninstaller did a recursive delete of it, so uninstalling destroyed every setting and
/// every Steam config backup the user had.
/// </para>
/// <para>
/// Portable builds keep everything in a <c>Data</c> folder beside the executable, touching
/// neither <c>%LOCALAPPDATA%</c> nor the registry. Copying an installed build onto a USB stick
/// therefore makes it portable on its own.
/// </para>
/// </summary>
public sealed class AppPaths
{
    public const string ProductName = "Car's Steam Toolkit";

    /// <summary>A file with this name beside the exe forces portable mode.</summary>
    private const string PortableMarkerFile = "Portable";

    private AppPaths(bool isPortable, string dataDir, string exePath)
    {
        IsPortable = isPortable;
        DataDirectory = dataDir;
        ExePath = exePath;
        ExeDirectory = Path.GetDirectoryName(exePath) ?? Environment.CurrentDirectory;
    }

    public bool IsPortable { get; }

    /// <summary>Root for everything this app writes.</summary>
    public string DataDirectory { get; }

    public string ExePath { get; }

    public string ExeDirectory { get; }

    public string SettingsFile => Path.Combine(DataDirectory, "settings.json");

    public string BackupsDirectory => Path.Combine(DataDirectory, "Backups");

    public string LogsDirectory => Path.Combine(DataDirectory, "Logs");

    /// <summary>
    /// Works out the data location for this run. Portable mode is chosen when
    /// <c>--portable</c> is passed or a marker file sits beside the executable.
    /// </summary>
    public static AppPaths Resolve(IReadOnlyList<string> commandLineArgs)
    {
        // Assembly.Location is deliberately not used as a fallback: it always returns an empty
        // string in a single-file app, which is exactly how this ships.
        var exePath = Environment.ProcessPath ?? string.Empty;
        var exeDir = (exePath.Length > 0 ? Path.GetDirectoryName(exePath) : null)
            ?? AppContext.BaseDirectory.TrimEnd(Path.DirectorySeparatorChar);

        var forcedPortable = commandLineArgs.Any(a => a.Equals("--portable", StringComparison.OrdinalIgnoreCase));
        var hasMarker = MarkerExists(exeDir);
        var isPortable = forcedPortable || hasMarker;

        var dataDir = isPortable
            ? Path.Combine(exeDir, "Data")
            : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), ProductName);

        return new AppPaths(isPortable, dataDir, exePath);
    }

    /// <summary>
    /// Builds an instance pointed at an explicit data directory. Used by the test suite so
    /// persistence can be exercised without ever touching the real %LOCALAPPDATA%.
    /// </summary>
    public static AppPaths ForDataDirectory(string dataDirectory, string? exePath = null) =>
        new(isPortable: true, dataDirectory, exePath ?? Environment.ProcessPath ?? string.Empty);

    /// <summary>Creates the data directories. Returns false (rather than throwing) if the location is unwritable.</summary>
    public bool TryEnsureDirectories(out string? error)
    {
        try
        {
            Directory.CreateDirectory(DataDirectory);
            Directory.CreateDirectory(BackupsDirectory);
            error = null;
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException or NotSupportedException)
        {
            error = ex.Message;
            return false;
        }
    }

    private static bool MarkerExists(string exeDir)
    {
        try
        {
            return File.Exists(Path.Combine(exeDir, PortableMarkerFile))
                || File.Exists(Path.Combine(exeDir, PortableMarkerFile + ".txt"));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            return false;
        }
    }
}
