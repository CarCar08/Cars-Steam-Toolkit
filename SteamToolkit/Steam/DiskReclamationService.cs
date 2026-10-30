using System.IO;
using SteamToolkit.Shared.Diagnostics;
using SteamToolkit.Shared.Helpers;

namespace SteamToolkit.Steam;

/// <summary>How much care a cleanup target needs.</summary>
public enum RiskTier
{
    /// <summary>Regenerated automatically. Safe to select by default.</summary>
    Safe,

    /// <summary>Loses work or costs a re-download. Never selected by default.</summary>
    Caution
}

/// <summary>One cleanable location.</summary>
public sealed record CacheTarget(string Id, string Name, string Description, string Path, RiskTier Tier);

/// <summary>Measured size of a target, so the user sees the cost before deleting anything.</summary>
public sealed record TargetSize(CacheTarget Target, long Bytes, int FileCount, bool Exists, string? Problem)
{
    public bool HasContent => Exists && FileCount > 0;
}

/// <summary>A folder in <c>steamapps\common</c> that no installed game claims.</summary>
public sealed record OrphanFolder(string Path, string Name, long Bytes, DateTime LastModified, string Reason);

public sealed record CleanResult(int FilesDeleted, long BytesFreed, int Skipped, IReadOnlyList<string> Problems);

/// <summary>
/// Measures and clears Steam's regenerable caches, and finds leftover game folders.
/// <para>
/// V1's cleaner had a subtle but fatal defect: its <c>SafeEnumerateFiles</c> helper wrapped
/// <c>Directory.EnumerateFiles</c> in a try/catch, but that method is <b>lazy</b> - the catch
/// only guarded building the enumerable, never iterating it. The
/// <c>UnauthorizedAccessException</c> that actually occurs is thrown during the <c>foreach</c>,
/// escaped entirely, and aborted the whole clean at the first protected file. The manual walk
/// below catches per directory, so one unreadable folder costs one folder.
/// </para>
/// <para>
/// <b>Links inside a target are never followed.</b> A junction or symbolic link to a folder
/// (people link <c>shadercache</c> subfolders to another drive, and some tools link game
/// folders) points at data somewhere else, so the walk leaves it alone and reports it. Without
/// this, clearing a cache deleted the link target's files, and a link back to a parent folder
/// made the walk endless. A target that is itself a link is still cleared: that is the cache,
/// just stored elsewhere.
/// </para>
/// </summary>
public sealed class DiskReclamationService
{
    /// <summary>Folders under <c>steamapps\common</c> that are never games.</summary>
    private static readonly HashSet<string> NeverOrphans = new(StringComparer.OrdinalIgnoreCase)
    {
        "Steamworks Shared",
        "Steam Controller Configs",
        "SteamVR",
        "_CommonRedist",
        "Redistributables",
        "downloading",
        "temp"
    };

    /// <summary>A folder touched this recently is probably an in-progress download.</summary>
    private static readonly TimeSpan RecentlyModifiedGrace = TimeSpan.FromHours(24);

    private readonly ISteamPathProvider _paths;
    private readonly GamesLibraryService _library;

    public DiskReclamationService(ISteamPathProvider paths, GamesLibraryService library)
    {
        _paths = paths;
        _library = library;
    }

