using System.IO;
using SteamToolkit.Shared.Collections;
using SteamToolkit.Shared.Diagnostics;
using SteamToolkit.Shared.Helpers;
using SteamToolkit.Steam;

namespace SteamToolkit.ViewModels;

/// <summary>Repair tools, server status and backup management.</summary>
public sealed class MaintenancePageViewModel : PageViewModelBase
{
    private bool _isStoreOnline;
    private bool _isCommunityOnline;
    private string _storeStatus = "Checking...";
    private string _communityStatus = "Checking...";
    private bool _isLowDiskSpace;
    private string _lowDiskMessage = string.Empty;
    private BackupRecord? _selectedBackup;
    private bool _isConfirmingRestore;

    public MaintenancePageViewModel(AppServices services) : base(services)
    {
        VerifyCommand = new AsyncRelayCommand(() => RunAsync("Verifying Steam's files",
            () => Services.Session.VerifyClientFilesAsync()));

        FullRepairCommand = new AsyncRelayCommand(FullRepairAsync);
        RefreshStatusCommand = new AsyncRelayCommand(RefreshServerStatusAsync);
        BackupNowCommand = new AsyncRelayCommand(BackupNowAsync);
        RefreshBackupsCommand = new AsyncRelayCommand(RefreshBackupsAsync);
        VerifyBackupCommand = new AsyncRelayCommand(VerifySelectedBackupAsync);
        RequestRestoreCommand = new RelayCommand(_ => IsConfirmingRestore = SelectedBackup is not null);
        CancelRestoreCommand = new RelayCommand(_ => IsConfirmingRestore = false);
        ConfirmRestoreCommand = new AsyncRelayCommand(RestoreSelectedAsync);
        DeleteBackupCommand = new AsyncRelayCommand(DeleteSelectedAsync);
        OpenBackupFolderCommand = new RelayCommand(_ =>
            Log.Result(Services.Uri.OpenFolder(Services.Backups.BackupDirectory, "the backups folder")));
    }

    public override string Key => "maintenance";
    public override string Title => "Maintenance";
    public override string Subtitle => "Repair Steam, check its servers, and manage configuration backups.";

    public BulkObservableCollection<BackupRecord> Backups { get; } = new();

    public bool IsStoreOnline
    {
        get => _isStoreOnline;
        private set => SetProperty(ref _isStoreOnline, value);
    }

    public bool IsCommunityOnline
    {
        get => _isCommunityOnline;
        private set => SetProperty(ref _isCommunityOnline, value);
    }

    public string StoreStatus
    {
        get => _storeStatus;
        private set => SetProperty(ref _storeStatus, value);
    }

    public string CommunityStatus
    {
        get => _communityStatus;
        private set => SetProperty(ref _communityStatus, value);
    }

    /// <summary>
    /// Shown inline rather than as a modal, matching the rest of the UI. Verification can
    /// download a lot of data, so a nearly-full drive is worth flagging before starting.
    /// </summary>
    public bool IsLowDiskSpace
    {
        get => _isLowDiskSpace;
        private set => SetProperty(ref _isLowDiskSpace, value);
    }

    public string LowDiskMessage
    {
        get => _lowDiskMessage;
        private set => SetProperty(ref _lowDiskMessage, value);
    }

    public BackupRecord? SelectedBackup
    {
        get => _selectedBackup;
        set
        {
            if (SetProperty(ref _selectedBackup, value))
            {
                IsConfirmingRestore = false;
                OnPropertyChanged(nameof(HasSelectedBackup));

                // The confirmation text names the specific backup, so it has to refresh with
                // the selection - otherwise the prompt describes the previously selected file.
                OnPropertyChanged(nameof(RestoreConfirmMessage));
            }
        }
    }

    public bool HasSelectedBackup => SelectedBackup is not null;

    public bool IsConfirmingRestore
    {
        get => _isConfirmingRestore;
        private set => SetProperty(ref _isConfirmingRestore, value);
    }

