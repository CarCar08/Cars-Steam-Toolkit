using System.IO;
using SteamToolkit.Shared.Diagnostics;
using SteamToolkit.Shared.Vdf;

namespace SteamToolkit.Steam;

/// <summary>How usable a library listed in <c>libraryfolders.vdf</c> currently is.</summary>
public enum SteamLibraryStatus
{
    /// <summary>Folder exists, has a steamapps directory, and holds at least one game.</summary>
    Ok,

    /// <summary>Folder exists and is a valid library, but no games are installed in it.</summary>
    Empty,

    /// <summary>Listed in Steam's config but not present on disk - a stale entry or an offline drive.</summary>
    Missing,

    /// <summary>Present but could not be inspected, e.g. permissions.</summary>
    Unreadable
}

/// <summary>One entry from the <c>libraryfolders</c> block.</summary>
public sealed record SteamLibraryEntry(
    string Key,
    string Path,
    long DeclaredSize,
    int AppCount,
    SteamLibraryStatus Status)
{
    /// <summary>Only stale entries may be removed. An offline-but-real drive must not be cleaned up.</summary>
    public bool IsRemovable => Status == SteamLibraryStatus.Missing;

    public string StatusText => Status switch
    {
        SteamLibraryStatus.Ok => AppCount == 1 ? "1 game" : $"{AppCount} games",
        SteamLibraryStatus.Empty => "No games installed",
        SteamLibraryStatus.Missing => "Not found on disk",
        _ => "Could not be read"
    };
}

/// <summary>
/// Reads and cleans up Steam's library list.
///
/// <para><b>Steam keeps two copies.</b> <c>config\libraryfolders.vdf</c> and
/// <c>steamapps\libraryfolders.vdf</c> were verified byte-identical on this machine (same SHA-256,
/// same length), and Steam resyncs them. Editing one alone means the removed entry reappears, so
/// every write here updates every copy that exists.</para>
///
/// <para><b>Why this exists.</b> A drive that gets re-lettered leaves its old entry behind forever:
/// the same physical disk appeared as both <c>E:\SteamLibrary</c> and <c>A:\SteamLibrary</c>, and
/// Steam offers no way to drop the dead one once the letter is gone.</para>
/// </summary>
public sealed class LibraryFoldersEditor
{
    private const string RootKey = "libraryfolders";

    private readonly Func<bool> _isSteamRunning;

    public LibraryFoldersEditor(Func<bool> isSteamRunning)
    {
        _isSteamRunning = isSteamRunning ?? throw new ArgumentNullException(nameof(isSteamRunning));
    }

    /// <summary>Every copy of the file that exists, in the order they should be written.</summary>
    public static IReadOnlyList<string> ManifestPaths(SteamPaths paths)
    {
        ArgumentNullException.ThrowIfNull(paths);

        var candidates = new List<string>(2);
        if (paths.ConfigDir is not null) candidates.Add(Path.Combine(paths.ConfigDir, "libraryfolders.vdf"));
        if (paths.SteamAppsDir is not null) candidates.Add(Path.Combine(paths.SteamAppsDir, "libraryfolders.vdf"));

        return candidates.Where(File.Exists).ToList();
    }

    /// <summary>Lists every library Steam knows about, with its live status.</summary>
    public OpResult<IReadOnlyList<SteamLibraryEntry>> Scan(SteamPaths paths)
    {
        var files = ManifestPaths(paths);
        if (files.Count == 0)
        {
            return OpResult<IReadOnlyList<SteamLibraryEntry>>.Failure("No libraryfolders.vdf was found.");
        }

        try
        {
            var parsed = VdfParser.TryParseFile(files[0], out var error);
            if (parsed is null)
            {
                return OpResult<IReadOnlyList<SteamLibraryEntry>>.Failure(error ?? $"Could not parse '{files[0]}'.");
            }

            var entries = ReadEntries(parsed).Select(WithLiveStatus).ToList();
            return OpResult<IReadOnlyList<SteamLibraryEntry>>.Success(entries, $"Found {entries.Count} librar{(entries.Count == 1 ? "y" : "ies")}.");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or VdfParseException)
        {
            return OpResult<IReadOnlyList<SteamLibraryEntry>>.FromException(ex, "Could not read Steam's library list");
        }
    }