    /// <summary>Every cleanable target across every library.</summary>
    public IReadOnlyList<CacheTarget> GetTargets()
    {
        var paths = _paths.Current;
        if (!paths.IsInstalled) return Array.Empty<CacheTarget>();

        var install = paths.InstallDir!;
        var targets = new List<CacheTarget>
        {
            new("htmlcache", "Browser cache", "Cached pages and images for Steam's built-in browser. Rebuilds itself.",
                System.IO.Path.Combine(install, "config", "htmlcache"), RiskTier.Safe),

            new("httpcache", "HTTP cache", "Cached store artwork and metadata. Rebuilds itself.",
                System.IO.Path.Combine(install, "appcache", "httpcache"), RiskTier.Safe),

            new("logs", "Steam logs", "Diagnostic logs written by the Steam client.",
                System.IO.Path.Combine(install, "logs"), RiskTier.Safe),

            new("dumps", "Crash dumps", "Crash reports kept after Steam or a game has crashed.",
                System.IO.Path.Combine(install, "dumps"), RiskTier.Safe),

            new("depotcache", "Depot cache", "Leftover download manifests. Re-fetched when needed.",
                System.IO.Path.Combine(install, "depotcache"), RiskTier.Safe)
        };

        // Shader caches live per library, not just on the install drive - something V1's
        // cleaner missed entirely, so most of the reclaimable space was never offered.
        foreach (var library in paths.Libraries)
        {
            var label = InstalledGameDriveLabel(library);

            targets.Add(new CacheTarget(
                $"shadercache:{library}",
                $"Shader cache ({label})",
                "Compiled shaders for games on this drive. Rebuilt on next launch; first load may be slower.",
                System.IO.Path.Combine(library, "steamapps", "shadercache"),
                RiskTier.Safe));

            targets.Add(new CacheTarget(
                $"downloading:{library}",
                $"Partial downloads ({label})",
                "Incomplete download data. Removing this discards any download in progress on this drive.",
                System.IO.Path.Combine(library, "steamapps", "downloading"),
                RiskTier.Caution));
        }

        return targets;
    }

    /// <summary>Measures a target without modifying anything. Safe to run against a live install.</summary>
    public Task<TargetSize> MeasureAsync(CacheTarget target, CancellationToken cancellationToken = default) =>
        Task.Run(() =>
        {
            if (!Directory.Exists(target.Path))
            {
                return new TargetSize(target, 0, 0, Exists: false, Problem: null);
            }

            long bytes = 0;
            var files = 0;
            string? problem = null;

            foreach (var file in EnumerateFilesSafely(target.Path, p => problem ??= p))
            {
                cancellationToken.ThrowIfCancellationRequested();

                try
                {
                    bytes += new FileInfo(file).Length;
                    files++;
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    problem ??= ex.Message;
                }
            }

            return new TargetSize(target, bytes, files, Exists: true, problem);
        }, cancellationToken);

    public async Task<IReadOnlyList<TargetSize>> MeasureAllAsync(
        IEnumerable<CacheTarget> targets,
        IProgress<string>? progress = null,
        CancellationToken cancellationToken = default)
    {
        var results = new List<TargetSize>();

        foreach (var target in targets)
        {
            cancellationToken.ThrowIfCancellationRequested();
            progress?.Report($"Measuring {target.Name}...");
            results.Add(await MeasureAsync(target, cancellationToken).ConfigureAwait(false));
        }

        return results;
    }

    /// <summary>Deletes the contents of the given targets. Steam must already be stopped.</summary>
    public Task<CleanResult> CleanAsync(
        IEnumerable<CacheTarget> targets,
        IProgress<string>? progress = null,
        bool verbose = false,
        CancellationToken cancellationToken = default) =>
        Task.Run(() =>
        {
            var problems = new List<string>();
            var deleted = 0;
            var skipped = 0;
            long freed = 0;

            foreach (var target in targets)
            {
                cancellationToken.ThrowIfCancellationRequested();

                if (!Directory.Exists(target.Path))
                {
                    progress?.Report($"{target.Name}: nothing to clear.");
                    continue;
                }

                progress?.Report($"Clearing {target.Name}...");

                foreach (var file in EnumerateFilesSafely(target.Path, problems.Add,
                             link => problems.Add($"Left '{link}' alone: it links to a folder somewhere else.")))
                {
                    cancellationToken.ThrowIfCancellationRequested();

                    try
                    {
                        var size = new FileInfo(file).Length;
                        File.SetAttributes(file, FileAttributes.Normal);
                        File.Delete(file);

                        deleted++;
                        freed += size;

                        // Per-file logging is opt-in. V1 logged every file through a blocking
                        // dispatcher call, which froze the UI for the length of the clean.
                        if (verbose) progress?.Report($"  deleted {file}");
                    }
                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                    {
                        skipped++;
                        problems.Add($"Skipped '{file}': {ex.Message}");
                    }
                }

                RemoveEmptyDirectories(target.Path, problems);
                progress?.Report($"{target.Name}: done.");
            }

            return new CleanResult(deleted, freed, skipped, problems);
        }, cancellationToken);

