using System.Runtime.InteropServices;

namespace SteamToolkit.Shared.Helpers;

/// <summary>
/// Shared late-bound WScript.Shell helper for creating .lnk shortcuts, used by both the
/// main app's startup-toggle feature and the installer's Start Menu / Desktop / Uninstall
/// shortcuts.
///
/// Late-bound (dynamic + Type.GetTypeFromProgID) rather than a compile-time COM reference:
/// the ResolveComReference/tlbimp MSBuild task only runs under classic .NET Framework MSBuild,
/// not the .NET SDK's dotnet build/publish pipeline used by this solution.
/// </summary>
public static class ShortcutHelper
{
    public static void CreateShortcut(string shortcutPath, string targetPath, string workingDirectory, string description, string? arguments = null, string? iconPath = null)
    {
        var shellType = Type.GetTypeFromProgID("WScript.Shell")
            ?? throw new InvalidOperationException("WScript.Shell COM component is not available on this system.");

        dynamic? shell = null;
        try
        {
            shell = Activator.CreateInstance(shellType);
            dynamic shortcut = shell!.CreateShortcut(shortcutPath);
            shortcut.TargetPath = targetPath;
            shortcut.WorkingDirectory = workingDirectory;
            shortcut.WindowStyle = 1;
            shortcut.Description = description;
            if (!string.IsNullOrEmpty(arguments)) shortcut.Arguments = arguments;
            if (!string.IsNullOrEmpty(iconPath)) shortcut.IconLocation = iconPath;
            shortcut.Save();

            if (Marshal.IsComObject(shortcut))
            {
                Marshal.ReleaseComObject(shortcut);
            }
        }
        finally
        {
            if (shell is not null && Marshal.IsComObject(shell))
            {
                Marshal.ReleaseComObject(shell);
            }
        }
    }
}
