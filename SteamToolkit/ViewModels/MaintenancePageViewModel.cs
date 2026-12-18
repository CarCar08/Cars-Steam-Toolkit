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

    private readonly LibraryFoldersEditor _libraries;
    private SteamLibraryEntry? _pendingLibraryRemoval;
    private string _librarySummary = string.Empty;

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

        _libraries = new LibraryFoldersEditor(() => Services.Session.GetStatus().IsRunning);

        RefreshLibrariesCommand = new RelayCommand(_ => RefreshLibraries());
        OpenLibraryFolderCommand = new RelayCommand(p => WithLibrary(p, entry =>
            Log.Result(Services.Uri.OpenFolder(entry.Path, $"the library at '{entry.Path}'"))));
        CopyLibraryPathCommand = new RelayCommand(p => WithLibrary(p, CopyLibraryPath));
        RemoveLibraryCommand = new AsyncRelayCommand(RemoveStaleLibraryAsync);
        RequestRemoveLibraryCommand = new RelayCommand(p => WithLibrary(p, entry =>
        {
            PendingLibraryRemoval = entry.IsRemovable ? entry : null;
        }));
        CancelRemoveLibraryCommand = new RelayCommand(_ => PendingLibraryRemoval = null);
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

    // ===================== Steam libraries =====================

    public BulkObservableCollection<SteamLibraryEntry> Libraries { get; } = new();

    public RelayCommand RefreshLibrariesCommand { get; }
    public RelayCommand OpenLibraryFolderCommand { get; }
    public RelayCommand CopyLibraryPathCommand { get; }
    public RelayCommand RequestRemoveLibraryCommand { get; }
    public RelayCommand CancelRemoveLibraryCommand { get; }
    public AsyncRelayCommand RemoveLibraryCommand { get; }

    /// <summary>Set when a removal has been requested; the view shows a confirmation while non-null.</summary>
    public SteamLibraryEntry? PendingLibraryRemoval
    {
        get => _pendingLibraryRemoval;
        private set
        {
            if (!SetProperty(ref _pendingLibraryRemoval, value)) return;
            OnPropertyChanged(nameof(IsConfirmingLibraryRemoval));
        }
    }

    public bool IsConfirmingLibraryRemoval => _pendingLibraryRemoval is not null;

    public string LibrarySummary
    {
        get => _librarySummary;
        private set => SetProperty(ref _librarySummary, value);
    }

    public bool HasStaleLibraries => Libraries.Any(l => l.Status == SteamLibraryStatus.Missing);

    private void RefreshLibraries()
    {
        var scan = _libraries.Scan(Services.SteamPaths.Current);

        if (!scan.Ok || scan.Value is null)
        {
            Libraries.ReplaceAll(Array.Empty<SteamLibraryEntry>());
            LibrarySummary = scan.Message;
            OnPropertyChanged(nameof(HasStaleLibraries));
            return;
        }

        Libraries.ReplaceAll(scan.Value);

        var stale = scan.Value.Count(l => l.Status == SteamLibraryStatus.Missing);
        LibrarySummary = stale == 0
            ? $"{scan.Value.Count} librar{(scan.Value.Count == 1 ? "y" : "ies")}, all present."
            : $"{scan.Value.Count} listed, {stale} no longer on disk.";

        OnPropertyChanged(nameof(HasStaleLibraries));
    }

    private static void WithLibrary(object? parameter, Action<SteamLibraryEntry> action)
    {
        if (parameter is SteamLibraryEntry entry) action(entry);
    }

    private void CopyLibraryPath(SteamLibraryEntry entry)
    {
        try
        {
            System.Windows.Clipboard.SetText(entry.Path);
            Log.Success($"Copied: {entry.Path}");
        }
        catch (Exception ex) when (ex is System.Runtime.InteropServices.COMException or InvalidOperationException)
        {
            Log.Error($"Could not copy to the clipboard: {ex.Message}");
        }
    }

    /// <summary>
    /// Removes a stale entry from <c>libraryfolders.vdf</c>, backing it up first.
    /// <para>
    /// The backup is not optional and its failure aborts the edit. This writes to a file Steam
    /// owns, so there must always be a way back.
    /// </para>
    /// </summary>
    private async Task RemoveStaleLibraryAsync()
    {
        var target = PendingLibraryRemoval;
        if (target is null) return;

        PendingLibraryRemoval = null;

        await RunAsync($"Removing '{target.Path}' from Steam's library list", () =>
        {
            var progress = new Progress<string>(m =>
            {
                BusyMessage = m;
                Log.Detail(m);
            });

            // Steam stays closed from the backup until the edit is written: it keeps this file in
            // memory and would put the entry back when it next exits. PreRiskyAction backups have
            // their own retention quota, so manual backups can't age this one out.
            return Services.Backups.RunWithSteamClosedAsync(
                BackupKind.PreRiskyAction,
                BackupScope.ConfigOnly,
                Services.AppInfo.Version,
                _ => Task.FromResult(_libraries.RemoveLibrary(Services.SteamPaths.Current, target.Path)),
                Services.CurrentSettings.CustomLaunchArguments,
                progress);
        }).ConfigureAwait(true);

        RefreshLibraries();
    }

    protected override async Task OnActivatedAsync()
    {
        CheckDiskSpace();
        RefreshLibraries();
        await RefreshBackupsAsync().ConfigureAwait(true);
        await RefreshServerStatusAsync().ConfigureAwait(true);
    }

    /// <summary>
    /// Stop -> back up -> clear caches -> start Steam with verification.
    ///
    /// <para>The ordering matters and is the fix for a real V1 bug: it ran verification at step
    /// 3 and then a restart at step 4. Because <c>steam.exe -verify</c> starts Steam itself, the
    /// restart killed the verification three lines after starting it, so Full Repair never
    /// actually verified anything - while still reporting "Full Repair complete." as a success
    /// even when every step had errored.</para>
    /// <para>2.6.0 still started Steam once on its own and then launched <c>-verify</c> into the
    /// instance that was already starting. Now the verifying launch is the only launch, and it
    /// carries the user's launch arguments.</para>
    /// </summary>
    private async Task FullRepairAsync()
    {
        if (IsBusy) return;

        IsBusy = true;
        var failures = 0;

        try
        {
            Log.Info("Full Repair started.");

            BusyMessage = "Step 1 of 4: closing Steam...";
            var stop = await Services.Session.StopAsync().ConfigureAwait(true);
            Log.Result(stop);
            if (!stop.Ok) failures++;

            BusyMessage = "Step 2 of 4: backing up your configuration...";
            var backup = await Services.Backups.CreateAsync(
                BackupKind.PreRiskyAction, BackupScope.ConfigOnly, Services.AppInfo.Version).ConfigureAwait(true);
            Log.Result(backup.AsUntyped());
            if (!backup.Ok) failures++;

            BusyMessage = "Step 3 of 4: clearing caches...";
            var safeTargets = Services.Disk.GetTargets().Where(t => t.Tier == RiskTier.Safe).ToList();
            var clean = await Services.Disk.CleanAsync(safeTargets).ConfigureAwait(true);
            Log.Success($"Cleared {clean.FilesDeleted} cached file(s), freeing {DiskReclamationService.FormatBytes(clean.BytesFreed)}.");

            // Verification runs last precisely because it starts Steam itself.
            BusyMessage = "Step 4 of 4: starting Steam and verifying its files...";
            var verify = await Services.Session.VerifyClientFilesAsync(Services.CurrentSettings.CustomLaunchArguments).ConfigureAwait(true);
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
            return Services.Backups.RestoreAsync(backup, Services.AppInfo.Version, progress, Services.CurrentSettings.CustomLaunchArguments);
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
