using System.Diagnostics;
using System.IO;
using System.Windows.Threading;
using SteamToolkit.Models;
using SteamToolkit.Services;
using SteamToolkit.Shared.Helpers;

namespace SteamToolkit.ViewModels;

public sealed class MaintenanceViewModel : ViewModelBase
{
    private const long LowDiskThresholdBytes = 2L * 1024 * 1024 * 1024; // ~2 GB

    private readonly SteamPathService _pathService;
    private readonly SteamProcessService _processService;
    private readonly CacheCleanerService _cacheCleanerService;
    private readonly SteamStatusService _statusService;
    private readonly ConfigBackupService _configBackupService;
    private readonly AppSettings _appSettings;
    private readonly Action<string, LogLevel> _log;
    private readonly DispatcherTimer _statusTimer;

    public AsyncRelayCommand ClearWebCacheCommand { get; }
    public AsyncRelayCommand VerifyClientFilesCommand { get; }
    public AsyncRelayCommand FullRepairCommand { get; }
    public AsyncRelayCommand BackupNowCommand { get; }
    public RelayCommand RequestRestoreCommand { get; }
    public RelayCommand CancelRestoreCommand { get; }
    public AsyncRelayCommand ConfirmRestoreCommand { get; }

    private bool _isStoreReachable;
    public bool IsStoreReachable
    {
        get => _isStoreReachable;
        set => SetProperty(ref _isStoreReachable, value);
    }

    private bool _isCommunityReachable;
    public bool IsCommunityReachable
    {
        get => _isCommunityReachable;
        set => SetProperty(ref _isCommunityReachable, value);
    }

    private string _storeStatusText = "Store: checking...";
    public string StoreStatusText
    {
        get => _storeStatusText;
        set => SetProperty(ref _storeStatusText, value);
    }

    private string _communityStatusText = "Community: checking...";
    public string CommunityStatusText
    {
        get => _communityStatusText;
        set => SetProperty(ref _communityStatusText, value);
    }

    private bool _isLowDiskSpace;
    public bool IsLowDiskSpace
    {
        get => _isLowDiskSpace;
        set => SetProperty(ref _isLowDiskSpace, value);
    }

    private string _lowDiskSpaceText = string.Empty;
    public string LowDiskSpaceText
    {
        get => _lowDiskSpaceText;
        set => SetProperty(ref _lowDiskSpaceText, value);
    }

    private bool _isConfirmingRestore;
    public bool IsConfirmingRestore
    {
        get => _isConfirmingRestore;
        set => SetProperty(ref _isConfirmingRestore, value);
    }

    public MaintenanceViewModel(
        SteamPathService pathService,
        SteamProcessService processService,
        CacheCleanerService cacheCleanerService,
        SteamStatusService statusService,
        ConfigBackupService configBackupService,
        AppSettings appSettings,
        Action<string, LogLevel> log)
    {
        _pathService = pathService;
        _processService = processService;
        _cacheCleanerService = cacheCleanerService;
        _statusService = statusService;
        _configBackupService = configBackupService;
        _appSettings = appSettings;
        _log = log;

        ClearWebCacheCommand = new AsyncRelayCommand(ClearWebCacheAsync);
        VerifyClientFilesCommand = new AsyncRelayCommand(VerifyClientFilesAsync);
        FullRepairCommand = new AsyncRelayCommand(FullRepairAsync);
        BackupNowCommand = new AsyncRelayCommand(BackupNowAsync);
        RequestRestoreCommand = new RelayCommand(() => IsConfirmingRestore = true);
        CancelRestoreCommand = new RelayCommand(() => IsConfirmingRestore = false);
        ConfirmRestoreCommand = new AsyncRelayCommand(RestoreLastBackupAsync);

        _statusTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(30) };
        _statusTimer.Tick += async (_, _) =>
        {
            await RefreshServerStatusAsync();
            RefreshDiskSpace();
        };
        _statusTimer.Start();

