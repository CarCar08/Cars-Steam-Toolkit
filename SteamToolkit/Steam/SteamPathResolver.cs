using System.IO;
using Microsoft.Win32;
using SteamToolkit.Shared.Helpers;
using SteamToolkit.Shared.Vdf;

namespace SteamToolkit.Steam;

/// <summary>Supplies a <see cref="SteamPaths"/> snapshot. Swappable so tests can point at a fixture tree.</summary>
public interface ISteamPathProvider
{
    /// <summary>The cached snapshot, resolving on first use.</summary>
    SteamPaths Current { get; }

    /// <summary>Discards the cache and resolves again.</summary>
    SteamPaths Refresh();

    /// <summary>Non-fatal problems encountered while resolving, for the activity log.</summary>
    IReadOnlyList<string> Diagnostics { get; }
}

/// <summary>
/// Locates Steam from the registry and parses its library folders.
/// <para>Three V1 defects are fixed here:</para>
/// <list type="bullet">
/// <item>Only <c>HKCU\Software\Valve\Steam</c> was consulted, so a machine-wide install made
/// by another user reported "Steam not found". HKLM and the default install location are now
/// tried as fallbacks.</item>
/// <item>The pre-2021 <c>libraryfolders.vdf</c> layout stores each entry as a leaf
/// (<c>"1" "D:\\SteamLibrary"</c>) rather than a block with a <c>path</c> child. V1 asked only
/// for the child and silently dropped every library on older installs.</item>
/// <item>Deduplication compared raw strings, so <c>C:\Steam</c> and <c>c:/steam/</c> counted as
/// two libraries and every disk total was inflated.</item>
/// </list>
/// </summary>
public sealed class SteamPathResolver : ISteamPathProvider
{
    private const string HkcuSteamKey = @"Software\Valve\Steam";
    private const string HklmSteamKey = @"SOFTWARE\WOW6432Node\Valve\Steam";
    private const string HklmSteamKey64 = @"SOFTWARE\Valve\Steam";

    private readonly IRegistryStore _registry;
    private readonly object _gate = new();
    private readonly List<string> _diagnostics = new();

    private SteamPaths? _cached;

    public SteamPathResolver(IRegistryStore registry)
    {
        _registry = registry;
    }

    public SteamPaths Current
    {
        get
        {
            lock (_gate)
            {
                return _cached ??= Resolve();
            }
        }
    }

    public IReadOnlyList<string> Diagnostics
    {
        get
        {
            lock (_gate)
            {
                return _diagnostics.ToList();
            }
        }
    }

    public SteamPaths Refresh()
    {
        lock (_gate)
        {
            _cached = null;
            _diagnostics.Clear();
            return _cached = Resolve();
        }
    }

    private SteamPaths Resolve()
    {
        var installDir = FindInstallDir();
        if (installDir is null)
        {
            _diagnostics.Add("Steam installation not found in HKCU, HKLM, or the default Program Files location.");
            return SteamPaths.NotFound;
        }

        // Steam records its own folder in lower case; show the folder as Windows spells it.
        installDir = PathUtil.WithDiskCasing(installDir);

        var exePath = FindExePath(installDir);
        if (exePath is null)
        {
            _diagnostics.Add($"Found a Steam directory at '{installDir}' but no steam.exe inside it.");
        }

        var libraries = FindLibraries(installDir);
        return new SteamPaths(installDir, exePath, libraries);
    }

