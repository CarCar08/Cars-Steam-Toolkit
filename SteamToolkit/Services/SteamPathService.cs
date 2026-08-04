using System.IO;
using Microsoft.Win32;

namespace SteamToolkit.Services;

/// <summary>
/// Resolves the local Steam installation via the HKCU registry. Never throws — returns
/// null/empty gracefully so the UI can show a friendly "Steam not found" state.
/// </summary>
public sealed class SteamPathService
{
    private const string SteamRegistryKey = @"Software\Valve\Steam";

    public string? GetSteamExePath()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(SteamRegistryKey);
            if (key is null) return null;

            if (key.GetValue("SteamExe") is string exe && !string.IsNullOrWhiteSpace(exe))
            {
                var normalized = exe.Replace('/', '\\');
                if (File.Exists(normalized)) return normalized;
            }

            if (key.GetValue("SteamPath") is string path && !string.IsNullOrWhiteSpace(path))
            {
                var candidate = Path.Combine(path.Replace('/', '\\'), "steam.exe");
                if (File.Exists(candidate)) return candidate;
            }
        }
        catch
        {
            // Fall through to null - never throw from a path resolver.
        }

        return null;
    }

    public string? GetSteamInstallDir()
    {
        var exe = GetSteamExePath();
        if (exe is null) return null;

        try
        {
            return Path.GetDirectoryName(exe);
        }
        catch
        {
            return null;
        }
    }

    public List<string> GetAllLibraryPaths()
    {
        var result = new List<string>();
        var installDir = GetSteamInstallDir();
        if (installDir is null) return result;

        // The Steam install dir itself is always an implicit library.
        result.Add(installDir);

        var vdfPath = Path.Combine(installDir, "steamapps", "libraryfolders.vdf");
        if (!File.Exists(vdfPath)) return result;

        try
        {
            var root = VdfParser.ParseFile(vdfPath);
            // root node is "libraryfolders"; each numbered child has a "path" leaf.
            foreach (var child in root.Children.Values)
            {
                var path = child.GetString("path");
                if (!string.IsNullOrWhiteSpace(path))
                {
                    var normalized = path.Replace('/', '\\');
                    if (!result.Contains(normalized, StringComparer.OrdinalIgnoreCase))
                    {
                        result.Add(normalized);
                    }
                }
            }
        }
        catch
        {
            // Malformed VDF - return whatever we have (at least the install dir).
        }

        return result;
    }
}