        _ = RefreshServerStatusAsync();
        RefreshDiskSpace();
    }

    private async Task ClearWebCacheAsync()
    {
        var installDir = _pathService.GetSteamInstallDir();
        if (installDir is null)
        {
            _log("Cannot clear cache: Steam installation not found.", LogLevel.Warning);
            return;
        }

        await BackupConfigIfEnabledAsync();

        _log("Clearing Steam web cache (Steam will be stopped first)...", LogLevel.Info);
        try
        {
            var result = await _cacheCleanerService.ClearWebCacheAsync(installDir, path => _log(path, LogLevel.Info));
            _log($"Cache clear complete: {result.FilesDeleted} file(s) deleted, {Shared.Converters.BytesToHumanReadableConverter.FormatBytes(result.BytesFreed)} freed.", LogLevel.Success);
        }
        catch (Exception ex)
        {
            _log($"Cache clear failed: {ex.Message}", LogLevel.Error);
        }
    }

    private Task VerifyClientFilesAsync() => Task.Run(() =>
    {
        var exe = _pathService.GetSteamExePath();
        if (exe is null)
        {
            _log("Cannot verify client files: Steam executable not found.", LogLevel.Warning);
            return;
        }

        try
        {
            _log("Launching Steam client file verification (steam.exe -verify)...", LogLevel.Info);
            Process.Start(new ProcessStartInfo(exe) { Arguments = "-verify", UseShellExecute = true });
            _log("Verification triggered - watch Steam's own repair splash.", LogLevel.Success);
        }
        catch (Exception ex)
        {
            _log($"Failed to trigger verification: {ex.Message}", LogLevel.Error);
        }
    });

    private async Task FullRepairAsync()
    {
        _log("Full Repair started: Stop -> Clear Cache -> Verify -> Restart.", LogLevel.Info);

        await BackupConfigIfEnabledAsync();

        try
        {
            _log("Full Repair [1/4]: Stopping Steam...", LogLevel.Info);
            await _processService.StopAsync();
            _log("Full Repair [1/4]: Steam stopped.", LogLevel.Success);
        }
        catch (Exception ex)
        {
            _log($"Full Repair [1/4] failed: {ex.Message}", LogLevel.Error);
        }

        try
        {
            _log("Full Repair [2/4]: Clearing web cache...", LogLevel.Info);
            var installDir = _pathService.GetSteamInstallDir();
            if (installDir is not null)
            {
                var result = await _cacheCleanerService.ClearWebCacheAsync(installDir, path => _log(path, LogLevel.Info));
                _log($"Full Repair [2/4]: Cache cleared ({result.FilesDeleted} file(s)).", LogLevel.Success);
            }
            else
            {
                _log("Full Repair [2/4] skipped: Steam installation not found.", LogLevel.Warning);
            }
        }
        catch (Exception ex)
        {
            _log($"Full Repair [2/4] failed: {ex.Message}", LogLevel.Error);
        }

        try
        {
            _log("Full Repair [3/4]: Verifying client files...", LogLevel.Info);
            await VerifyClientFilesAsync();
            _log("Full Repair [3/4]: Verification triggered.", LogLevel.Success);
        }
        catch (Exception ex)
        {
            _log($"Full Repair [3/4] failed: {ex.Message}", LogLevel.Error);
        }

        try
        {
            _log("Full Repair [4/4]: Restarting Steam...", LogLevel.Info);
            await _processService.RestartAsync();
            _log("Full Repair [4/4]: Steam restarted.", LogLevel.Success);
        }
        catch (Exception ex)
        {
            _log($"Full Repair [4/4] failed: {ex.Message}", LogLevel.Error);
        }

        _log("Full Repair complete.", LogLevel.Success);
    }

    private async Task BackupConfigIfEnabledAsync()
    {
        if (!_appSettings.AutoBackupBeforeRiskyActions) return;

        try
        {
            _log("Backing up Steam config before risky action...", LogLevel.Info);
            var path = await _configBackupService.BackupAsync();
            _log(path is not null
                ? $"Config backup saved: {Path.GetFileName(path)}"
                : "Config backup skipped: Steam installation not found.", path is not null ? LogLevel.Success : LogLevel.Warning);
        }
        catch (Exception ex)
        {
            _log($"Config backup failed: {ex.Message}", LogLevel.Warning);
        }
    }

    private async Task BackupNowAsync()
    {
        _log("Backing up Steam config...", LogLevel.Info);
        try
        {
            var path = await _configBackupService.BackupAsync();
            if (path is not null) _log($"Backup saved: {path}", LogLevel.Success);
            else _log("Backup failed: Steam installation not found.", LogLevel.Warning);
        }
        catch (Exception ex)
        {
            _log($"Backup failed: {ex.Message}", LogLevel.Error);
        }
    }

    private async Task RestoreLastBackupAsync()
    {
        IsConfirmingRestore = false;

        var latest = _configBackupService.GetLatestBackupPath();
        if (latest is null)
        {
            _log("No backup found to restore.", LogLevel.Warning);
            return;
        }

        _log($"Restoring config from {Path.GetFileName(latest)} (Steam will be stopped first)...", LogLevel.Info);
        try
        {
            await _configBackupService.RestoreAsync(latest);
            _log("Config restore complete.", LogLevel.Success);
        }
        catch (Exception ex)
        {
            _log($"Restore failed: {ex.Message}", LogLevel.Error);
        }
    }

    private void RefreshDiskSpace()
    {
        try
        {
            var installDir = _pathService.GetSteamInstallDir();
            if (installDir is null)
            {
                IsLowDiskSpace = false;
                return;
            }

            var root = Path.GetPathRoot(installDir);
            if (string.IsNullOrEmpty(root))
            {
                IsLowDiskSpace = false;
                return;
            }

            var drive = new DriveInfo(root);
            if (drive.AvailableFreeSpace < LowDiskThresholdBytes)
            {
                LowDiskSpaceText = $"Low disk space ({Shared.Converters.BytesToHumanReadableConverter.FormatBytes(drive.AvailableFreeSpace)} free)";
                IsLowDiskSpace = true;
            }
            else
            {
                IsLowDiskSpace = false;
            }
        }
        catch
        {
            IsLowDiskSpace = false;
        }
    }

    private async Task RefreshServerStatusAsync()
    {
        var store = await _statusService.CheckStoreReachableAsync();
        var community = await _statusService.CheckCommunityReachableAsync();

        IsStoreReachable = store;
        IsCommunityReachable = community;
        StoreStatusText = store ? "Store: Online" : "Store: Unreachable";
        CommunityStatusText = community ? "Community: Online" : "Community: Unreachable";
    }
}
