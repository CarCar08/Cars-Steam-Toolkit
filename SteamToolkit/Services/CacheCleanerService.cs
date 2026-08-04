using System.IO;

namespace SteamToolkit.Services;

public sealed record CacheClearResult(int FilesDeleted, int FoldersSkipped, long BytesFreed);

/// <summary>
/// Clears known-safe Steam web/browser cache subfolders. Stops Steam first (files are
/// locked while it's running), only touches an explicit allowlist, and logs every path
/// before deleting so behavior is fully auditable.
/// </summary>
public sealed class CacheCleanerService
{
    private static readonly string[] SafeCacheSubfolders =
    {
        @"appcache\httpcache",
        @"config\htmlcache",
        @"steamapps\.gpucache"
    };

    private readonly SteamProcessService _processService;

    public CacheCleanerService(SteamProcessService processService)
    {
        _processService = processService;
    }

    public async Task<CacheClearResult> ClearWebCacheAsync(string steamInstallDir, Action<string> logPath)
    {
        await _processService.StopAsync();

        return await Task.Run(() =>
        {
            int filesDeleted = 0;
            int foldersSkipped = 0;
            long bytesFreed = 0;

            foreach (var relative in SafeCacheSubfolders)
            {
                var folder = Path.Combine(steamInstallDir, relative);
                if (!Directory.Exists(folder))
                {
                    foldersSkipped++;
                    continue;
                }

                logPath($"Clearing: {folder}");

                foreach (var file in SafeEnumerateFiles(folder))
                {
                    try
                    {
                        var info = new FileInfo(file);
                        long size = 0;
                        try { size = info.Length; } catch { /* best-effort */ }

                        logPath($"  delete file: {file}");
                        File.Delete(file);
                        filesDeleted++;
                        bytesFreed += size;
                    }
                    catch (Exception ex)
                    {
                        logPath($"  skipped (locked/inaccessible): {file} ({ex.Message})");
                    }
                }

                foreach (var dir in SafeEnumerateDirectoriesDeepestFirst(folder))
                {
                    try
                    {
                        if (Directory.Exists(dir) && Directory.GetFileSystemEntries(dir).Length == 0)
                        {
                            logPath($"  delete empty folder: {dir}");
                            Directory.Delete(dir);
                        }
                    }
                    catch (Exception ex)
                    {
                        logPath($"  skipped folder: {dir} ({ex.Message})");
                    }
                }
            }

            return new CacheClearResult(filesDeleted, foldersSkipped, bytesFreed);
        });
    }

    private static IEnumerable<string> SafeEnumerateFiles(string root)
    {
        try
        {
            return Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories);
        }
        catch
        {
            return Array.Empty<string>();
        }
    }

    private static IEnumerable<string> SafeEnumerateDirectoriesDeepestFirst(string root)
    {
        try
        {
            return Directory.EnumerateDirectories(root, "*", SearchOption.AllDirectories)
                .OrderByDescending(d => d.Length);
        }
        catch
        {
            return Array.Empty<string>();
        }
    }
}
