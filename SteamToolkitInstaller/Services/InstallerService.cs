using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Threading;
using Microsoft.Win32;
using SteamToolkit.Shared.Helpers;

namespace SteamToolkitInstaller.Services;

/// <summary>
/// Performs the actual per-user (HKCU-only, no UAC) installation: extracts the embedded
/// main-app payload, copies the installer itself in as the uninstaller, creates shortcuts,
/// and registers an Add/Remove Programs entry. Also handles in-place updates over an existing
/// install (see UpdateAsync).
/// </summary>
public sealed class InstallerService
{
    public const string AppDisplayName = "Steam Toolkit";
    public const string PublisherName = "Steam Toolkit";

    private const string UninstallRegistryKey = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\SteamToolkit";

    public static string DefaultInstallDir =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "SteamToolkit");

    /// <summary>
    /// This installer's own version (single-file publish makes Assembly.Location empty, so this
    /// always resolves off the running exe path). The app and installer csproj versions are
    /// bumped in lockstep, so this doubles as "the version being installed/updated to".
    /// </summary>
    public static string GetOwnVersion()
    {
        try
        {
            var path = Environment.ProcessPath;
            if (!string.IsNullOrEmpty(path))
            {
                var info = FileVersionInfo.GetVersionInfo(path);
                return info.ProductVersion ?? info.FileVersion ?? "1.0.0";
            }
        }
        catch
        {
            // Fall through to the default below.
        }

        return "1.0.0";
    }

    public async Task InstallAsync(string installDir, bool createStartMenuShortcut, bool createDesktopShortcut, IProgress<string> progress)
    {
        await Task.Run(() =>
        {
            progress.Report("Creating install directory...");
            Directory.CreateDirectory(installDir);

            progress.Report("Extracting files...");
            var appExePath = Path.Combine(installDir, "SteamToolkit.exe");
            ExtractEmbeddedPayload(appExePath);

            var installerExePath = Path.Combine(installDir, "SteamToolkitInstaller.exe");
            CopySelf(installerExePath);

            progress.Report("Creating shortcuts...");
            // %APPDATA%\Microsoft\Windows\Start Menu\Programs
            var startMenuDir = Environment.GetFolderPath(Environment.SpecialFolder.Programs);

            if (createStartMenuShortcut)
            {
                var shortcutPath = Path.Combine(startMenuDir, "Steam Toolkit.lnk");
                ShortcutHelper.CreateShortcut(shortcutPath, appExePath, installDir, "Launch Steam Toolkit", iconPath: appExePath);
            }

            if (createDesktopShortcut)
            {
                var desktopDir = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
                var shortcutPath = Path.Combine(desktopDir, "Steam Toolkit.lnk");
                ShortcutHelper.CreateShortcut(shortcutPath, appExePath, installDir, "Launch Steam Toolkit", iconPath: appExePath);
            }

            // Uninstall shortcut is always created so it's discoverable from the Start Menu too.
            var uninstallShortcutPath = Path.Combine(startMenuDir, "Uninstall Steam Toolkit.lnk");
            ShortcutHelper.CreateShortcut(uninstallShortcutPath, installerExePath, installDir, "Uninstall Steam Toolkit", arguments: "--uninstall", iconPath: appExePath);

            progress.Report("Registering with Windows...");
            RegisterUninstallEntry(installDir, appExePath, installerExePath);

            progress.Report("Done.");
        });
    }

    /// <summary>
    /// Updates an existing install in place: closes any running Steam Toolkit instance first,
    /// overwrites the app/installer exes, refreshes shortcuts (idempotent - overwriting an
    /// existing .lnk never duplicates it), and refreshes the registry entry. Never touches
    /// %LOCALAPPDATA%\SteamToolkit\settings.json - all user preferences survive untouched.
    /// </summary>
    public async Task UpdateAsync(string installDir, bool refreshDesktopShortcut, IProgress<string> progress)
    {
        await Task.Run(() =>
        {
            progress.Report("Closing running Steam Toolkit...");
            CloseRunningApp();

            progress.Report("Updating files...");
            var appExePath = Path.Combine(installDir, "SteamToolkit.exe");
            ExtractEmbeddedPayload(appExePath);

            var installerExePath = Path.Combine(installDir, "SteamToolkitInstaller.exe");
            CopySelf(installerExePath);

            progress.Report("Refreshing shortcuts...");
            var startMenuDir = Environment.GetFolderPath(Environment.SpecialFolder.Programs);

            var startMenuShortcut = Path.Combine(startMenuDir, "Steam Toolkit.lnk");
            ShortcutHelper.CreateShortcut(startMenuShortcut, appExePath, installDir, "Launch Steam Toolkit", iconPath: appExePath);

            if (refreshDesktopShortcut)
            {
                var desktopDir = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
                var desktopShortcut = Path.Combine(desktopDir, "Steam Toolkit.lnk");
                ShortcutHelper.CreateShortcut(desktopShortcut, appExePath, installDir, "Launch Steam Toolkit", iconPath: appExePath);
            }

            var uninstallShortcutPath = Path.Combine(startMenuDir, "Uninstall Steam Toolkit.lnk");
            ShortcutHelper.CreateShortcut(uninstallShortcutPath, installerExePath, installDir, "Uninstall Steam Toolkit", arguments: "--uninstall", iconPath: appExePath);

            progress.Report("Refreshing registry entry...");
            RegisterUninstallEntry(installDir, appExePath, installerExePath);

            progress.Report("Done.");
        });
    }

    private static void CloseRunningApp()
    {
        Process[] processes;
        try
        {
            processes = Process.GetProcessesByName("SteamToolkit");
        }
        catch
        {
            return;
        }

        if (processes.Length == 0) return;

        foreach (var proc in processes)
        {
            try { proc.CloseMainWindow(); }
            catch { /* best-effort */ }
        }

        Thread.Sleep(3000);

        foreach (var proc in processes)
        {
            try
            {
                if (!proc.HasExited)
                {
                    proc.Kill();
                    proc.WaitForExit(3000);
                }
            }
            catch
            {
                // Best-effort - a stubborn process shouldn't abort the whole update.
            }
            finally
            {
                proc.Dispose();
            }
        }
    }

    private static void ExtractEmbeddedPayload(string destinationPath)
    {
        var assembly = Assembly.GetExecutingAssembly();
        var resourceName = Array.Find(assembly.GetManifestResourceNames(), n => n.EndsWith("SteamToolkit.exe", StringComparison.OrdinalIgnoreCase));

        if (resourceName is null)
        {
            throw new InvalidOperationException("Embedded SteamToolkit.exe payload was not found in this installer.");
        }

        using var resourceStream = assembly.GetManifestResourceStream(resourceName)
            ?? throw new InvalidOperationException("Failed to open the embedded SteamToolkit.exe payload stream.");
        using var fileStream = new FileStream(destinationPath, FileMode.Create, FileAccess.Write);
        resourceStream.CopyTo(fileStream);
    }

    private static void CopySelf(string destinationPath)
    {
        // Assembly.Location can be empty for a single-file self-contained publish;
        // Environment.ProcessPath reliably points at the running exe in that case.
        var selfPath = Environment.ProcessPath;
        if (string.IsNullOrEmpty(selfPath) || !File.Exists(selfPath))
        {
            selfPath = Assembly.GetExecutingAssembly().Location;
        }

        if (string.IsNullOrEmpty(selfPath) || !File.Exists(selfPath))
        {
            // Nothing sane to copy from (e.g. running under a test host) - skip rather than throw,
            // the uninstall entry will simply be unable to self-uninstall in that edge case.
            return;
        }

        if (string.Equals(Path.GetFullPath(selfPath), Path.GetFullPath(destinationPath), StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        File.Copy(selfPath, destinationPath, overwrite: true);
    }

    private static void RegisterUninstallEntry(string installDir, string appExePath, string installerExePath)
    {
        using var key = Registry.CurrentUser.CreateSubKey(UninstallRegistryKey);
        key.SetValue("DisplayName", AppDisplayName);
        key.SetValue("DisplayVersion", GetOwnVersion());
        key.SetValue("Publisher", PublisherName);
        key.SetValue("InstallLocation", installDir);
        key.SetValue("DisplayIcon", appExePath);
        key.SetValue("UninstallString", $"\"{installerExePath}\" --uninstall");
        key.SetValue("NoModify", 1, RegistryValueKind.DWord);
        key.SetValue("NoRepair", 1, RegistryValueKind.DWord);

        long estimatedSizeKb = 0;
        try
        {
            estimatedSizeKb = new FileInfo(appExePath).Length / 1024;
        }
        catch
        {
            // Best-effort - EstimatedSize is cosmetic in Add/Remove Programs.
        }

        key.SetValue("EstimatedSize", (int)Math.Min(estimatedSizeKb, int.MaxValue), RegistryValueKind.DWord);
    }
}