    public string RestoreConfirmMessage => SelectedBackup is null
        ? string.Empty
        : $"Restore '{SelectedBackup.FileName}' from {SelectedBackup.CreatedDisplay}? Your current configuration will be backed up first.";

    public AsyncRelayCommand VerifyCommand { get; }
    public AsyncRelayCommand FullRepairCommand { get; }
    public AsyncRelayCommand RefreshStatusCommand { get; }
    public AsyncRelayCommand BackupNowCommand { get; }
    public AsyncRelayCommand RefreshBackupsCommand { get; }
    public AsyncRelayCommand VerifyBackupCommand { get; }
    public RelayCommand RequestRestoreCommand { get; }
    public RelayCommand CancelRestoreCommand { get; }
    public AsyncRelayCommand ConfirmRestoreCommand { get; }
    public AsyncRelayCommand DeleteBackupCommand { get; }
    public RelayCommand OpenBackupFolderCommand { get; }

    protected override async Task OnActivatedAsync()
    {
        CheckDiskSpace();
        await RefreshBackupsAsync().ConfigureAwait(true);
        await RefreshServerStatusAsync().ConfigureAwait(true);
    }

    /// <summary>
    /// Stop -> back up -> clear caches -> restart -> verify.
    ///
    /// <para>The ordering matters and is the fix for a real V1 bug: it ran verification at step
    /// 3 and then a restart at step 4. Because <c>steam.exe -verify</c> starts Steam itself, the
    /// restart killed the verification three lines after starting it, so Full Repair never
    /// actually verified anything - while still reporting "Full Repair complete." as a success
    /// even when every step had errored.</para>
    /// </summary>
    private async Task FullRepairAsync()
    {
        if (IsBusy) return;

        IsBusy = true;
        var failures = 0;

        try
        {
            Log.Info("Full Repair started.");

            BusyMessage = "Step 1 of 5: closing Steam...";
            var stop = await Services.Session.StopAsync().ConfigureAwait(true);
            Log.Result(stop);
            if (!stop.Ok) failures++;

            BusyMessage = "Step 2 of 5: backing up your configuration...";
            var backup = await Services.Backups.CreateAsync(
                BackupKind.PreRiskyAction, BackupScope.ConfigOnly, Services.AppInfo.Version).ConfigureAwait(true);
            Log.Result(backup.AsUntyped());
            if (!backup.Ok) failures++;

            BusyMessage = "Step 3 of 5: clearing caches...";
            var safeTargets = Services.Disk.GetTargets().Where(t => t.Tier == RiskTier.Safe).ToList();
            var clean = await Services.Disk.CleanAsync(safeTargets).ConfigureAwait(true);
            Log.Success($"Cleared {clean.FilesDeleted} cached file(s), freeing {DiskReclamationService.FormatBytes(clean.BytesFreed)}.");

            BusyMessage = "Step 4 of 5: restarting Steam...";
            var start = await Services.Session.StartAsync(Services.CurrentSettings.CustomLaunchArguments).ConfigureAwait(true);
            Log.Result(start);
            if (!start.Ok) failures++;

            // Verification runs last precisely because it starts Steam itself.
            BusyMessage = "Step 5 of 5: verifying Steam's files...";
            var verify = await Services.Session.VerifyClientFilesAsync().ConfigureAwait(true);
            Log.Result(verify);
            if (!verify.Ok) failures++;

            // The final message reflects what actually happened.
            if (failures == 0) Log.Success("Full Repair finished successfully.");
            else Log.Warning($"Full Repair finished with {failures} step(s) that did not succeed. See above.");
        }
        catch (Exception ex)
        {
            Log.Error($"Full Repair stopped unexpectedly: {ex.Message}");
        }
        finally
        {
            IsBusy = false;
            BusyMessage = string.Empty;
        }
    }

