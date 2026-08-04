using System.IO;
using SteamToolkit.Shared.Helpers;

namespace SteamToolkit.Services;

/// <summary>
/// Manages the "run Steam at Windows startup" shortcut (Steam.lnk in the current user's
/// Startup folder) via the shared late-bound WScript.Shell COM helper.
/// </summary>
public sealed class StartupShortcutService
{
    private const string ShortcutName = "Steam.lnk";

    private static string ShortcutPath =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Startup), ShortcutName);

    public bool IsEnabled => File.Exists(ShortcutPath);

    public void Enable(string steamExePath)
    {
        ShortcutHelper.CreateShortcut(
            ShortcutPath,
            steamExePath,
            Path.GetDirectoryName(steamExePath) ?? string.Empty,
            "Launch Steam at Windows startup");
    }

    public void Disable()
    {
        if (File.Exists(ShortcutPath))
        {
            File.Delete(ShortcutPath);
        }
    }
}
