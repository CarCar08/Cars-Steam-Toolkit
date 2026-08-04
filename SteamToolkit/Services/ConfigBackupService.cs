using System.IO;
using System.IO.Compression;

namespace SteamToolkit.Services;

/// <summary>
/// Zips config\config.vdf + config\loginusers.vdf under the Steam install dir into a
/// timestamped backup, used as an automatic safety net before Cache Clear / Full Repair and
/// on-demand from the Maintenance page. Pure BCL (System.IO.Compression) - no dependency.
/// </summary>
public sealed class ConfigBackupService
{
    private static readonly string BackupDir = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "SteamToolkit", "Backups");

    private static readonly string[] FilesToBackup = { @"config\config.vdf", @"config\loginusers.vdf" };

    private const int MaxBackupsToKeep = 5;

    private readonly SteamPathService _pathService;
    private readonly SteamProcessService _processService;

    public ConfigBackupService(SteamPathService pathService, SteamProcessService processService)
    {
        _pathService = pathService;
        _processService = processService;
    }

    /// <summary>Returns the created zip path, or null if Steam isn't installed.</summary>
    public async Task<string?> BackupAsync()
    {
        var installDir = _pathService.GetSteamInstallDir();
        if (installDir is null) return null;

        return await Task.Run(() =>
        {
            Directory.CreateDirectory(BackupDir);
            var zipPath = Path.Combine(BackupDir, $"SteamConfig_{DateTime.Now:yyyyMMdd_HHmmss}.zip");

            using (var archive = ZipFile.Open(zipPath, ZipArchiveMode.Create))
            {
                foreach (var relative in FilesToBackup)
                {
                    var full = Path.Combine(installDir, relative);
                    if (File.Exists(full))
                    {
                        archive.CreateEntryFromFile(full, Path.GetFileName(full));
                    }
                }
            }

            PruneOldBackups();
            return zipPath;
        });
    }

    /// <summary>Stops Steam first, then extracts the zip's entries back over the live config files.</summary>
    public async Task RestoreAsync(string zipPath)
    {
        var installDir = _pathService.GetSteamInstallDir()
            ?? throw new InvalidOperationException("Steam installation not found.");

        await _processService.StopAsync();

        await Task.Run(() =>
        {
            var configDir = Path.Combine(installDir, "config");
            Directory.CreateDirectory(configDir);

            using var archive = ZipFile.OpenRead(zipPath);
            foreach (var entry in archive.Entries)
            {
                if (string.IsNullOrEmpty(entry.Name)) continue;
                var destination = Path.Combine(configDir, entry.Name);
                entry.ExtractToFile(destination, overwrite: true);
            }
        });
    }

    public string? GetLatestBackupPath()
    {
        if (!Directory.Exists(BackupDir)) return null;

        return Directory.GetFiles(BackupDir, "SteamConfig_*.zip")
            .OrderByDescending(f => f, StringComparer.OrdinalIgnoreCase)
            .FirstOrDefault();
    }

    private static void PruneOldBackups()
    {
        if (!Directory.Exists(BackupDir)) return;

        var files = Directory.GetFiles(BackupDir, "SteamConfig_*.zip")
            .OrderByDescending(f => f, StringComparer.OrdinalIgnoreCase)
            .ToList();

        foreach (var old in files.Skip(MaxBackupsToKeep))
        {
            try { File.Delete(old); }
            catch { /* best-effort pruning */ }
        }
    }
}
