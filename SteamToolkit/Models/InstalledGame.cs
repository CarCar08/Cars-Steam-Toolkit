namespace SteamToolkit.Models;

public sealed record InstalledGame(
    string AppId,
    string Name,
    string InstallDir,
    long SizeOnDisk,
    string LibraryPath,
    DateTime? LastPlayed = null)
{
    /// <summary>
    /// Full path to the game's install folder: {LibraryPath}\steamapps\common\{InstallDir}
    /// </summary>
    public string FullInstallPath => System.IO.Path.Combine(LibraryPath, "steamapps", "common", InstallDir);

    /// <summary>"Never" when the manifest's LastPlayed epoch is 0/missing, else a short local date/time.</summary>
    public string LastPlayedDisplay => LastPlayed.HasValue ? LastPlayed.Value.ToString("g") : "Never";
}
