using System.IO;
using Microsoft.Win32;

namespace SteamToolkitInstaller.Services;

/// <summary>
/// Detects whether Steam Toolkit is already installed on this machine, so App/MainWindow can
/// route to the Update flow instead of a fresh install. Derived from the same HKCU uninstall
/// registry key InstallerService writes, plus a sanity check that the exe still exists there.
/// </summary>
public sealed class InstallStateDetector
{
    private const string UninstallRegistryKey = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\SteamToolkit";

    public bool IsAlreadyInstalled { get; }
    public string? InstalledVersion { get; }
    public string? InstallLocation { get; }

    public InstallStateDetector()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(UninstallRegistryKey);
            if (key is null) return;

            var installLocation = key.GetValue("InstallLocation") as string;
            var version = key.GetValue("DisplayVersion") as string;

            if (string.IsNullOrWhiteSpace(installLocation)) return;

            var exePath = Path.Combine(installLocation, "SteamToolkit.exe");
            if (!File.Exists(exePath)) return;

            IsAlreadyInstalled = true;
            InstalledVersion = version;
            InstallLocation = installLocation;
        }
        catch
        {
            IsAlreadyInstalled = false;
        }
    }
}
