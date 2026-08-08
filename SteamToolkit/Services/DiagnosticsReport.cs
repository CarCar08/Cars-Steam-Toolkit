using System.Globalization;
using System.IO;
using System.Text;
using SteamToolkit.Steam;

namespace SteamToolkit.Services;

/// <summary>
/// Builds a paste-ready summary of the app, the Steam install and the machine.
///
/// <para>Written after a user reported a puzzling warning about a drive letter that no longer
/// existed. Answering it needed the version, the Steam path, every library with its live status,
/// the real drive list and the recent log - each in a different place in the UI. This puts all of
/// it on the clipboard in one action.</para>
///
/// <para>Deliberately excludes anything personal: no account names, no Steam IDs, no game list.
/// Library paths are included because a wrong path is usually the whole problem.</para>
/// </summary>
public static class DiagnosticsReport
{
    /// <summary>Recent log lines to include. Enough for context, short enough to paste.</summary>
    private const int LogTailLines = 40;

    public static string Build(AppServices services, IReadOnlyList<SteamLibraryEntry>? libraries = null)
    {
        ArgumentNullException.ThrowIfNull(services);

        var sb = new StringBuilder(2048);
        var culture = CultureInfo.InvariantCulture;

        sb.AppendLine($"{AppPaths.ProductName} diagnostics");
        sb.AppendLine($"Generated {DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss", culture)}");
        sb.AppendLine(new string('-', 60));
        sb.AppendLine();

        AppendApp(sb, services, culture);
        AppendSteam(sb, services, libraries);
        AppendDrives(sb, culture);
        AppendLogTail(sb, services);

        return sb.ToString();
    }

    private static void AppendApp(StringBuilder sb, AppServices services, CultureInfo culture)
    {
        sb.AppendLine("APPLICATION");
        sb.AppendLine($"  Version      {services.AppInfo.Version}");
        sb.AppendLine($"  Mode         {(services.Paths.IsPortable ? "Portable" : "Installed")}");
        sb.AppendLine($"  Data folder  {services.Paths.DataDirectory}");
        sb.AppendLine($"  Executable   {Environment.ProcessPath ?? "(unknown)"}");
        sb.AppendLine($"  Theme        {services.CurrentSettings.Theme}");
        sb.AppendLine($"  OS           {Environment.OSVersion.VersionString} ({(Environment.Is64BitOperatingSystem ? "64-bit" : "32-bit")})");
        sb.AppendLine($"  .NET         {Environment.Version.ToString()}");
        sb.AppendLine(CultureInfo.CurrentCulture.Name is { Length: > 0 } name
            ? $"  Culture      {name}"
            : "  Culture      (invariant)");
        sb.AppendLine();
        _ = culture;
    }

    private static void AppendSteam(StringBuilder sb, AppServices services, IReadOnlyList<SteamLibraryEntry>? libraries)
    {
        var paths = services.SteamPaths.Current;
        var status = services.Session.GetStatus();

        sb.AppendLine("STEAM");
        sb.AppendLine($"  Installed    {(paths.IsInstalled ? "yes" : "NO - not detected")}");
        sb.AppendLine($"  Install dir  {paths.InstallDir ?? "(not found)"}");
        sb.AppendLine($"  Executable   {paths.ExePath ?? "(not found)"}");
        sb.AppendLine($"  Running      {(status.IsRunning ? $"yes (PID {status.ProcessId})" : "no")}");
        sb.AppendLine();

        sb.AppendLine("LIBRARIES");

        if (libraries is { Count: > 0 })
        {
            // The full list from libraryfolders.vdf, including entries that no longer resolve -
            // a stale entry is invisible in the verified list but is often the thing being chased.
            foreach (var library in libraries)
            {
                var flag = library.Status == SteamLibraryStatus.Missing ? "  <-- MISSING" : string.Empty;
                sb.AppendLine($"  [{library.Key}] {library.Path}");
                sb.AppendLine($"      {library.StatusText}{flag}");
            }
        }
        else if (paths.Libraries.Count > 0)
        {
            foreach (var library in paths.Libraries)
            {
                sb.AppendLine($"  {library}");
            }
        }
        else
        {
            sb.AppendLine("  (none resolved)");
        }

        sb.AppendLine();
    }

    private static void AppendDrives(StringBuilder sb, CultureInfo culture)
    {
        sb.AppendLine("DRIVES");

        try
        {
            foreach (var drive in DriveInfo.GetDrives())
            {
                if (!drive.IsReady)
                {
                    sb.AppendLine($"  {drive.Name}  (not ready)");
                    continue;
                }

                var totalGb = (drive.TotalSize / 1024d / 1024d / 1024d).ToString("N1", culture);
                var freeGb = (drive.AvailableFreeSpace / 1024d / 1024d / 1024d).ToString("N1", culture);
                sb.AppendLine($"  {drive.Name}  {drive.DriveType,-8} {totalGb,10} GB total  {freeGb,10} GB free  {drive.VolumeLabel}");
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            sb.AppendLine($"  (could not be listed: {ex.Message})");
        }

        sb.AppendLine();
    }

    private static void AppendLogTail(StringBuilder sb, AppServices services)
    {
        var entries = services.Log.Entries;
        var start = Math.Max(0, entries.Count - LogTailLines);

        sb.AppendLine($"RECENT LOG (last {Math.Min(LogTailLines, entries.Count)} of {entries.Count})");

        if (entries.Count == 0)
        {
            sb.AppendLine("  (empty)");
            return;
        }

        for (var i = start; i < entries.Count; i++)
        {
            var entry = entries[i];
            var level = entry.Level == Models.LogLevel.Info ? string.Empty : $"[{entry.Level.ToString().ToUpperInvariant()}] ";
            sb.AppendLine($"  {entry.DisplayText.Insert(11, level)}");
        }
    }
}
