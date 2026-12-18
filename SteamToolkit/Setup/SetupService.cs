using System.Diagnostics;
using System.IO;
using Microsoft.Win32;
using SteamToolkit.Services;
using SteamToolkit.Shared.Diagnostics;
using SteamToolkit.Shared.Helpers;

namespace SteamToolkit.Setup;

/// <summary>What setup found already on the machine.</summary>
public sealed record InstallState(
    bool V2Installed,
    string? V2Location,
    string? V2Version,
    bool V1Installed,
    string? V1Location,
    string? V1Version)
{
    public bool AnythingInstalled => V2Installed || V1Installed;
}

public sealed record SetupOptions(bool StartMenuShortcut, bool DesktopShortcut, bool LaunchAfterInstall);

/// <summary>
/// Per-user install, update, V1 migration and uninstall.
///
/// <para>Everything writes to <c>%LOCALAPPDATA%</c> and <c>HKCU</c> only, so no administrator
/// rights are ever needed and nothing outside the user's own profile is touched.</para>
///
/// <para><b>The V1 trap this design avoids.</b> Steam Toolkit v1 installed itself to
/// <c>%LOCALAPPDATA%\SteamToolkit</c> - the very same folder its settings and every Steam config
/// backup lived in - and its uninstaller ran a recursive delete over it. Uninstalling therefore
/// destroyed all of the user's settings and backups. V2 keeps the program and the data in
/// separate folders, and the migration below copies data out <em>before</em> touching anything,
/// removing only files it can name.</para>
/// </summary>
public sealed class SetupService
{
    public const string DisplayName = "Car's Steam Toolkit";
    public const string ExeName = "CarsSteamToolkit.exe";
    public const string SetupExeName = "Car's Steam Toolkit Setup.exe";

    private const string UninstallRoot = @"Software\Microsoft\Windows\CurrentVersion\Uninstall";
    private const string V2Key = "CarsSteamToolkit";
    private const string V1Key = "SteamToolkit";

    private const string V1ExeName = "SteamToolkit.exe";
    private const string V1InstallerName = "SteamToolkitInstaller.exe";

    private readonly string _startMenuDir;
    private readonly string _desktopDir;
    private readonly string _startupDir;

    /// <summary>Roots are injectable so a test can run a full install/uninstall inside a temp tree.</summary>
    public SetupService(string? startMenuDir = null, string? desktopDir = null, string? startupDir = null)
    {
        _startMenuDir = startMenuDir ?? Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            @"Microsoft\Windows\Start Menu\Programs");