    private string? FindInstallDir()
    {
        // HKCU first: it reflects the user actually running the app.
        foreach (var value in new[] { "SteamPath", "InstallPath" })
        {
            var candidate = _registry.ReadString(RegistryHive.CurrentUser, HkcuSteamKey, value);
            if (IsSteamDirectory(candidate)) return PathUtil.Normalize(candidate);
        }

        // HKLM covers installs made by a different user account.
        foreach (var key in new[] { HklmSteamKey, HklmSteamKey64 })
        {
            var candidate = _registry.ReadString(RegistryHive.LocalMachine, key, "InstallPath");
            if (IsSteamDirectory(candidate)) return PathUtil.Normalize(candidate);
        }

        // Last resort: the default location.
        foreach (var folder in new[] { Environment.SpecialFolder.ProgramFilesX86, Environment.SpecialFolder.ProgramFiles })
        {
            try
            {
                var root = Environment.GetFolderPath(folder);
                if (string.IsNullOrEmpty(root)) continue;

                var candidate = Path.Combine(root, "Steam");
                if (IsSteamDirectory(candidate)) return PathUtil.Normalize(candidate);
            }
            catch (Exception ex) when (ex is ArgumentException or IOException or System.Security.SecurityException)
            {
                // Try the next candidate.
            }
        }

        return null;
    }

    private static bool IsSteamDirectory(string? path)
    {
        if (string.IsNullOrWhiteSpace(path)) return false;

        try
        {
            return Directory.Exists(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            return false;
        }
    }

    private string? FindExePath(string installDir)
    {
        // The registry may name the exe directly; prefer that, then fall back to convention.
        var registered = _registry.ReadString(RegistryHive.CurrentUser, HkcuSteamKey, "SteamExe");

        foreach (var candidate in new[] { registered, Path.Combine(installDir, "steam.exe") })
        {
            if (string.IsNullOrWhiteSpace(candidate)) continue;

            try
            {
                if (File.Exists(candidate)) return PathUtil.Normalize(candidate);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
            {
                // Try the next candidate.
            }
        }

        return null;
    }

    private List<string> FindLibraries(string installDir)
    {
        // The install directory is always a library.
        var candidates = new List<string?> { installDir };

        // libraryfolders.vdf has lived in two places over the years; check both.
        foreach (var relative in new[] { Path.Combine("steamapps", "libraryfolders.vdf"), Path.Combine("config", "libraryfolders.vdf") })
        {
            var file = Path.Combine(installDir, relative);

            if (!File.Exists(file)) continue;

            var document = VdfParser.TryParseFile(file, out var error);
            if (document is null)
            {
                _diagnostics.Add($"Could not read '{file}': {error}. Libraries listed there were skipped.");
                continue;
            }

            var root = document.Root;
            if (root is null) continue;

            foreach (var child in root.Children)
            {
                // Ignore bookkeeping leaves such as "contentstatsid".
                if (child.IsLeaf)
                {
                    // Legacy format: "1" "D:\\SteamLibrary". Numeric key, path as the value.
                    if (int.TryParse(child.Key, out _)) candidates.Add(child.Value);
                    continue;
                }

                // Modern format: "1" { "path" "D:\\SteamLibrary" ... }
                candidates.Add(child.GetString("path"));
            }
        }

        // Keep only libraries that actually exist and contain a steamapps folder.
        var deduped = PathUtil.Dedupe(candidates);
        var verified = new List<string>(deduped.Count);

        foreach (var library in deduped)
        {
            try
            {
                if (Directory.Exists(Path.Combine(library, "steamapps")))
                {
                    verified.Add(PathUtil.WithDiskCasing(library));
                }
                else if (Directory.Exists(library))
                {
                    _diagnostics.Add($"Library '{library}' has no steamapps folder and was skipped.");
                }
                else
                {
                    _diagnostics.Add($"Library '{library}' is listed but not currently available (disconnected drive?).");
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
            {
                _diagnostics.Add($"Library '{library}' could not be checked: {ex.Message}");
            }
        }

        return verified;
    }
}

/// <summary>Points every path-consuming service at a fixed directory. Test-only.</summary>
public sealed class FixedSteamPathProvider : ISteamPathProvider
{
    public FixedSteamPathProvider(SteamPaths paths)
    {
        Current = paths;
    }

    public SteamPaths Current { get; private set; }

    public IReadOnlyList<string> Diagnostics => Array.Empty<string>();

    public SteamPaths Refresh() => Current;
}
