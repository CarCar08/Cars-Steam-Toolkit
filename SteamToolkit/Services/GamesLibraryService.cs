using System.IO;
using SteamToolkit.Models;

namespace SteamToolkit.Services;

/// <summary>
/// Combines library-folder discovery with per-library appmanifest_*.acf enumeration to
/// produce the full list of installed games and per-library aggregate sizes.
/// </summary>
public sealed class GamesLibraryService
{
    private readonly SteamPathService _pathService;

    public GamesLibraryService(SteamPathService pathService)
    {
        _pathService = pathService;
    }

    public Task<List<InstalledGame>> GetInstalledGamesAsync() => Task.Run(GetInstalledGames);

    public List<InstalledGame> GetInstalledGames()
    {
        var games = new List<InstalledGame>();
        foreach (var libraryPath in _pathService.GetAllLibraryPaths())
        {
            var steamAppsDir = Path.Combine(libraryPath, "steamapps");
            if (!Directory.Exists(steamAppsDir)) continue;

            string[] manifestFiles;
            try
            {
                manifestFiles = Directory.GetFiles(steamAppsDir, "appmanifest_*.acf");
            }
            catch
            {
                continue;
            }

            foreach (var manifestFile in manifestFiles)
            {
                var game = TryParseManifest(manifestFile, libraryPath);
                if (game is not null) games.Add(game);
            }
        }

        return games;
    }

    public Task<List<LibraryFolder>> GetLibraryFoldersAsync() => Task.Run(() =>
    {
        var games = GetInstalledGames();
        return games
            .GroupBy(g => g.LibraryPath, StringComparer.OrdinalIgnoreCase)
            .Select(grp => new LibraryFolder(grp.Key, grp.ToList()))
            .OrderByDescending(lf => lf.TotalSizeOnDisk)
            .ToList();
    });

    private static InstalledGame? TryParseManifest(string manifestPath, string libraryPath)
    {
        try
        {
            var root = VdfParser.ParseFile(manifestPath);
            var state = root.Key.Equals("AppState", StringComparison.OrdinalIgnoreCase) ? root : root.Get("AppState");
            if (state is null) return null;

            var appId = state.GetString("appid") ?? "0";
            var name = state.GetString("name") ?? "(unknown)";
            var installDir = state.GetString("installdir") ?? name;
            var sizeStr = state.GetString("SizeOnDisk") ?? "0";
            long.TryParse(sizeStr, out var size);

            DateTime? lastPlayed = null;
            var lastPlayedStr = state.GetString("LastPlayed") ?? "0";
            if (long.TryParse(lastPlayedStr, out var epochSeconds) && epochSeconds > 0)
            {
                lastPlayed = DateTimeOffset.FromUnixTimeSeconds(epochSeconds).LocalDateTime;
            }

            return new InstalledGame(appId, name, installDir, size, libraryPath, lastPlayed);
        }
        catch
        {
            return null;
        }
    }
}
