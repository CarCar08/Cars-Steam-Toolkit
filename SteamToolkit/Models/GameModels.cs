using System.IO;

namespace SteamToolkit.Models;

/// <summary>A game installed in a Steam library, read from its <c>appmanifest_*.acf</c>.</summary>
public sealed record InstalledGame(
    string AppId,
    string Name,
    string InstallDir,
    long SizeOnDisk,
    string LibraryPath,
    DateTime? LastPlayed,
    long StateFlags,
    long BytesDownloaded,
    long BytesToDownload)
{
    public string FullInstallPath => Path.Combine(LibraryPath, "steamapps", "common", InstallDir);

    /// <summary>
    /// Steam sets StateFlags bit 2 (StateFullyInstalled) once a game is complete.
    /// <para>
    /// <c>BytesToDownload</c> is NOT zero for an installed game - Steam leaves it holding the
    /// size of the last download, with <c>BytesDownloaded</c> matching it. Requiring it to be
    /// zero therefore reported nearly every installed game as "Incomplete". What actually
    /// indicates completion is that nothing is left to fetch.
    /// </para>
    /// </summary>
    public bool IsFullyInstalled =>
        (StateFlags & 4) != 0 && (BytesToDownload == 0 || BytesDownloaded >= BytesToDownload);

    public bool IsDownloading => BytesToDownload > 0 && BytesDownloaded < BytesToDownload;

    public double DownloadProgress =>
        BytesToDownload > 0 ? Math.Clamp((double)BytesDownloaded / BytesToDownload, 0, 1) : 1;

    public string LastPlayedDisplay => LastPlayed is null ? "Never" : LastPlayed.Value.ToString("d MMM yyyy");

    public string StatusDisplay => IsDownloading
        ? $"Downloading {DownloadProgress:P0}"
        : IsFullyInstalled ? "Installed" : "Incomplete";

    /// <summary>
    /// Sort key for the Last Played column.
    /// <para>
    /// A DataGrid column bound to <see cref="LastPlayedDisplay"/> sorts the formatted string, so
    /// "1 Apr 2019" lands before "2 Jan 2024" and "Never" falls somewhere in the middle. Sorting
    /// on this instead keeps chronological order, with never-played games last.
    /// </para>
    /// </summary>
    public DateTime LastPlayedSortKey => LastPlayed ?? DateTime.MinValue;

    /// <summary>
    /// Sort key for the Status column, for the same reason: alphabetical order on the display
    /// string would put "Downloading" before "Installed" before "Incomplete", which is arbitrary.
    /// Ranks by how much attention the game needs.
    /// </summary>
    public int StatusRank => IsDownloading ? 0 : IsFullyInstalled ? 2 : 1;

    /// <summary>Drive letter this game sits on, for the per-drive breakdown.</summary>
    public string DriveLabel => DriveLabelFor(LibraryPath);

    /// <summary>
    /// Drive letter for a path, always upper-cased. The registry and libraryfolders.vdf report
    /// paths in whatever casing they were written with, so without this the same UI shows "c:"
    /// for one library and "D:" for another.
    /// </summary>
    internal static string DriveLabelFor(string path)
    {
        var root = Path.GetPathRoot(path);
        if (string.IsNullOrEmpty(root)) return path;

        return root.TrimEnd(Path.DirectorySeparatorChar).ToUpperInvariant();
    }
}

/// <summary>One Steam library folder and the games in it.</summary>
public sealed record LibraryFolder(string Path, IReadOnlyList<InstalledGame> Games)
{
    public long TotalSizeOnDisk => Games.Sum(g => g.SizeOnDisk);
    public int GameCount => Games.Count;
    public string DriveLabel => InstalledGame.DriveLabelFor(Path);
}

/// <summary>Steam-tracked usage on a drive, against that drive's real capacity.</summary>
public sealed record DriveUsageInfo(string DriveLabel, long SteamUsedBytes, long DriveTotalBytes, long DriveFreeBytes)
{
    public double SteamUsedFraction =>
        DriveTotalBytes > 0 ? Math.Clamp((double)SteamUsedBytes / DriveTotalBytes, 0, 1) : 0;

    /// <summary>Everything else on the drive, so the bar can show Steam vs other vs free.</summary>
    public double OtherUsedFraction
    {
        get
        {
            if (DriveTotalBytes <= 0) return 0;
            var otherBytes = DriveTotalBytes - DriveFreeBytes - SteamUsedBytes;
            return Math.Clamp((double)otherBytes / DriveTotalBytes, 0, 1);
        }
    }

    public double FreeFraction =>
        DriveTotalBytes > 0 ? Math.Clamp((double)DriveFreeBytes / DriveTotalBytes, 0, 1) : 0;
}

/// <summary>
/// Result of scanning every library. <see cref="Problems"/> is the fix for V1's worst silent
/// failure: a manifest that would not parse made the game disappear from the UI with no
/// message at all, so the app confidently reported fewer games than were installed.
/// </summary>
public sealed record LibraryScanResult(
    IReadOnlyList<InstalledGame> Games,
    IReadOnlyList<LibraryFolder> Libraries,
    IReadOnlyList<DriveUsageInfo> Drives,
    IReadOnlyList<string> Problems)
{
    public long TotalSize => Games.Sum(g => g.SizeOnDisk);
    public int TotalGames => Games.Count;

    public static LibraryScanResult Empty { get; } = new(
        Array.Empty<InstalledGame>(),
        Array.Empty<LibraryFolder>(),
        Array.Empty<DriveUsageInfo>(),
        Array.Empty<string>());
}
