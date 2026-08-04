using System.Diagnostics;
using System.IO;
using Microsoft.Win32;

namespace SteamToolkitInstaller.Services;

/// <summary>
/// Removes everything InstallerService created: the install directory, both Start Menu
/// shortcuts, the optional Desktop shortcut, and the registry uninstall entry.
/// </summary>
public sealed class UninstallerService
{
    private const string UninstallRegistryKey = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\SteamToolkit";

    public async Task UninstallAsync(string installDir, IProgress<string> progress)
    {
        await Task.Run(() =>
        {
            progress.Report("Removing shortcuts...");
            RemoveShortcuts();

            progress.Report("Removing registry entry...");
            RemoveRegistryEntry();

            progress.Report("Removing installed files...");
            RemoveInstallDirectory(installDir);

            progress.Report("Done.");
        });
    }

    private static void RemoveShortcuts()
    {
        var startMenuDir = Environment.GetFolderPath(Environment.SpecialFolder.Programs);
        TryDelete(Path.Combine(startMenuDir, "Steam Toolkit.lnk"));
        TryDelete(Path.Combine(startMenuDir, "Uninstall Steam Toolkit.lnk"));

        var desktopDir = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
        TryDelete(Path.Combine(desktopDir, "Steam Toolkit.lnk"));
    }

    private static void RemoveRegistryEntry()
    {
        try
        {
            Registry.CurrentUser.DeleteSubKeyTree(UninstallRegistryKey, throwOnMissingSubKey: false);
        }
        catch
        {
            // Best-effort - a leftover registry key is cosmetic, not fatal to the uninstall.
        }
    }

    private static void RemoveInstallDirectory(string installDir)
    {
        if (!Directory.Exists(installDir)) return;

        var selfPath = Environment.ProcessPath;
        bool selfIsInsideInstallDir = !string.IsNullOrEmpty(selfPath) &&
            Path.GetFullPath(selfPath).StartsWith(Path.GetFullPath(installDir), StringComparison.OrdinalIgnoreCase);

        if (!selfIsInsideInstallDir)
        {
            TryDeleteDirectory(installDir);
            return;
        }

        // The running uninstaller exe lives inside the directory being deleted: delete
        // everything else now, then schedule deletion of the exe (and the now-empty
        // directory) via a short-lived detached cmd.exe that waits for this process to
        // exit before removing what's left. This lets the app finish and exit cleanly.
        foreach (var entry in SafeEnumerate(installDir))
        {
            if (string.Equals(Path.GetFullPath(entry), Path.GetFullPath(selfPath!), StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            TryDeleteFileOrDirectory(entry);
        }

        ScheduleSelfDeletion(installDir);
    }

    private static IEnumerable<string> SafeEnumerate(string dir)
    {
        try
        {
            return Directory.EnumerateFileSystemEntries(dir);
        }
        catch
        {
            return Array.Empty<string>();
        }
    }

    private static void TryDeleteFileOrDirectory(string path)
    {
        try
        {
            if (Directory.Exists(path)) Directory.Delete(path, recursive: true);
            else if (File.Exists(path)) File.Delete(path);
        }
        catch
        {
            // Best-effort cleanup.
        }
    }

    private static void ScheduleSelfDeletion(string installDir)
    {
        try
        {
            var psi = new ProcessStartInfo("cmd.exe")
            {
                Arguments = $"/c timeout /t 2 /nobreak >nul & rmdir /s /q \"{installDir}\"",
                UseShellExecute = false,
                CreateNoWindow = true,
                WindowStyle = ProcessWindowStyle.Hidden
            };
            Process.Start(psi);
        }
        catch
        {
            // Best-effort - if this fails, the exe and empty folder are simply left behind.
        }
    }

    private static void TryDeleteDirectory(string path)
    {
        try
        {
            Directory.Delete(path, recursive: true);
        }
        catch
        {
            // Best-effort cleanup.
        }
    }

    private static void TryDelete(string path)
    {
        try
        {
            if (File.Exists(path)) File.Delete(path);
        }
        catch
        {
            // Best-effort cleanup.
        }
    }
}
