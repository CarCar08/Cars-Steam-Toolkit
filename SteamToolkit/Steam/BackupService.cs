using System.IO;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using SteamToolkit.Services;
using SteamToolkit.Shared.Diagnostics;
using SteamToolkit.Shared.Helpers;

namespace SteamToolkit.Steam;

/// <summary>Why a backup was taken. Safety backups are never pruned by retention.</summary>
public enum BackupKind
{
    Manual,
    PreRiskyAction,
    PreRestore,
    PreAccountSwitch,
    PreLaunchOptions
}

/// <summary>How much to include.</summary>
public enum BackupScope
{
    /// <summary>Steam's config folder only. Kilobytes.</summary>
    ConfigOnly,

    /// <summary>Adds each user's localconfig/sharedconfig. Megabytes.</summary>
    ConfigPlusUserConfig
}

public sealed record BackupEntryInfo(string Name, long Bytes, string Sha256);

/// <summary>Metadata written into every archive so a backup can be verified rather than trusted.</summary>
public sealed class BackupManifest
{
    public int SchemaVersion { get; set; } = 1;
    public string AppVersion { get; set; } = string.Empty;
    public DateTime CreatedUtc { get; set; }
    public string Kind { get; set; } = nameof(BackupKind.Manual);
    public string Scope { get; set; } = nameof(BackupScope.ConfigOnly);
    public string SteamPath { get; set; } = string.Empty;
    public List<BackupEntryInfo> Entries { get; set; } = new();
}

public sealed record BackupRecord(string Path, DateTime CreatedUtc, long Bytes, BackupKind Kind, BackupManifest? Manifest)
{
    public string FileName => System.IO.Path.GetFileName(Path);
    public string CreatedDisplay => CreatedUtc.ToLocalTime().ToString("d MMM yyyy, HH:mm");
    public string SizeDisplay => DiskReclamationService.FormatBytes(Bytes);
    public bool IsProtected => Kind is not (BackupKind.Manual or BackupKind.PreRiskyAction);
    public int FileCount => Manifest?.Entries.Count ?? 0;
}

public sealed record BackupVerifyResult(bool Ok, string Message, IReadOnlyList<string> Problems);

