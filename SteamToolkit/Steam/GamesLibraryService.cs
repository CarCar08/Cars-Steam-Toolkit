using System.IO;
using SteamToolkit.Models;
using SteamToolkit.Shared.Vdf;

namespace SteamToolkit.Steam;

/// <summary>
/// Reads installed games from every Steam library.
/// <para>
/// V1 wrapped manifest parsing in a bare <c>catch { return null; }</c>, so an unreadable
/// <c>appmanifest</c> silently removed a game from the list; the user saw "42 games" while 45
/// were installed and nothing indicated a problem. Every failure here is collected into
/// <see cref="LibraryScanResult.Problems"/> and surfaced.
/// </para>
/// </summary>
public sealed class GamesLibraryService
{
    private readonly ISteamPathProvider _paths;

    public GamesLibraryService(ISteamPathProvider paths)
    {
        _paths = paths;
    }

    public Task<LibraryScanResult> ScanAsync(CancellationToken cancellationToken = default) =>
        Task.Run(() => Scan(cancellationToken), cancellationToken);

    public LibraryScanResult Scan(CancellationToken cancellationToken = default)
    {
        var paths = _paths.Current;
        if (!paths.IsInstalled) return LibraryScanResult.Empty;

        var problems = new List<string>(_paths.Diagnostics);
        var libraries = new List<LibraryFolder>();
        var allGames = new List<InstalledGame>();

        // An app id can legitimately appear in two libraries (a leftover manifest after a
        // move). Counting it twice would inflate the totals, so first sighting wins.
        var seenAppIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var library in paths.Libraries)
        {
            cancellationToken.ThrowIfCancellationRequested();

            var steamApps = Path.Combine(library, "steamapps");
            string[] manifests;

            try
            {
                manifests = Directory.GetFiles(steamApps, "appmanifest_*.acf");
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                problems.Add($"Could not read '{steamApps}': {ex.Message}");
                continue;
            }

            var games = new List<InstalledGame>(manifests.Length);

            foreach (var manifest in manifests)
            {
                cancellationToken.ThrowIfCancellationRequested();

                var game = ParseManifest(manifest, library, problems);
                if (game is null) continue;

                if (!seenAppIds.Add(game.AppId))
                {
                    problems.Add($"'{game.Name}' (app {game.AppId}) is listed in more than one library; counted once.");
                    continue;
                }

                games.Add(game);
            }

            libraries.Add(new LibraryFolder(library, games));
            allGames.AddRange(games);
        }

        return new LibraryScanResult(
            allGames.OrderByDescending(g => g.SizeOnDisk).ToList(),
            libraries,
            BuildDriveUsage(libraries, problems),
            problems);
    }

    private static InstalledGame? ParseManifest(string manifestPath, string libraryPath, List<string> problems)
    {
        var document = VdfParser.TryParseFile(manifestPath, out var error);
        if (document is null)
        {
            problems.Add($"Could not read '{Path.GetFileName(manifestPath)}': {error}");
            return null;
        }

        var state = document.Root;
        if (state is null)
        {
            problems.Add($"'{Path.GetFileName(manifestPath)}' is empty.");
            return null;
        }

        var appId = state.GetString("appid");
        var installDir = state.GetString("installdir");

        if (string.IsNullOrWhiteSpace(appId) || string.IsNullOrWhiteSpace(installDir))
        {
            problems.Add($"'{Path.GetFileName(manifestPath)}' is missing an appid or installdir.");
            return null;
        }

        var name = state.GetString("name");
        if (string.IsNullOrWhiteSpace(name)) name = installDir;

        return new InstalledGame(
            AppId: appId,
            Name: name,
            InstallDir: installDir,
            SizeOnDisk: state.GetInt64("SizeOnDisk"),
            LibraryPath: libraryPath,
            LastPlayed: FromUnixSeconds(state.GetInt64("LastPlayed")),
            StateFlags: state.GetInt64("StateFlags"),
            BytesDownloaded: state.GetInt64("BytesDownloaded"),
            BytesToDownload: state.GetInt64("BytesToDownload"));
    }

    /// <summary>Steam stores 0 for "never played"; that must read as null, not 1970.</summary>
    private static DateTime? FromUnixSeconds(long seconds)
    {
        if (seconds <= 0) return null;

        try
        {
            return DateTimeOffset.FromUnixTimeSeconds(seconds).LocalDateTime;
        }
        catch (ArgumentOutOfRangeException)
        {
            return null;
        }
    }

    private static List<DriveUsageInfo> BuildDriveUsage(IEnumerable<LibraryFolder> libraries, List<string> problems)
    {
        var byDrive = libraries
            .GroupBy(l => l.DriveLabel, StringComparer.OrdinalIgnoreCase)
            .Select(g => (Drive: g.Key, Used: g.Sum(l => l.TotalSizeOnDisk)));

        var result = new List<DriveUsageInfo>();

        foreach (var (drive, used) in byDrive)
        {
            try
            {
                var info = new DriveInfo(drive);
                result.Add(info.IsReady
                    ? new DriveUsageInfo(drive, used, info.TotalSize, info.AvailableFreeSpace)
                    : new DriveUsageInfo(drive, used, 0, 0));
            }
            catch (Exception ex) when (ex is ArgumentException or IOException or UnauthorizedAccessException)
            {
                problems.Add($"Could not read drive information for '{drive}': {ex.Message}");
                result.Add(new DriveUsageInfo(drive, used, 0, 0));
            }
        }

        return result.OrderBy(d => d.DriveLabel, StringComparer.OrdinalIgnoreCase).ToList();
    }
}