    /// <summary>
    /// Checks server reachability. Wrapped so a failure can never escape - V1 ran this from an
    /// <c>async void</c> timer with no try/catch, so an unexpected exception reached the global
    /// handler and popped a message box every thirty seconds.
    /// </summary>
    public async Task RefreshServerStatusAsync()
    {
        try
        {
            var results = await Services.ServerStatus.CheckAllAsync().ConfigureAwait(true);

            var store = results.FirstOrDefault(r => r.Name.Contains("Store", StringComparison.Ordinal));
            var community = results.FirstOrDefault(r => r.Name.Contains("Community", StringComparison.Ordinal));

            if (store is not null)
            {
                IsStoreOnline = store.IsOnline;
                StoreStatus = store.Detail;
            }

            if (community is not null)
            {
                IsCommunityOnline = community.IsOnline;
                CommunityStatus = community.Detail;
            }
        }
        catch (Exception ex)
        {
            IsStoreOnline = false;
            IsCommunityOnline = false;
            StoreStatus = CommunityStatus = $"Could not check: {ex.Message}";
        }
    }

    private void CheckDiskSpace()
    {
        try
        {
            var installDir = Services.SteamPaths.Current.InstallDir;
            if (installDir is null) return;

            var root = Path.GetPathRoot(installDir);
            if (string.IsNullOrEmpty(root)) return;

            var drive = new DriveInfo(root);
            if (!drive.IsReady) return;

            var thresholdBytes = (long)Services.CurrentSettings.LowDiskThresholdGb * 1024 * 1024 * 1024;

            IsLowDiskSpace = thresholdBytes > 0 && drive.AvailableFreeSpace < thresholdBytes;
            LowDiskMessage = IsLowDiskSpace
                ? $"Only {DiskReclamationService.FormatBytes(drive.AvailableFreeSpace)} free on {drive.Name}. Verification may need to re-download files."
                : string.Empty;
        }
        catch (Exception ex) when (ex is IOException or ArgumentException or UnauthorizedAccessException)
        {
            IsLowDiskSpace = false;
        }
    }

    private async Task BackupNowAsync()
    {
        await RunAsync("Backing up Steam configuration", async () =>
        {
            var result = await Services.Backups.CreateAsync(
                BackupKind.Manual, BackupScope.ConfigPlusUserConfig, Services.AppInfo.Version).ConfigureAwait(true);

            return result.AsUntyped();
        }).ConfigureAwait(true);

        await RefreshBackupsAsync().ConfigureAwait(true);
    }

    private async Task RefreshBackupsAsync()
    {
        try
        {
            Backups.ReplaceAll(await Services.Backups.ListAsync().ConfigureAwait(true));
        }
        catch (Exception ex)
        {
            Log.Error($"Could not list backups: {ex.Message}");
        }
    }

    private async Task VerifySelectedBackupAsync()
    {
        if (SelectedBackup is null) return;

        var result = await Services.Backups.VerifyAsync(SelectedBackup).ConfigureAwait(true);

        if (result.Ok) Log.Success($"{SelectedBackup.FileName}: {result.Message}");
        else Log.Error($"{SelectedBackup.FileName}: {result.Message}");

        foreach (var problem in result.Problems) Log.Warning(problem);
    }

    private async Task RestoreSelectedAsync()
    {
        var backup = SelectedBackup;
        if (backup is null) return;

        IsConfirmingRestore = false;

        await RunAsync($"Restoring {backup.FileName}", () =>
        {
            var progress = new Progress<string>(m => BusyMessage = m);
            return Services.Backups.RestoreAsync(backup, Services.AppInfo.Version, progress);
        }).ConfigureAwait(true);

        await RefreshBackupsAsync().ConfigureAwait(true);
    }

    private async Task DeleteSelectedAsync()
    {
        var backup = SelectedBackup;
        if (backup is null) return;

        Log.Result(await Services.Backups.DeleteAsync(backup).ConfigureAwait(true));
        await RefreshBackupsAsync().ConfigureAwait(true);
    }
}
