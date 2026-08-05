using System.IO;
using SteamToolkit.Shared.Diagnostics;
using SteamToolkit.Shared.Helpers;

namespace SteamToolkit.Services;

/// <summary>
/// Creates and removes "run at Windows startup" shortcuts.
/// <para>
/// Valve implements Steam's own run-at-startup option as a shortcut in the Startup folder
/// rather than a registry Run value, so this matches that.
/// </para>
/// <para>
/// V1 decided whether the option was on purely by checking that a file with the right
/// <em>name</em> existed - it never looked at what the shortcut pointed to. A stale shortcut
/// left behind by an uninstall, or one aimed at a path that no longer existed, still reported
/// as "enabled" while doing nothing at boot. Both services here verify the target.
/// </para>
/// </summary>
public abstract class StartupShortcutServiceBase
{
    protected abstract string ShortcutFileName { get; }

    protected string StartupFolder => Environment.GetFolderPath(Environment.SpecialFolder.Startup);

    public string ShortcutPath => Path.Combine(StartupFolder, ShortcutFileName);

    /// <summary>True only when the shortcut exists <em>and</em> points where we expect.</summary>
    public bool IsEnabled(string expectedTarget)
    {
        try
        {
            if (!File.Exists(ShortcutPath)) return false;

            var actual = ShortcutHelper.GetShortcutTarget(ShortcutPath);
            return actual is not null && PathUtil.AreSame(actual, expectedTarget);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            return false;
        }
    }

    protected OpResult Create(string targetPath, string arguments, string description)
    {
        try
        {
            if (!File.Exists(targetPath))
            {
                return OpResult.Failure($"Could not create the startup shortcut: '{targetPath}' does not exist.");
            }

            Directory.CreateDirectory(StartupFolder);
            ShortcutHelper.CreateShortcut(ShortcutPath, targetPath, arguments, description, iconPath: targetPath);

            return OpResult.Success($"{description} will now start with Windows.");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            return OpResult.FromException(ex, "Could not create the startup shortcut");
        }
    }

    public OpResult Remove(string description)
    {
        try
        {
            if (!File.Exists(ShortcutPath)) return OpResult.NoOp($"{description} was not set to start with Windows.");

            File.Delete(ShortcutPath);
            return OpResult.Success($"{description} will no longer start with Windows.");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return OpResult.FromException(ex, "Could not remove the startup shortcut");
        }
    }
}

/// <summary>Controls whether Steam itself starts with Windows.</summary>
public sealed class SteamStartupShortcutService : StartupShortcutServiceBase
{
    protected override string ShortcutFileName => "Steam.lnk";

    public OpResult Enable(string steamExePath) =>
        // -silent starts Steam minimised to the tray, which is what people almost always want
        // from a boot-time launch. V1 omitted it, so enabling this popped the full Steam window
        // on every single startup.
        Create(steamExePath, "-silent", "Steam");

    public OpResult Disable() => Remove("Steam");
}

/// <summary>Controls whether this app starts with Windows, hidden in the tray.</summary>
public sealed class AppStartupShortcutService : StartupShortcutServiceBase
{
    protected override string ShortcutFileName => "Car's Steam Toolkit.lnk";

    /// <summary>
    /// Points at wherever the app currently lives, so the shortcut stays correct after an
    /// in-place update moves the executable.
    /// </summary>
    public OpResult Enable(string appExePath) =>
        Create(appExePath, "--tray", AppPaths.ProductName);

    public OpResult Disable() => Remove(AppPaths.ProductName);
}
