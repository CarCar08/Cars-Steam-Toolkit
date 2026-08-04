using System.IO;
using SteamToolkit.Shared.Helpers;

namespace SteamToolkit.Services;

/// <summary>
/// Manages the "run Steam Toolkit at Windows startup" shortcut (Steam Toolkit.lnk in the
/// current user's Startup folder), mirroring StartupShortcutService but targeting this app
/// itself instead of Steam. The shortcut is created with "--tray" baked into its Arguments so
/// a boot-time launch starts fully hidden (only manual launches show the window).
/// </summary>
public sealed class AppStartupShortcutService
{
    private const string ShortcutName = "Steam Toolkit.lnk";

    private static string ShortcutPath =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Startup), ShortcutName);

    public bool IsEnabled => File.Exists(ShortcutPath);

    public void Enable()
    {
        // Resolved at call time (not at construction) so the shortcut always points at
        // wherever the app actually lives post-install, matching Environment.ProcessPath
        // for the currently-running exe.
        var exePath = Environment.ProcessPath;
        if (string.IsNullOrEmpty(exePath))
        {
            throw new InvalidOperationException("Could not resolve the running executable's path.");
        }

        ShortcutHelper.CreateShortcut(
            ShortcutPath,
            exePath,
            Path.GetDirectoryName(exePath) ?? string.Empty,
            "Launch Steam Toolkit at Windows startup (minimized to tray)",
            arguments: "--tray",
            iconPath: exePath);
    }

    public void Disable()
    {
        if (File.Exists(ShortcutPath))
        {
            File.Delete(ShortcutPath);
        }
    }
}
