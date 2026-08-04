using System.IO;
using SteamToolkit.Shared.Helpers;

namespace SteamToolkit.Steam;

/// <summary>
/// A resolved snapshot of where Steam lives.
/// <para>
/// V1 re-read the registry and hit the filesystem on every call, from a 2-second timer and
/// from every command - dozens of redundant lookups a second. More importantly, every service
/// resolved its own paths internally, which made none of them testable. Taking paths from a
/// snapshot is what allows the whole app to be pointed at a synthetic Steam tree so the
/// destructive code paths can be exercised without touching a real installation.
/// </para>
/// </summary>
public sealed record SteamPaths(
    string? InstallDir,
    string? ExePath,
    IReadOnlyList<string> Libraries)
{
    public bool IsInstalled => InstallDir is not null && ExePath is not null;

    public string? ConfigDir => InstallDir is null ? null : Path.Combine(InstallDir, "config");

    public string? UserDataDir => InstallDir is null ? null : Path.Combine(InstallDir, "userdata");

    public string? LogsDir => InstallDir is null ? null : Path.Combine(InstallDir, "logs");

    public string? SteamAppsDir => InstallDir is null ? null : Path.Combine(InstallDir, "steamapps");

    public string? CommonDir => InstallDir is null ? null : Path.Combine(InstallDir, "steamapps", "common");

    public string? ScreenshotsHint => UserDataDir;

    public string? ConfigFile => ConfigDir is null ? null : Path.Combine(ConfigDir, "config.vdf");

    public string? LoginUsersFile => ConfigDir is null ? null : Path.Combine(ConfigDir, "loginusers.vdf");

    /// <summary><c>steamapps</c> for each library, including the install directory's own.</summary>
    public IEnumerable<string> SteamAppsDirectories =>
        Libraries.Select(lib => Path.Combine(lib, "steamapps"));

    public static SteamPaths NotFound { get; } = new(null, null, Array.Empty<string>());

    /// <summary>Every library path plus the install directory, deduplicated.</summary>
    public IReadOnlyList<string> AllRoots
    {
        get
        {
            var roots = new List<string?>(Libraries.Count + 1) { InstallDir };
            roots.AddRange(Libraries);
            return PathUtil.Dedupe(roots);
        }
    }
}
