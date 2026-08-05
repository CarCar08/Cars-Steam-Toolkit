using System.Runtime.InteropServices;

namespace SteamToolkit.Shared.Helpers;

/// <summary>
/// Creates and inspects .lnk shortcuts via late-bound WScript.Shell.
///
/// <para>Late binding (<c>Type.GetTypeFromProgID</c> + <c>dynamic</c>) rather than a
/// compile-time COM reference: the <c>ResolveComReference</c>/tlbimp MSBuild task only runs
/// under classic .NET Framework MSBuild, not the .NET SDK's <c>dotnet publish</c> pipeline this
/// solution uses. A COM reference builds locally and then fails to publish.</para>
/// </summary>
public static class ShortcutHelper
{
    public static void CreateShortcut(
        string shortcutPath,
        string targetPath,
        string? arguments = null,
        string? description = null,
        string? iconPath = null,
        string? workingDirectory = null)
    {
        var shellType = Type.GetTypeFromProgID("WScript.Shell")
            ?? throw new InvalidOperationException("The WScript.Shell component is not available on this system.");

        dynamic? shell = null;
        try
        {
            shell = Activator.CreateInstance(shellType);
            dynamic shortcut = shell!.CreateShortcut(shortcutPath);

            shortcut.TargetPath = targetPath;
            shortcut.WorkingDirectory = workingDirectory ?? System.IO.Path.GetDirectoryName(targetPath) ?? string.Empty;
            shortcut.WindowStyle = 1;

            if (!string.IsNullOrEmpty(description)) shortcut.Description = description;
            if (!string.IsNullOrEmpty(arguments)) shortcut.Arguments = arguments;
            if (!string.IsNullOrEmpty(iconPath)) shortcut.IconLocation = iconPath;

            shortcut.Save();

            Release(shortcut);
        }
        finally
        {
            Release(shell);
        }
    }

    /// <summary>
    /// The path a shortcut points at, or null if it cannot be read.
    /// <para>
    /// Needed because checking only that a shortcut <em>file</em> exists is not enough to know
    /// a startup option is really on: a stale shortcut aimed at a since-removed executable
    /// would otherwise report as enabled while silently doing nothing at boot.
    /// </para>
    /// </summary>
    public static string? GetShortcutTarget(string shortcutPath)
    {
        var shellType = Type.GetTypeFromProgID("WScript.Shell");
        if (shellType is null) return null;

        dynamic? shell = null;
        try
        {
            shell = Activator.CreateInstance(shellType);
            dynamic shortcut = shell!.CreateShortcut(shortcutPath);

            string? target = shortcut.TargetPath;
            Release(shortcut);

            return string.IsNullOrWhiteSpace(target) ? null : target;
        }
        catch (Exception ex) when (ex is COMException or InvalidOperationException or UnauthorizedAccessException or System.IO.IOException)
        {
            return null;
        }
        finally
        {
            Release(shell);
        }
    }

    /// <summary>The arguments baked into a shortcut, or an empty string.</summary>
    public static string GetShortcutArguments(string shortcutPath)
    {
        var shellType = Type.GetTypeFromProgID("WScript.Shell");
        if (shellType is null) return string.Empty;

        dynamic? shell = null;
        try
        {
            shell = Activator.CreateInstance(shellType);
            dynamic shortcut = shell!.CreateShortcut(shortcutPath);

            string? arguments = shortcut.Arguments;
            Release(shortcut);

            return arguments ?? string.Empty;
        }
        catch (Exception ex) when (ex is COMException or InvalidOperationException or UnauthorizedAccessException or System.IO.IOException)
        {
            return string.Empty;
        }
        finally
        {
            Release(shell);
        }
    }

    private static void Release(object? comObject)
    {
        if (comObject is not null && Marshal.IsComObject(comObject))
        {
            Marshal.ReleaseComObject(comObject);
        }
    }
}
