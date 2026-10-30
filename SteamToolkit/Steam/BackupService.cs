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
/// <item>Extraction is guarded against path traversal now that entries carry subdirectories,
/// and writes only the files the manifest lists, after re-checking each one's checksum.</item>
/// <item>A backup that guards an edit leaves Steam closed until the edit is done
/// (<see cref="RunWithSteamClosedAsync"/>). Restarting Steam straight after the backup made the
/// edit that followed either refuse ("close Steam first") or land on a live Steam that would
/// overwrite it on exit.</item>
/// </list>
/// </summary>
public sealed class BackupService
{
    private const string ManifestEntryName = "manifest.json";

    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true };

    private readonly ISteamPathProvider _paths;
    private readonly ISteamSession _session;
    private readonly AppPaths _appPaths;

    public BackupService(ISteamPathProvider paths, ISteamSession session, AppPaths appPaths)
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

    /// <summary>
    /// Takes a backup on its own, closing Steam for the copy and starting it again afterwards.
    /// When the backup guards a change to Steam's files, use <see cref="RunWithSteamClosedAsync"/>
    /// instead so Steam stays closed until the change is made.
    /// </summary>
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

        // Two backups of the same kind in one second would share a name, and the second one's
        // "file exists" failure then deleted the first in the catch below.
        var stem = $"SteamConfig_{DateTime.Now:yyyyMMdd_HHmmss}_{kind}";
        var archivePath = Path.Combine(BackupDirectory, stem + ".zip");
        for (var n = 2; File.Exists(archivePath); n++)
        {
            archivePath = Path.Combine(BackupDirectory, $"{stem}_{n}.zip");
        }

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
                var actual = Sha256Hex(ReadAll(entryStream));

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
    /// Closes Steam if it is running, takes a safety backup, runs <paramref name="edit"/> while
    /// Steam is still closed, then starts Steam again once if it had been running.
    /// <para>The edit only runs when the backup succeeded, and Steam is started again whether the
    /// edit succeeded or not.</para>
    /// </summary>
    public async Task<OpResult> RunWithSteamClosedAsync(
        BackupKind kind,
        BackupScope scope,
        string appVersion,
        Func<BackupRecord, Task<OpResult>> edit,
        string restartArguments = "",
        IProgress<string>? progress = null,
        CancellationToken cancellationToken = default)
    {
        var paths = _paths.Current;
        if (!paths.IsInstalled || paths.ConfigDir is null)
        {
            return OpResult.Failure("Steam was not found, so nothing was changed.");
        }

        var wasRunning = _session.GetStatus().IsRunning;
        if (wasRunning)
        {
            progress?.Report("Closing Steam...");
            var stop = await _session.StopAsync().ConfigureAwait(false);
            if (!stop.Ok) return OpResult.Failure($"Could not close Steam, so nothing was changed: {stop.Message}");
        }

        var result = OpResult.Failure("Nothing was changed.");
        try
        {
            progress?.Report("Taking a safety backup...");
            var backup = await Task.Run(() => CreateArchive(paths, kind, scope, appVersion, progress, cancellationToken), cancellationToken)
                .ConfigureAwait(false);

            if (backup.Ok)
            {
                progress?.Report($"Safety backup saved as {backup.Value!.FileName}.");
                result = await edit(backup.Value!).ConfigureAwait(false);
            }
            else
            {
                result = OpResult.Failure($"The safety backup failed, so nothing was changed: {backup.Message}");
            }
        }
        finally
        {
            // In a finally so an exception from the edit can't leave Steam closed.
            if (wasRunning)
            {
                progress?.Report("Starting Steam again...");
                var start = await _session.StartAsync(restartArguments).ConfigureAwait(false);
                if (!start.Ok) result = OpResult.Failure($"{result.Message} Steam did not start again: {start.Message}");
            }
        }

        return result;
    }

    /// <summary>
    /// Restores a backup over the live configuration, taking a safety backup of the current
    /// state first so a restore is itself undoable. Steam is closed once and started again once.
    /// </summary>
    public async Task<OpResult> RestoreAsync(
        BackupRecord record,
        string appVersion,
        IProgress<string>? progress = null,
        string restartArguments = "",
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

        // The safety copy covers everything the restore can overwrite: a backup that includes
        // per-user configs gets a safety copy that includes them too.
        var scope = Enum.TryParse<BackupScope>(record.Manifest?.Scope, out var parsed) ? parsed : BackupScope.ConfigOnly;
        string installDir = paths.InstallDir;

        return await RunWithSteamClosedAsync(
            BackupKind.PreRestore,
            scope,
            appVersion,
            _ => Task.Run(() => Extract(record, installDir, progress, cancellationToken), cancellationToken),
            restartArguments,
            progress,
            cancellationToken).ConfigureAwait(false);
    }

    private static OpResult Extract(BackupRecord record, string installDir, IProgress<string>? progress, CancellationToken cancellationToken)
    {
        try
        {
            using var archive = ZipFile.OpenRead(record.Path);

            var manifest = ReadManifest(archive);
            if (manifest is null) return OpResult.Failure("Refusing to restore: this archive has no readable manifest.");

            // Only what the manifest lists, and only bytes that still match its checksums. An entry
            // added to the zip afterwards (an .exe, say) is never written into the Steam folder.
            var plan = new List<(string Name, string Destination, byte[] Bytes)>();

            foreach (var expected in manifest.Entries)
            {
                cancellationToken.ThrowIfCancellationRequested();

                var destination = Path.GetFullPath(Path.Combine(installDir, expected.Name));

                // Zip-slip guard. Entries carry subdirectories, so a crafted manifest could
                // otherwise write outside the Steam folder entirely.
                if (!PathUtil.IsUnder(destination, installDir))
                {
                    return OpResult.Failure($"Refusing to restore: '{expected.Name}' points outside the Steam folder.");
                }

                var entry = archive.GetEntry(expected.Name);
                if (entry is null) return OpResult.Failure($"Refusing to restore: '{expected.Name}' is missing from the archive.");

                byte[] bytes;
                using (var stream = entry.Open()) bytes = ReadAll(stream);

                if (!string.Equals(Sha256Hex(bytes), expected.Sha256, StringComparison.OrdinalIgnoreCase))
                {
                    return OpResult.Failure($"Refusing to restore: '{expected.Name}' does not match its recorded checksum.");
                }

                plan.Add((expected.Name, destination, bytes));
            }

            // Nothing is written until every entry has checked out.
            foreach (var (name, destination, bytes) in plan)
            {
                cancellationToken.ThrowIfCancellationRequested();

                Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
                File.WriteAllBytes(destination, bytes);
                progress?.Report($"Restored {name}");
            }

            var listed = new HashSet<string>(manifest.Entries.Select(e => e.Name), StringComparer.OrdinalIgnoreCase);
            var ignored = archive.Entries.Count(e =>
                !string.IsNullOrEmpty(e.Name)
                && !string.Equals(e.FullName, ManifestEntryName, StringComparison.OrdinalIgnoreCase)
                && !listed.Contains(e.FullName));

            return OpResult.Success(ignored == 0
                ? $"Restored {plan.Count} file(s) from {record.FileName}."
                : $"Restored {plan.Count} file(s) from {record.FileName}. Ignored {ignored} file(s) the backup's manifest doesn't list.");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException or JsonException)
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
    /// <para>Manual and pre-risky-action backups each keep their own <paramref name="keep"/>
    /// newest, so a run of manual backups can't push out the copy taken before a cache clear or
    /// a library removal.</para>
    /// </summary>
    private void Prune(int keep = 10)
    {
        try
        {
            if (!Directory.Exists(BackupDirectory)) return;

            var prunable = Directory.GetFiles(BackupDirectory, "*.zip")
                .Select(f => new FileInfo(f))
                .Where(f => !IsProtectedFileName(f.Name))
                .GroupBy(f => f.Name.Contains(nameof(BackupKind.PreRiskyAction), StringComparison.OrdinalIgnoreCase))
                .SelectMany(group => group.OrderByDescending(f => f.LastWriteTimeUtc).Skip(keep))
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
            return ReadManifest(archive);
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or JsonException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    private static BackupManifest? ReadManifest(ZipArchive archive)
    {
        var entry = archive.GetEntry(ManifestEntryName);
        if (entry is null) return null;

        using var stream = entry.Open();
        return JsonSerializer.Deserialize<BackupManifest>(stream, Json);
    }

    private static string Sha256Hex(byte[] bytes) => Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();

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