        _desktopDir = desktopDir ?? Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
        _startupDir = startupDir ?? Environment.GetFolderPath(Environment.SpecialFolder.Startup);
    }

    public static string DefaultInstallDir => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "Programs", DisplayName);

    public static string SettingsDir => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), DisplayName);

    private static string V1SettingsDir => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "SteamToolkit");

    // ================================================================
    // Detection
    // ================================================================

    public InstallState Detect()
    {
        var (v2Location, v2Version) = ReadUninstallEntry(V2Key);
        var v2Installed = v2Location is not null && File.Exists(Path.Combine(v2Location, ExeName));

        var (v1Location, v1Version) = ReadUninstallEntry(V1Key);

        // Fall back to probing V1's known location in case its registry key was removed.
        v1Location ??= Directory.Exists(V1SettingsDir) ? V1SettingsDir : null;
        var v1Installed = v1Location is not null && File.Exists(Path.Combine(v1Location, V1ExeName));

        return new InstallState(v2Installed, v2Location, v2Version, v1Installed, v1Location, v1Version);
    }

    private static (string? Location, string? Version) ReadUninstallEntry(string key)
    {
        try
        {
            using var registryKey = Registry.CurrentUser.OpenSubKey($@"{UninstallRoot}\{key}");
            if (registryKey is null) return (null, null);

            return (registryKey.GetValue("InstallLocation") as string,
                    registryKey.GetValue("DisplayVersion") as string);
        }
        catch (Exception ex) when (ex is System.Security.SecurityException or UnauthorizedAccessException or IOException)
        {
            return (null, null);
        }
    }

    // ================================================================
    // Install / update
    // ================================================================

    /// <summary>
    /// The folder the app actually goes into: always one named after the product, as Browse already did. Up to 2.6.0 a typed
    /// path was used as-is, so "D:\" or a Steam library became the install folder, and uninstalling then wiped it.
    /// </summary>
    public static string NormalizeInstallDir(string chosen)
    {
        var full = PathUtil.Normalize(chosen);
        return string.Equals(Path.GetFileName(full), DisplayName, StringComparison.OrdinalIgnoreCase)
            ? full
            : Path.Combine(full, DisplayName);
    }

    public async Task<OpResult> InstallAsync(string installDir, SetupOptions options, IProgress<string> progress)
    {
        installDir = NormalizeInstallDir(installDir);
        if (File.Exists(Path.Combine(installDir, "Portable")))
        {
            return OpResult.Failure($"{installDir} holds a portable copy. Choose another folder, so the two don't share settings.");
        }

        try
        {
            var state = Detect();

            progress.Report("Closing any running copy...");
            await CloseRunningAppsAsync().ConfigureAwait(false);

            // Order matters: user data is rescued before anything is removed, and V2 is put in
            // place and verified before V1 is taken away - so a failure never leaves the user
            // with neither version.
            var hadV1Startup = false;

            if (state.V1Installed)
            {
                progress.Report("Carrying over your settings from Steam Toolkit v1...");
                MigrateV1Data();
                hadV1Startup = File.Exists(Path.Combine(_startupDir, "Steam Toolkit.lnk"));
            }

            progress.Report("Copying program files...");
            Directory.CreateDirectory(installDir);

            var targetExe = Path.Combine(installDir, ExeName);
            var sourceExe = Environment.ProcessPath
                ?? throw new InvalidOperationException("Could not determine the running executable's path.");

            if (!PathUtil.AreSame(sourceExe, targetExe))
            {
                File.Copy(sourceExe, targetExe, overwrite: true);
            }

            if (!File.Exists(targetExe))
            {
                return OpResult.Failure("The program files could not be copied. Nothing has been changed.");
            }

            progress.Report("Creating shortcuts...");
            Directory.CreateDirectory(SettingsDir);
            try
            {
                CreateShortcuts(installDir, targetExe, options);
            }
            catch (System.Runtime.InteropServices.COMException ex)
            {
                // Shortcuts are a convenience: a failure here mustn't stop the uninstall entry being written, or the app is
                // installed with no way to remove it from Apps & features.
                progress.Report($"Shortcuts couldn't be created ({ex.Message}); continuing.");
            }

            if (hadV1Startup)
            {
                // Preserve run-at-startup across the upgrade; losing it silently is exactly the
                // kind of regression nobody reports and everybody notices.
                ShortcutHelper.CreateShortcut(
                    Path.Combine(_startupDir, $"{DisplayName}.lnk"),
                    targetExe, "--tray", DisplayName, targetExe);
            }

            progress.Report("Registering with Windows...");
            WriteUninstallEntry(installDir, targetExe);

            if (state.V1Installed)
            {
                progress.Report("Removing Steam Toolkit v1...");
                RemoveV1(state.V1Location!);
            }

            progress.Report("Done.");

            return OpResult.Success(state.V1Installed
                ? $"{DisplayName} installed and your Steam Toolkit v1 settings were carried over."
                : $"{DisplayName} installed successfully.");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException or System.Security.SecurityException)
        {
            return OpResult.FromException(ex, "Setup could not finish");
        }
    }

    private void CreateShortcuts(string installDir, string targetExe, SetupOptions options)
    {
        if (options.StartMenuShortcut)
        {
            Directory.CreateDirectory(_startMenuDir);

            // Recreating an existing .lnk overwrites it, so this is idempotent and never
            // produces duplicates on a repeat install.
            ShortcutHelper.CreateShortcut(
                Path.Combine(_startMenuDir, $"{DisplayName}.lnk"),
                targetExe, null, DisplayName, targetExe, installDir);

            ShortcutHelper.CreateShortcut(
                Path.Combine(_startMenuDir, $"Uninstall {DisplayName}.lnk"),
                targetExe, "--uninstall", $"Uninstall {DisplayName}", targetExe, installDir);
        }

        var desktopShortcut = Path.Combine(_desktopDir, $"{DisplayName}.lnk");

        if (options.DesktopShortcut)
        {
            ShortcutHelper.CreateShortcut(desktopShortcut, targetExe, null, DisplayName, targetExe, installDir);
        }
    }

    private static void WriteUninstallEntry(string installDir, string targetExe)
    {
        using var key = Registry.CurrentUser.CreateSubKey($@"{UninstallRoot}\{V2Key}", writable: true);
        if (key is null) return;

        var version = System.Diagnostics.FileVersionInfo.GetVersionInfo(targetExe).ProductVersion ?? "2.0.0";
        var plus = version.IndexOf('+');
        if (plus > 0) version = version[..plus];

        key.SetValue("DisplayName", DisplayName);
        key.SetValue("DisplayVersion", version);
        key.SetValue("Publisher", "Car");
        key.SetValue("InstallLocation", installDir);
        key.SetValue("DisplayIcon", targetExe);
        key.SetValue("UninstallString", $"\"{targetExe}\" --uninstall");
        key.SetValue("NoModify", 1, RegistryValueKind.DWord);
        key.SetValue("NoRepair", 1, RegistryValueKind.DWord);
        key.SetValue("EstimatedSize", (int)(new FileInfo(targetExe).Length / 1024), RegistryValueKind.DWord);
    }

    // ================================================================
    // V1 migration
    // ================================================================

    /// <summary>Copies V1's settings and backups across. Never overwrites existing V2 data.</summary>
    private static void MigrateV1Data()
    {
        try
        {
            Directory.CreateDirectory(SettingsDir);

            var v1Settings = Path.Combine(V1SettingsDir, "settings.json");
            var v2Settings = Path.Combine(SettingsDir, "settings.json");

            if (File.Exists(v1Settings) && !File.Exists(v2Settings))
            {
                File.Copy(v1Settings, v2Settings);

                // Flag it so the app can mention the upgrade once on first run.
                var json = File.ReadAllText(v2Settings);
                if (!json.Contains("MigratedFromV1", StringComparison.OrdinalIgnoreCase))
                {
                    var trimmed = json.TrimEnd().TrimEnd('}');
                    File.WriteAllText(v2Settings, $"{trimmed},\n  \"MigratedFromV1\": true\n}}");
                }
            }

            var v1Backups = Path.Combine(V1SettingsDir, "Backups");
            var v2Backups = Path.Combine(SettingsDir, "Backups");

            if (Directory.Exists(v1Backups))
            {
                Directory.CreateDirectory(v2Backups);

                foreach (var file in Directory.GetFiles(v1Backups))
                {
                    var destination = Path.Combine(v2Backups, Path.GetFileName(file));
                    if (!File.Exists(destination)) File.Copy(file, destination);
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Migration is best-effort. Failing to carry settings across must never block the
            // install; the user simply starts with defaults.
        }
    }

    /// <summary>
    /// Removes V1 by name only, never recursively - the folder may still hold user data that
    /// has just been copied out, and a stray recursive delete there is what made V1's own
    /// uninstaller destructive.
    /// </summary>
    private void RemoveV1(string v1Location)
    {
        foreach (var name in new[] { V1ExeName, V1InstallerName })
        {
            TryDeleteFile(Path.Combine(v1Location, name));
        }

        foreach (var shortcut in new[]
        {
            Path.Combine(_startMenuDir, "Steam Toolkit.lnk"),
            Path.Combine(_startMenuDir, "Uninstall Steam Toolkit.lnk"),
            Path.Combine(_desktopDir, "Steam Toolkit.lnk"),
            Path.Combine(_startupDir, "Steam Toolkit.lnk")
        })
        {
            TryDeleteFile(shortcut);
        }

        // Only remove the directory if nothing of the user's is left in it.
        try
        {
            if (Directory.Exists(v1Location) && Directory.GetFileSystemEntries(v1Location).Length == 0)
            {
                Directory.Delete(v1Location);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Leaving an empty folder behind is harmless.
        }

        TryDeleteRegistryKey(V1Key);
    }

    // ================================================================
    // Uninstall
    // ================================================================

    public async Task<OpResult> UninstallAsync(bool keepSettings, IProgress<string> progress)
    {
        try
        {
            var state = Detect();
            // No guessing from where this exe happens to run: that could be a portable copy or a downloads folder.
            var installDir = state.V2Location
                ?? (File.Exists(Path.Combine(DefaultInstallDir, ExeName)) ? DefaultInstallDir : null);

            progress.Report("Closing the application...");
            await CloseRunningAppsAsync().ConfigureAwait(false);

            progress.Report("Removing shortcuts...");
            foreach (var shortcut in new[]
            {
                Path.Combine(_startMenuDir, $"{DisplayName}.lnk"),
                Path.Combine(_startMenuDir, $"Uninstall {DisplayName}.lnk"),
                Path.Combine(_desktopDir, $"{DisplayName}.lnk"),
                Path.Combine(_startupDir, $"{DisplayName}.lnk")
            })
            {
                TryDeleteFile(shortcut);
            }

            progress.Report("Removing the Windows entry...");
            TryDeleteRegistryKey(V2Key);

            if (!keepSettings)
            {
                progress.Report("Removing settings and backups...");
                TryDeleteDirectory(SettingsDir);
            }

            if (installDir is not null)
            {
                progress.Report("Removing program files...");
                ScheduleSelfDelete(installDir);
            }

            progress.Report("Done.");

            return OpResult.Success(keepSettings
                ? $"{DisplayName} was removed. Your settings and backups were kept in {SettingsDir}."
                : $"{DisplayName} and its settings were removed.");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            return OpResult.FromException(ex, "Uninstall could not finish");
        }
    }

    /// <summary>
    /// Removes what Setup put in the install folder (the exe) and then the folder, only if that left it empty. Up to 2.6.0
    /// uninstall ran <c>rmdir /s /q</c> on the install folder, which is whatever was typed in Setup: an install into "D:\" or
    /// a Steam library would have wiped it.
    /// </summary>
    public static void RemoveProgramFiles(string installDir)
    {
        TryDeleteFile(Path.Combine(installDir, ExeName));
        try
        {
            if (Directory.Exists(installDir) && !Directory.EnumerateFileSystemEntries(installDir).Any()) Directory.Delete(installDir);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Leaving an empty folder behind is harmless.
        }
    }

    /// <summary>
    /// A running executable cannot delete itself, so a hidden PowerShell waits for this process to exit (the uninstaller
    /// stays open on its last page until you close it, which a fixed 2 s wait missed) and then does
    /// <see cref="RemoveProgramFiles"/>'s work. It starts in %TEMP%: started from the install folder (the Start menu
    /// shortcut's working directory) it would keep that folder in use itself.
    /// </summary>
    private static void ScheduleSelfDelete(string installDir)
    {
        if (!Directory.Exists(installDir)) return;

        var exe = Path.Combine(installDir, ExeName);
        if (!PathUtil.AreSame(Environment.ProcessPath, exe))
        {
            RemoveProgramFiles(installDir);
            return;
        }

        // Single-quoted PowerShell strings hold an apostrophe when it's doubled; -EncodedCommand keeps cmd quoting out of it.
        static string Quote(string s) => "'" + s.Replace("'", "''") + "'";
        var script =
            $"Wait-Process -Id {Environment.ProcessId} -ErrorAction SilentlyContinue; " +
            $"Remove-Item -LiteralPath {Quote(exe)} -Force -ErrorAction SilentlyContinue; " +
            $"if (-not (Get-ChildItem -LiteralPath {Quote(installDir)} -Force -ErrorAction SilentlyContinue)) " +
            $"{{ Remove-Item -LiteralPath {Quote(installDir)} -Force -ErrorAction SilentlyContinue }}";
        var encoded = Convert.ToBase64String(System.Text.Encoding.Unicode.GetBytes(script));

        try
        {
            Process.Start(new ProcessStartInfo(
                Path.Combine(Environment.SystemDirectory, @"WindowsPowerShell\v1.0\powershell.exe"),
                $"-NoProfile -NonInteractive -WindowStyle Hidden -EncodedCommand {encoded}")
            {
                CreateNoWindow = true,
                UseShellExecute = false,
                WorkingDirectory = Path.GetTempPath()
            })?.Dispose();
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            // The exe stays; the user can remove it by hand.
        }
    }

    // ================================================================
    // Helpers
    // ================================================================

    private static async Task CloseRunningAppsAsync()
    {
        foreach (var process in FindOurProcesses())
        {
            try
            {
                process.CloseMainWindow();
            }
            catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception)
            {
                // Already gone.
            }
            finally
            {
                process.Dispose();
            }
        }

        await Task.Delay(2500).ConfigureAwait(false);

        foreach (var process in FindOurProcesses())
        {
            try
            {
                process.Kill();
                process.WaitForExit(3000);
            }
            catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception or NotSupportedException)
            {
                // Nothing more to do.
            }
            finally
            {
                process.Dispose();
            }
        }
    }

    /// <summary>
    /// Every running copy of this app, excluding the current process.
    /// <para>
    /// Matching on process name alone is not enough: Windows derives the process name from the
    /// executable's filename, so a portable copy named "Car's Steam Toolkit.exe" reports as
    /// <c>Car's Steam Toolkit</c> rather than <c>CarsSteamToolkit</c>, and a name-based search
    /// silently misses it. Identity is therefore confirmed from the executable path as well.
    /// </para>
    /// </summary>
    private static List<Process> FindOurProcesses()
    {
        var currentId = Environment.ProcessId;
        var matches = new List<Process>();

        foreach (var process in Process.GetProcesses())
        {
            if (process.Id == currentId)
            {
                process.Dispose();
                continue;
            }

            var isOurs = false;

            try
            {
                var name = process.ProcessName;

                isOurs = name.Equals("CarsSteamToolkit", StringComparison.OrdinalIgnoreCase)
                      || name.Equals("SteamToolkit", StringComparison.OrdinalIgnoreCase)
                      || name.Equals(DisplayName, StringComparison.OrdinalIgnoreCase);

                if (!isOurs)
                {
                    // A renamed copy is still us, recognised by its own product name. Up to 2.6.0 "runs from the same folder
                    // as Setup" counted too, so running Setup from Downloads closed and then force-killed every other
                    // program started from Downloads.
                    var path = process.MainModule?.FileName;
                    isOurs = path is not null
                          && string.Equals(FileVersionInfo.GetVersionInfo(path).ProductName, DisplayName, StringComparison.Ordinal);
                }
            }
            catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException or NotSupportedException)
            {
                // Reading another process's module list can be denied; skip it rather than fail.
            }

            if (isOurs) matches.Add(process);
            else process.Dispose();
        }

        return matches;
    }

    private static void TryDeleteFile(string path)
    {
        try
        {
            if (File.Exists(path)) File.Delete(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Best effort.
        }
    }

    private static void TryDeleteDirectory(string path)
    {
        try
        {
            if (Directory.Exists(path)) Directory.Delete(path, recursive: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Best effort.
        }
    }

    private static void TryDeleteRegistryKey(string key)
    {
        try
        {
            Registry.CurrentUser.DeleteSubKeyTree($@"{UninstallRoot}\{key}", throwOnMissingSubKey: false);
        }
        catch (Exception ex) when (ex is System.Security.SecurityException or UnauthorizedAccessException or IOException)
        {
            // Best effort.
        }
    }
}