    /// <summary>
    /// Finds folders in <c>steamapps\common</c> that no manifest claims. Compares against each
    /// manifest's <c>installdir</c> value across <b>all</b> libraries, since a folder on one
    /// drive can be claimed by a manifest on another.
    /// </summary>
    public Task<IReadOnlyList<OrphanFolder>> FindOrphansAsync(CancellationToken cancellationToken = default) =>
        Task.Run<IReadOnlyList<OrphanFolder>>(() =>
        {
            var paths = _paths.Current;
            if (!paths.IsInstalled) return Array.Empty<OrphanFolder>();

            var scan = _library.Scan(cancellationToken);

            // Claimed names come from the manifests, not from the folders themselves.
            var claimed = new HashSet<string>(
                scan.Games.Select(g => g.InstallDir),
                StringComparer.OrdinalIgnoreCase);

            var orphans = new List<OrphanFolder>();
            var cutoff = DateTime.Now - RecentlyModifiedGrace;

            foreach (var library in paths.Libraries)
            {
                cancellationToken.ThrowIfCancellationRequested();

                var common = System.IO.Path.Combine(library, "steamapps", "common");
                if (!Directory.Exists(common)) continue;

                string[] directories;
                try
                {
                    directories = Directory.GetDirectories(common);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    continue;
                }

                foreach (var directory in directories)
                {
                    cancellationToken.ThrowIfCancellationRequested();

                    var name = System.IO.Path.GetFileName(directory);

                    if (claimed.Contains(name)) continue;
                    if (NeverOrphans.Contains(name)) continue;

                    // A linked game folder points at data on another drive; whether to drop the
                    // link is a decision for Explorer, not a one-click Recycle Bin offer.
                    if (IsLink(directory)) continue;

                    DateTime modified;
                    try
                    {
                        modified = Directory.GetLastWriteTime(directory);
                    }
                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                    {
                        continue;
                    }

                    // Anything touched very recently is most likely an active download.
                    if (modified > cutoff) continue;

                    var bytes = DirectorySize(directory, cancellationToken);
                    orphans.Add(new OrphanFolder(
                        directory,
                        name,
                        bytes,
                        modified,
                        "No installed game claims this folder."));
                }
            }

            return orphans.OrderByDescending(o => o.Bytes).ToList();
        }, cancellationToken);

    /// <summary>
    /// Sends an orphan folder to the Recycle Bin rather than deleting it outright, so a wrong
    /// guess by the detector is always recoverable.
    /// </summary>
    public Task<OpResult> RecycleOrphanAsync(OrphanFolder orphan) =>
        Task.Run(() =>
        {
            // Refuse anything that is not actually inside a known library.
            var inLibrary = _paths.Current.Libraries.Any(
                lib => PathUtil.IsUnder(orphan.Path, System.IO.Path.Combine(lib, "steamapps", "common")));

            if (!inLibrary)
            {
                return OpResult.Failure($"Refused to remove '{orphan.Path}': it is not inside a Steam library.");
            }

            if (!Directory.Exists(orphan.Path))
            {
                return OpResult.Failure($"'{orphan.Name}' no longer exists.");
            }

            return Shared.Interop.RecycleBin.TrySend(orphan.Path, out var error)
                ? OpResult.Success($"Moved '{orphan.Name}' to the Recycle Bin ({FormatBytes(orphan.Bytes)}).")
                : OpResult.Failure($"Could not remove '{orphan.Name}': {error}");
        });