    /// <summary>
    /// Drops a stale entry from every copy of the file.
    ///
    /// <para>Refuses when Steam is running - Steam rewrites these files on exit and would simply
    /// restore what was removed - and refuses when the folder actually exists, because a
    /// disconnected-but-real drive is not stale.</para>
    ///
    /// <para>The caller is expected to have taken a backup first; <c>BackupService</c> already
    /// archives both copies.</para>
    /// </summary>
    public OpResult RemoveLibrary(SteamPaths paths, string libraryPath)
    {
        if (string.IsNullOrWhiteSpace(libraryPath))
        {
            return OpResult.Failure("No library was selected.");
        }

        if (_isSteamRunning())
        {
            return OpResult.Failure("Close Steam first - it rewrites libraryfolders.vdf on exit and would undo this.");
        }

        if (Directory.Exists(libraryPath))
        {
            return OpResult.Failure($"'{libraryPath}' exists on disk, so it is not a stale entry. Remove it from Steam's own Storage Manager instead.");
        }

        var files = ManifestPaths(paths);
        if (files.Count == 0)
        {
            return OpResult.Failure("No libraryfolders.vdf was found.");
        }

        // Rewrite every copy in memory first. If any one fails, nothing is written at all -
        // a half-applied edit across the two copies is worse than no edit.
        var pending = new List<(string Path, string Text)>(files.Count);

        foreach (var file in files)
        {
            string original;
            try
            {
                original = File.ReadAllText(file);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                return OpResult.FromException(ex, $"Could not read '{file}'");
            }

            var edited = RemoveFromText(original, libraryPath);
            if (!edited.Ok || edited.Value is null) return edited.AsUntyped();

            pending.Add((file, edited.Value));
        }

        foreach (var (file, text) in pending)
        {
            try
            {
                File.WriteAllText(file, text);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                return OpResult.FromException(ex, $"Could not write '{file}'. Restore from the backup taken before this ran");
            }
        }

        var copies = pending.Count == 1 ? "1 file" : $"{pending.Count} files";
        return OpResult.Success($"Removed '{libraryPath}' from Steam's library list ({copies} updated). Restart Steam to pick up the change.");
    }

    /// <summary>
    /// The testable core: removes one library block from VDF text and renumbers what remains.
    ///
    /// <para>Steam names entries <c>"0"</c>, <c>"1"</c>, <c>"2"</c>… contiguously. Leaving a hole
    /// risks Steam stopping its enumeration at the gap, so survivors are renumbered. Every edit is
    /// a byte-range splice, then the result is re-parsed and checked against what was intended
    /// before it is handed back.</para>
    /// </summary>
    public static OpResult<string> RemoveFromText(string sourceText, string libraryPath)
    {
        VdfDocument document;
        try
        {
            document = VdfParser.Parse(sourceText);
        }
        catch (VdfParseException ex)
        {
            return OpResult<string>.FromException(ex, "libraryfolders.vdf could not be parsed");
        }

        var root = document.Find(RootKey);
        if (root is null)
        {
            return OpResult<string>.Failure($"No '{RootKey}' block was found.");
        }

        var before = ReadEntries(document).ToList();
        var target = before.FirstOrDefault(e => SamePath(e.Path, libraryPath));
        if (target is null)
        {
            return OpResult<string>.Failure($"'{libraryPath}' is not listed in libraryfolders.vdf.");
        }

        if (before.Count <= 1)
        {
            return OpResult<string>.Failure("This is the only library listed; removing it would leave Steam with none.");
        }

        var node = root.Children.FirstOrDefault(c => c.Key == target.Key);
        if (node is null)
        {
            return OpResult<string>.Failure($"Entry '{target.Key}' could not be located in the source text.");
        }

        var text = VdfWriter.RemoveEntry(document, node);

        // Renumber by re-parsing between edits: each splice invalidates every span after it, and
        // the entry count is single digit, so correctness beats cleverness here.
        for (var guard = 0; guard < 64; guard++)
        {
            var pass = VdfParser.Parse(text);
            var block = pass.Find(RootKey);
            if (block is null) return OpResult<string>.Failure("The libraryfolders block vanished during renumbering.");

            var mismatch = block.Children
                .Select((child, index) => (child, index))
                .FirstOrDefault(pair => pair.child.Key != pair.index.ToString(System.Globalization.CultureInfo.InvariantCulture));

            if (mismatch.child is null) break;

            text = VdfWriter.ReplaceKey(pass, mismatch.child, mismatch.index.ToString(System.Globalization.CultureInfo.InvariantCulture));
        }

        // Verify rather than assume: the file being edited is Steam's.
        var verification = Verify(text, before, target);
        return verification.Ok
            ? OpResult<string>.Success(text, verification.Message)
            : OpResult<string>.Failure(verification.Message);
    }