/// <summary>
/// Backs up and restores Steam's configuration.
/// <para>Improvements over V1's <c>ConfigBackupService</c>:</para>
/// <list type="bullet">
/// <item>Steam is stopped before a backup, not only before a restore. V1 read live files, so a
/// locked <c>config.vdf</c> made the automatic pre-risky-action backup throw - and that failure
/// was logged as a mere warning while the risky action proceeded anyway.</item>
/// <item>Every archive carries a manifest with a SHA-256 per entry, so verification is real.</item>
/// <item>A restore takes its own backup first; V1's restore was unconditional and unundoable.</item>
/// <item>An archive is never created when there is nothing to put in it. V1 produced a valid but
/// empty zip, reported success, and restoring it did nothing.</item>
/// <item>Extraction is guarded against path traversal now that entries carry subdirectories.</item>
/// </list>
/// </summary>
public sealed class BackupService
{
    private const string ManifestEntryName = "manifest.json";

    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true };

    private readonly ISteamPathProvider _paths;
    private readonly SteamSessionService _session;
    private readonly AppPaths _appPaths;

    public BackupService(ISteamPathProvider paths, SteamSessionService session, AppPaths appPaths)
    {
        _paths = paths;
        _session = session;
        _appPaths = appPaths;
    }

    public string BackupDirectory => _appPaths.BackupsDirectory;

    /// <summary>Backups on disk, newest first, ordered by real timestamp rather than filename.</summary>
    public Task<IReadOnlyList<BackupRecord>> ListAsync() => Task.Run<IReadOnlyList<BackupRecord>>(() =>
    {
        if (!Directory.Exists(BackupDirectory)) return Array.Empty<BackupRecord>();

        var records = new List<BackupRecord>();

        foreach (var file in Directory.GetFiles(BackupDirectory, "*.zip"))
        {
            try
            {
                var info = new FileInfo(file);
                var manifest = TryReadManifest(file);

                var kind = Enum.TryParse<BackupKind>(manifest?.Kind, out var parsed) ? parsed : BackupKind.Manual;
                var created = manifest?.CreatedUtc ?? info.LastWriteTimeUtc;

                records.Add(new BackupRecord(file, created, info.Length, kind, manifest));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // A backup we cannot stat is simply not listed.
            }
        }

        return records.OrderByDescending(r => r.CreatedUtc).ToList();
    });

    public async Task<OpResult<BackupRecord>> CreateAsync(
        BackupKind kind,
        BackupScope scope,
        string appVersion,
        IProgress<string>? progress = null,
        CancellationToken cancellationToken = default)
    {
        var paths = _paths.Current;
        if (!paths.IsInstalled || paths.ConfigDir is null)
        {
            return OpResult<BackupRecord>.Failure("Steam was not found, so there is nothing to back up.");
        }

        // Steam rewrites these files as it exits, so a backup taken while it runs can capture
        // a half-written state - or fail outright on a file lock.
        var wasRunning = _session.GetStatus().IsRunning;
        if (wasRunning)
        {
            progress?.Report("Closing Steam so its configuration can be copied safely...");
            var stop = await _session.StopAsync().ConfigureAwait(false);
            if (!stop.Ok) return OpResult<BackupRecord>.Failure($"Could not close Steam before backing up: {stop.Message}");
        }

        try
        {
            return await Task.Run(() => CreateArchive(paths, kind, scope, appVersion, progress, cancellationToken), cancellationToken)
                .ConfigureAwait(false);
        }
        finally
        {
            if (wasRunning)
            {
                progress?.Report("Restarting Steam...");
                await _session.StartAsync().ConfigureAwait(false);
            }
        }
    }

    private OpResult<BackupRecord> CreateArchive(
        SteamPaths paths,
        BackupKind kind,
        BackupScope scope,
        string appVersion,
        IProgress<string>? progress,
        CancellationToken cancellationToken)
    {
        var sources = CollectSources(paths, scope).ToList();

        if (sources.Count == 0)
        {
            return OpResult<BackupRecord>.Failure(
                "None of Steam's configuration files could be found, so no backup was created.");
        }

        Directory.CreateDirectory(BackupDirectory);

        var fileName = $"SteamConfig_{DateTime.Now:yyyyMMdd_HHmmss}_{kind}.zip";
        var archivePath = Path.Combine(BackupDirectory, fileName);

        var manifest = new BackupManifest
        {
            AppVersion = appVersion,
            CreatedUtc = DateTime.UtcNow,
            Kind = kind.ToString(),
            Scope = scope.ToString(),
            SteamPath = paths.InstallDir ?? string.Empty
        };

        try
        {
            using (var archive = ZipFile.Open(archivePath, ZipArchiveMode.Create))
            {
                foreach (var (entryName, sourcePath) in sources)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    progress?.Report($"Backing up {entryName}...");

                    archive.CreateEntryFromFile(sourcePath, entryName, CompressionLevel.Optimal);

                    manifest.Entries.Add(new BackupEntryInfo(
                        entryName,
                        new FileInfo(sourcePath).Length,
                        ComputeSha256(sourcePath)));
                }

                var manifestEntry = archive.CreateEntry(ManifestEntryName, CompressionLevel.Optimal);
                using var stream = manifestEntry.Open();
                using var writer = new StreamWriter(stream, Encoding.UTF8);
                writer.Write(JsonSerializer.Serialize(manifest, Json));
            }

            var record = new BackupRecord(archivePath, manifest.CreatedUtc, new FileInfo(archivePath).Length, kind, manifest);
            Prune();

            return OpResult<BackupRecord>.Success(record,
                $"Backed up {manifest.Entries.Count} file(s) to {record.FileName} ({record.SizeDisplay}).");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            TryDelete(archivePath);
            return OpResult<BackupRecord>.FromException(ex, "Could not create the backup");
        }
    }

    /// <summary>Streams every entry and recomputes its hash. This is what makes verification real.</summary>
    public Task<BackupVerifyResult> VerifyAsync(BackupRecord record) => Task.Run(() =>
    {
        var problems = new List<string>();

        try
        {
            using var archive = ZipFile.OpenRead(record.Path);

            var manifestEntry = archive.GetEntry(ManifestEntryName);
            if (manifestEntry is null)
            {
                return new BackupVerifyResult(false,
                    "This archive has no manifest, so its contents cannot be verified.", problems);
            }

            BackupManifest? manifest;
            using (var stream = manifestEntry.Open())
            {
                manifest = JsonSerializer.Deserialize<BackupManifest>(stream, Json);
            }

            if (manifest is null)
            {
                return new BackupVerifyResult(false, "The manifest in this archive could not be read.", problems);
            }

            foreach (var expected in manifest.Entries)
            {
                var entry = archive.GetEntry(expected.Name);
                if (entry is null)
                {
                    problems.Add($"'{expected.Name}' is listed in the manifest but missing from the archive.");
                    continue;
                }

                using var entryStream = entry.Open();
                var actual = Convert.ToHexString(SHA256.HashData(ReadAll(entryStream))).ToLowerInvariant();

                if (!string.Equals(actual, expected.Sha256, StringComparison.OrdinalIgnoreCase))
                {
                    problems.Add($"'{expected.Name}' does not match its recorded checksum.");
                }
            }

            return problems.Count == 0
                ? new BackupVerifyResult(true, $"All {manifest.Entries.Count} file(s) verified successfully.", problems)
                : new BackupVerifyResult(false, $"{problems.Count} problem(s) found in this backup.", problems);
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or JsonException or UnauthorizedAccessException)
        {
            return new BackupVerifyResult(false, $"Could not verify this backup: {ex.Message}", problems);
        }
    });

    /// <summary>
    /// Restores a backup over the live configuration, taking a safety backup of the current
    /// state first so a restore is itself undoable.
    /// </summary>
    public async Task<OpResult> RestoreAsync(
        BackupRecord record,
        string appVersion,
        IProgress<string>? progress = null,
        CancellationToken cancellationToken = default)
    {
        var paths = _paths.Current;
        if (!paths.IsInstalled || paths.InstallDir is null)
        {
            return OpResult.Failure("Steam was not found, so a backup cannot be restored.");
        }

        progress?.Report("Verifying the backup before restoring...");
        var verify = await VerifyAsync(record).ConfigureAwait(false);
        if (!verify.Ok) return OpResult.Failure($"Refusing to restore: {verify.Message}");

        progress?.Report("Taking a safety backup of your current configuration...");
        var safety = await CreateAsync(BackupKind.PreRestore, BackupScope.ConfigOnly, appVersion, progress, cancellationToken)
            .ConfigureAwait(false);

        if (!safety.Ok)
        {
            return OpResult.Failure($"Refusing to restore because the safety backup failed: {safety.Message}");
        }

        var wasRunning = _session.GetStatus().IsRunning;
        if (wasRunning)
        {
            progress?.Report("Closing Steam...");
            var stop = await _session.StopAsync().ConfigureAwait(false);
            if (!stop.Ok) return OpResult.Failure($"Could not close Steam before restoring: {stop.Message}");
        }

        try
        {
            return await Task.Run(() => Extract(record, paths.InstallDir!, progress, cancellationToken), cancellationToken)
                .ConfigureAwait(false);
        }
        finally
        {
            if (wasRunning)
            {
                progress?.Report("Restarting Steam...");
                await _session.StartAsync().ConfigureAwait(false);
            }
        }
    }

    private static OpResult Extract(BackupRecord record, string installDir, IProgress<string>? progress, CancellationToken cancellationToken)
    {
        try
        {
            using var archive = ZipFile.OpenRead(record.Path);
            var restored = 0;

            foreach (var entry in archive.Entries)
            {
                cancellationToken.ThrowIfCancellationRequested();

                if (string.Equals(entry.Name, ManifestEntryName, StringComparison.OrdinalIgnoreCase)) continue;
                if (string.IsNullOrEmpty(entry.Name)) continue;

                var destination = Path.GetFullPath(Path.Combine(installDir, entry.FullName));

                // Zip-slip guard. Entries now carry subdirectories, so a crafted archive could
                // otherwise write outside the Steam folder entirely.
                if (!PathUtil.IsUnder(destination, installDir))
                {
                    return OpResult.Failure($"Refusing to restore: '{entry.FullName}' points outside the Steam folder.");
                }

                Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
                entry.ExtractToFile(destination, overwrite: true);
                restored++;

                progress?.Report($"Restored {entry.FullName}");
            }

            return OpResult.Success($"Restored {restored} file(s) from {record.FileName}.");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            return OpResult.FromException(ex, "Could not restore the backup");
        }
    }

    public Task<OpResult> DeleteAsync(BackupRecord record) => Task.Run(() =>
    {
        try
        {
            File.Delete(record.Path);
            return OpResult.Success($"Deleted {record.FileName}.");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return OpResult.FromException(ex, $"Could not delete {record.FileName}");
        }
    });

    /// <summary>Files that go into an archive, as (entry name, source path) pairs.</summary>
    private static IEnumerable<(string EntryName, string SourcePath)> CollectSources(SteamPaths paths, BackupScope scope)
    {
        foreach (var name in new[] { "config.vdf", "loginusers.vdf", "libraryfolders.vdf" })
        {
            var path = Path.Combine(paths.ConfigDir!, name);
            if (File.Exists(path)) yield return ($"config/{name}", path);
        }

        var steamAppsLibraryFolders = Path.Combine(paths.SteamAppsDir!, "libraryfolders.vdf");
        if (File.Exists(steamAppsLibraryFolders)) yield return ("steamapps/libraryfolders.vdf", steamAppsLibraryFolders);

        if (scope != BackupScope.ConfigPlusUserConfig || paths.UserDataDir is null || !Directory.Exists(paths.UserDataDir))
        {
            yield break;
        }

        string[] userDirs;
        try
        {
            userDirs = Directory.GetDirectories(paths.UserDataDir);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            yield break;
        }

        foreach (var userDir in userDirs)
        {
            var accountId = Path.GetFileName(userDir);

            foreach (var name in new[] { "localconfig.vdf", "sharedconfig.vdf" })
            {
                var path = Path.Combine(userDir, "config", name);
                if (File.Exists(path)) yield return ($"userdata/{accountId}/config/{name}", path);
            }
        }
    }

    /// <summary>
    /// Trims routine backups to the retention limit. Safety backups taken before a restore,
    /// account switch or launch-options edit are never pruned - those are exactly the ones
    /// needed when something has gone wrong.
    /// </summary>
    private void Prune(int keep = 10)
    {
        try
        {
            if (!Directory.Exists(BackupDirectory)) return;

            var prunable = Directory.GetFiles(BackupDirectory, "*.zip")
                .Select(f => new FileInfo(f))
                .Where(f => !IsProtectedFileName(f.Name))
                .OrderByDescending(f => f.LastWriteTimeUtc)
                .Skip(keep)
                .ToList();

            foreach (var file in prunable) TryDelete(file.FullName);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Pruning is best-effort; failing to tidy up must never fail a backup.
        }
    }

    private static bool IsProtectedFileName(string fileName) =>
        fileName.Contains(nameof(BackupKind.PreRestore), StringComparison.OrdinalIgnoreCase)
        || fileName.Contains(nameof(BackupKind.PreAccountSwitch), StringComparison.OrdinalIgnoreCase)
        || fileName.Contains(nameof(BackupKind.PreLaunchOptions), StringComparison.OrdinalIgnoreCase);

    private static BackupManifest? TryReadManifest(string archivePath)
    {
        try
        {
            using var archive = ZipFile.OpenRead(archivePath);
            var entry = archive.GetEntry(ManifestEntryName);
            if (entry is null) return null;

            using var stream = entry.Open();
            return JsonSerializer.Deserialize<BackupManifest>(stream, Json);
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or JsonException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    private static string ComputeSha256(string path)
    {
        using var stream = File.OpenRead(path);
        return Convert.ToHexString(SHA256.HashData(stream)).ToLowerInvariant();
    }

    private static byte[] ReadAll(Stream stream)
    {
        using var buffer = new MemoryStream();
        stream.CopyTo(buffer);
        return buffer.ToArray();
    }

    private static void TryDelete(string path)
    {
        try
        {
            if (File.Exists(path)) File.Delete(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Nothing useful to do.
        }
    }
}