    /// <summary>
    /// Depth-first file walk with a try/catch per directory. This is the correct form of the
    /// helper V1 got wrong: because enumeration is lazy, the exception surfaces while iterating,
    /// so the guard has to sit around the iteration rather than around its construction.
    /// </summary>
    private static IEnumerable<string> EnumerateFilesSafely(string root, Action<string> onProblem, Action<string>? onLinkSkipped = null)
    {
        var pending = new Stack<string>();
        pending.Push(root);

        while (pending.Count > 0)
        {
            var current = pending.Pop();

            string[] files;
            try
            {
                files = Directory.GetFiles(current);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                onProblem($"Skipped '{current}': {ex.Message}");
                continue;
            }

            foreach (var file in files) yield return file;

            try
            {
                foreach (var directory in new DirectoryInfo(current).GetDirectories())
                {
                    // Attributes come from the directory listing itself, so this costs no extra I/O.
                    if (directory.Attributes.HasFlag(FileAttributes.ReparsePoint))
                    {
                        onLinkSkipped?.Invoke(directory.FullName);
                        continue;
                    }

                    pending.Push(directory.FullName);
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                onProblem($"Skipped '{current}': {ex.Message}");
            }
        }
    }

    /// <summary>
    /// Removes directories left empty, deepest first. Depth is measured by separator count -
    /// V1 sorted by string <em>length</em>, so a long shallow path was processed before a short
    /// deep one and pruning was left incomplete.
    /// </summary>
    private static void RemoveEmptyDirectories(string root, List<string> problems)
    {
        List<string> directories;
        try
        {
            // Skipping reparse points keeps the walk out of linked folders and leaves the links
            // themselves in place. Hidden and system folders are still visited (the default
            // EnumerationOptions would skip them).
            var options = new EnumerationOptions
            {
                RecurseSubdirectories = true,
                AttributesToSkip = FileAttributes.ReparsePoint,
                IgnoreInaccessible = true
            };

            directories = Directory.GetDirectories(root, "*", options)
                .OrderByDescending(PathUtil.Depth)
                .ToList();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            problems.Add($"Could not enumerate '{root}': {ex.Message}");
            return;
        }

        foreach (var directory in directories)
        {
            try
            {
                if (Directory.Exists(directory) && Directory.GetFileSystemEntries(directory).Length == 0)
                {
                    Directory.Delete(directory);
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                problems.Add($"Could not remove empty folder '{directory}': {ex.Message}");
            }
        }
    }

    private static long DirectorySize(string path, CancellationToken cancellationToken)
    {
        long total = 0;

        foreach (var file in EnumerateFilesSafely(path, _ => { }))
        {
            cancellationToken.ThrowIfCancellationRequested();

            try
            {
                total += new FileInfo(file).Length;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // A file we cannot measure simply does not contribute.
            }
        }

        return total;
    }

    private static bool IsLink(string directory)
    {
        try
        {
            return File.GetAttributes(directory).HasFlag(FileAttributes.ReparsePoint);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Unreadable: treat as a link so it is never offered for removal.
            return true;
        }
    }

    /// <summary>Upper-cased so library paths written in mixed casing all display consistently.</summary>
    private static string InstalledGameDriveLabel(string path)
    {
        var root = System.IO.Path.GetPathRoot(path);
        if (string.IsNullOrEmpty(root)) return path;

        return root.TrimEnd(System.IO.Path.DirectorySeparatorChar).ToUpperInvariant();
    }

    public static string FormatBytes(long bytes)
    {
        string[] units = ["B", "KB", "MB", "GB", "TB"];
        double value = bytes;
        var unit = 0;

        while (value >= 1024 && unit < units.Length - 1)
        {
            value /= 1024;
            unit++;
        }

        return unit == 0
            ? $"{bytes} {units[unit]}"
            : $"{value:0.##} {units[unit]}";
    }
}