    /// <summary>Confirms the edit did exactly what was intended and nothing more.</summary>
    private static OpResult Verify(string text, IReadOnlyList<SteamLibraryEntry> before, SteamLibraryEntry removed)
    {
        VdfDocument document;
        try
        {
            document = VdfParser.Parse(text);
        }
        catch (VdfParseException ex)
        {
            return OpResult.FromException(ex, "The edited file no longer parses");
        }

        var after = ReadEntries(document).ToList();

        if (after.Count != before.Count - 1)
        {
            return OpResult.Failure($"Expected {before.Count - 1} entries after removal but found {after.Count}.");
        }

        for (var i = 0; i < after.Count; i++)
        {
            var expected = i.ToString(System.Globalization.CultureInfo.InvariantCulture);
            if (after[i].Key != expected)
            {
                return OpResult.Failure($"Entry {i} is named '{after[i].Key}' after renumbering, expected '{expected}'.");
            }
        }

        var expectedPaths = before.Where(e => !SamePath(e.Path, removed.Path)).Select(e => e.Path).ToList();
        var actualPaths = after.Select(e => e.Path).ToList();

        if (!expectedPaths.SequenceEqual(actualPaths, StringComparer.OrdinalIgnoreCase))
        {
            return OpResult.Failure("The surviving library paths do not match what was expected.");
        }

        return OpResult.Success($"Removed '{removed.Path}'; {after.Count} librar{(after.Count == 1 ? "y" : "ies")} remain.");
    }

    /// <summary>Entries in document order. Anything without a <c>path</c> is not a library.</summary>
    private static IEnumerable<SteamLibraryEntry> ReadEntries(VdfDocument document)
    {
        var root = document.Find(RootKey);
        if (root is null) yield break;

        foreach (var child in root.Children)
        {
            if (child.IsLeaf) continue;

            var path = child.GetString("path");
            if (string.IsNullOrWhiteSpace(path)) continue;

            var apps = child.Get("apps");
            var appCount = apps?.Children.Count ?? 0;

            yield return new SteamLibraryEntry(
                child.Key,
                path,
                child.GetInt64("totalsize"),
                appCount,
                SteamLibraryStatus.Ok);
        }
    }

    /// <summary>Replaces the placeholder status with what the filesystem actually says.</summary>
    private static SteamLibraryEntry WithLiveStatus(SteamLibraryEntry entry)
    {
        try
        {
            if (!Directory.Exists(entry.Path))
            {
                return entry with { Status = SteamLibraryStatus.Missing };
            }

            return entry with { Status = entry.AppCount == 0 ? SteamLibraryStatus.Empty : SteamLibraryStatus.Ok };
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            return entry with { Status = SteamLibraryStatus.Unreadable };
        }
    }

    /// <summary>Path equality that tolerates trailing separators and case.</summary>
    private static bool SamePath(string left, string right) =>
        string.Equals(
            left.TrimEnd('\\', '/'),
            right.TrimEnd('\\', '/'),
            StringComparison.OrdinalIgnoreCase);
}
