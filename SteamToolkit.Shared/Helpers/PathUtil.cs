using System.IO;

namespace SteamToolkit.Shared.Helpers;

/// <summary>
/// Path normalisation and comparison.
/// <para>
/// V1 deduplicated Steam library folders with a raw <c>List.Contains(..., OrdinalIgnoreCase)</c>
/// on unnormalised strings. Real machines hand back the same directory spelled differently -
/// the registry may report <c>c:/program files (x86)/steam</c> in HKCU and
/// <c>C:\program files (x86)\steam</c> in HKLM - so the same library was counted twice and
/// every disk total was inflated.
/// </para>
/// </summary>
public static class PathUtil
{
    /// <summary>
    /// Canonical form for comparison: absolute, forward slashes converted, no trailing
    /// separator (except for a drive root like <c>C:\</c>, where it is required).
    /// Returns the input unchanged if it cannot be resolved.
    /// </summary>
    public static string Normalize(string? path)
    {
        if (string.IsNullOrWhiteSpace(path)) return string.Empty;

        try
        {
            var full = Path.GetFullPath(path.Trim());

            // Keep the trailing separator only for a bare drive root ("C:\"), where removing
            // it would change the meaning to "the current directory on drive C".
            if (full.Length > 3 || !full.EndsWith(Path.DirectorySeparatorChar))
            {
                full = full.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            }

            return full;
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException or IOException or System.Security.SecurityException)
        {
            return path.Trim();
        }
    }

    /// <summary>
    /// <see cref="Normalize"/> plus the spelling the folders really have on disk, for showing a
    /// path to a person. Steam writes its own location in lower case
    /// (<c>c:/program files (x86)/steam</c>), which is correct to Windows but looks wrong on screen.
    /// A part that cannot be looked up keeps the spelling it was given, so this never fails and
    /// never changes which location the path names.
    /// </summary>
    public static string WithDiskCasing(string? path)
    {
        var normalized = Normalize(path);
        var root = Path.GetPathRoot(normalized);
        if (string.IsNullOrEmpty(root) || root.StartsWith(@"\\", StringComparison.Ordinal)) return normalized;

        var current = char.ToUpperInvariant(root[0]) + root[1..];
        var rest = normalized[root.Length..];
        if (rest.Length == 0) return current;

        foreach (var part in rest.Split(Path.DirectorySeparatorChar))
        {
            var spelled = part;
            try
            {
                var found = Directory.EnumerateFileSystemEntries(current, part).FirstOrDefault();
                var name = found is null ? null : Path.GetFileName(found);
                // Only accept a match that differs in case alone (a short 8.3 name would not).
                if (name is not null && string.Equals(name, part, StringComparison.OrdinalIgnoreCase)) spelled = name;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or System.Security.SecurityException)
            {
                // Keep the spelling we were given.
            }

            current = Path.Combine(current, spelled);
        }

        return current;
    }

    /// <summary>True when both strings name the same location, ignoring separator and case differences.</summary>
    public static bool AreSame(string? a, string? b) =>
        string.Equals(Normalize(a), Normalize(b), StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Deduplicates a sequence of paths by normalised form, preserving first-seen order and
    /// returning the original (un-normalised) spelling of the first occurrence.
    /// </summary>
    public static List<string> Dedupe(IEnumerable<string?> paths)
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var result = new List<string>();

        foreach (var path in paths)
        {
            if (string.IsNullOrWhiteSpace(path)) continue;

            var normalized = Normalize(path);
            if (normalized.Length == 0) continue;

            if (seen.Add(normalized))
            {
                result.Add(normalized);
            }
        }

        return result;
    }

    /// <summary>
    /// True when <paramref name="candidate"/> resolves to <paramref name="root"/> or somewhere
    /// beneath it. Used as the zip-slip guard when extracting backups, and to decide whether a
    /// running executable lives inside a directory that is about to be deleted.
    /// </summary>
    public static bool IsUnder(string? candidate, string? root)
    {
        var normalizedRoot = Normalize(root);
        var normalizedCandidate = Normalize(candidate);

        if (normalizedRoot.Length == 0 || normalizedCandidate.Length == 0) return false;

        if (string.Equals(normalizedRoot, normalizedCandidate, StringComparison.OrdinalIgnoreCase)) return true;

        // Compare with an explicit separator so "C:\Foo" does not appear to contain "C:\FooBar".
        var prefix = normalizedRoot.EndsWith(Path.DirectorySeparatorChar)
            ? normalizedRoot
            : normalizedRoot + Path.DirectorySeparatorChar;

        return normalizedCandidate.StartsWith(prefix, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// How many directory levels deep a path sits. Used to delete directories deepest-first
    /// when pruning empty folders - V1 approximated this by sorting on string *length*, so
    /// <c>C:\a\bbbbbbbbbb</c> sorted before the genuinely deeper <c>C:\a\b\c</c>.
    /// </summary>
    public static int Depth(string? path)
    {
        var normalized = Normalize(path);
        if (normalized.Length == 0) return 0;

        var count = 0;
        foreach (var c in normalized)
        {
            if (c == Path.DirectorySeparatorChar || c == Path.AltDirectorySeparatorChar) count++;
        }

        return count;
    }
}
