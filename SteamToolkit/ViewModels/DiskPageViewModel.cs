using SteamToolkit.Services;
using SteamToolkit.Shared.Collections;
using SteamToolkit.Shared.Diagnostics;
using SteamToolkit.Shared.Helpers;
using SteamToolkit.Steam;

namespace SteamToolkit.ViewModels;

/// <summary>A cleanup target plus its measured size and whether the user has selected it.</summary>
public sealed class CleanupTargetViewModel : ViewModelBase
{
    private bool _isSelected;
    private long _bytes;
    private int _fileCount;
    private bool _measured;
    private string _problem = string.Empty;

    public CleanupTargetViewModel(CacheTarget target)
    {
        Target = target;
        // Caution-tier targets are never pre-selected: clearing partial downloads throws away
        // work the user has already waited for.
        _isSelected = target.Tier == RiskTier.Safe;
    }

    public CacheTarget Target { get; }

    public string Name => Target.Name;
    public string Description => Target.Description;
    public string Path => Target.Path;
    public bool IsCaution => Target.Tier == RiskTier.Caution;

    public bool IsSelected
    {
        get => _isSelected;
        set => SetProperty(ref _isSelected, value);
    }

    public long Bytes
    {
        get => _bytes;
        private set
        {
            if (SetProperty(ref _bytes, value)) OnPropertyChanged(nameof(SizeDisplay));
        }
    }

    public int FileCount
    {
        get => _fileCount;
        private set => SetProperty(ref _fileCount, value);
    }

    public bool Measured
    {
        get => _measured;
        private set => SetProperty(ref _measured, value);
    }

    public string Problem
    {
        get => _problem;
        private set
        {
            if (SetProperty(ref _problem, value)) OnPropertyChanged(nameof(HasProblem));
        }
    }

    public bool HasProblem => !string.IsNullOrEmpty(Problem);

    public string SizeDisplay => Measured
        ? (FileCount == 0 ? "Empty" : DiskReclamationService.FormatBytes(Bytes))
        : "Not measured";

    public void ApplyMeasurement(TargetSize size)
    {
        Bytes = size.Bytes;
        FileCount = size.FileCount;
        Problem = size.Problem ?? string.Empty;
        Measured = true;

        // SizeDisplay depends on all four values above, and each setter only notifies when its
        // own value actually changed. Setting Bytes first raised SizeDisplay while Measured was
        // still false - so the row re-rendered as "Not measured" and never updated again. Raise
        // it once here, after every input is settled.
        OnPropertyChanged(nameof(SizeDisplay));
    }
}

/// <summary>A leftover folder the user may choose to remove.</summary>
public sealed class OrphanViewModel : ViewModelBase
{
    private bool _isSelected;

    public OrphanViewModel(OrphanFolder orphan)
    {
        Orphan = orphan;
    }

    public OrphanFolder Orphan { get; }

    public string Name => Orphan.Name;
    public string Path => Orphan.Path;
    public string SizeDisplay => DiskReclamationService.FormatBytes(Orphan.Bytes);
    public string LastModifiedDisplay => Orphan.LastModified.ToString("d MMM yyyy");

    /// <summary>Never pre-selected. Detection is a heuristic, so removal is always opt-in.</summary>
    public bool IsSelected
    {
        get => _isSelected;
        set => SetProperty(ref _isSelected, value);
    }
}

/// <summary>
/// Disk reclamation: measure first, then clear what the user picks.
/// <para>
/// The measure-before-delete flow is the core of this page. V1 deleted immediately with no
/// indication of how much would be freed, and only ever looked at the install drive - so shader
/// caches on secondary library drives, usually the largest reclaimable item, were never offered.
/// </para>
/// </summary>
public sealed class DiskPageViewModel : PageViewModelBase
{
    private string _selectedSizeDisplay = "-";
    private string _orphanSummary = string.Empty;
    private bool _hasScannedOrphans;

    public DiskPageViewModel(AppServices services) : base(services)
    {
        MeasureCommand = new AsyncRelayCommand(MeasureAsync);
        CleanCommand = new AsyncRelayCommand(CleanAsync);
        ScanOrphansCommand = new AsyncRelayCommand(ScanOrphansAsync);
        RemoveOrphansCommand = new AsyncRelayCommand(RemoveOrphansAsync);
        SelectAllSafeCommand = new RelayCommand(_ => SelectSafeTargets());
        SelectNoneCommand = new RelayCommand(_ => { foreach (var t in Targets) t.IsSelected = false; UpdateSelectionTotal(); });
    }

    public override string Key => "disk";
    public override string Title => "Disk Cleanup";
    public override string Subtitle => "See exactly how much space each cache is using before anything is removed.";

    public BulkObservableCollection<CleanupTargetViewModel> Targets { get; } = new();
    public BulkObservableCollection<OrphanViewModel> Orphans { get; } = new();

    public string SelectedSizeDisplay
    {
        get => _selectedSizeDisplay;
        private set => SetProperty(ref _selectedSizeDisplay, value);
    }

    public string OrphanSummary
    {
        get => _orphanSummary;
        private set
        {
            if (SetProperty(ref _orphanSummary, value)) OnPropertyChanged(nameof(HasOrphanSummary));
        }
    }

    public bool HasOrphanSummary => !string.IsNullOrEmpty(OrphanSummary);

    public bool HasScannedOrphans
    {
        get => _hasScannedOrphans;
        private set => SetProperty(ref _hasScannedOrphans, value);
    }

    public AsyncRelayCommand MeasureCommand { get; }
    public AsyncRelayCommand CleanCommand { get; }
    public AsyncRelayCommand ScanOrphansCommand { get; }
    public AsyncRelayCommand RemoveOrphansCommand { get; }
    public RelayCommand SelectAllSafeCommand { get; }
    public RelayCommand SelectNoneCommand { get; }

    protected override async Task OnActivatedAsync()
    {
        LoadTargets();
        await MeasureAsync().ConfigureAwait(true);
    }

    private void LoadTargets()
    {
        Targets.ReplaceAll(Services.Disk.GetTargets().Select(t => new CleanupTargetViewModel(t)));

        foreach (var target in Targets)
        {
            target.PropertyChanged += (_, e) =>
            {
                if (e.PropertyName is nameof(CleanupTargetViewModel.IsSelected) or nameof(CleanupTargetViewModel.Bytes))
                {
                    UpdateSelectionTotal();
                }
            };
        }
    }

    private async Task MeasureAsync()
    {
        if (Targets.Count == 0) LoadTargets();
        if (Targets.Count == 0)
        {
            Log.Warning("Steam was not found, so there is nothing to measure.");
            return;
        }

        IsBusy = true;
        BusyMessage = "Measuring caches...";

        try
        {
            foreach (var target in Targets)
            {
                BusyMessage = $"Measuring {target.Name}...";
                var size = await Services.Disk.MeasureAsync(target.Target).ConfigureAwait(true);
                target.ApplyMeasurement(size);
            }

            UpdateSelectionTotal();

            var total = Targets.Sum(t => t.Bytes);
            Log.Success($"Measured {Targets.Count} location(s): {DiskReclamationService.FormatBytes(total)} in total.");
        }
        catch (Exception ex)
        {
            Log.Error($"Could not measure caches: {ex.Message}");
        }
        finally
        {
            IsBusy = false;
            BusyMessage = string.Empty;
        }
    }

    private async Task CleanAsync()
    {
        var selected = Targets.Where(t => t.IsSelected).ToList();
        if (selected.Count == 0)
        {
            Log.Warning("Select at least one thing to clear.");
            return;
        }

        IsBusy = true;
        BusyMessage = "Preparing to clear caches...";

        try
        {
            // These files are locked while Steam runs, so it has to be stopped first - and put
            // back afterwards. V1 stopped Steam and simply never restarted it, so the user
            // clicked "Clear cache" and Steam silently disappeared.
            var wasRunning = Services.Session.GetStatus().IsRunning;

            if (wasRunning)
            {
                BusyMessage = "Closing Steam...";
                var stop = await Services.Session.StopAsync().ConfigureAwait(true);
                if (!stop.Ok)
                {
                    Log.Error($"Could not close Steam, so nothing was cleared: {stop.Message}");
                    return;
                }

                Log.Info(stop.Message);
            }

            if (Services.CurrentSettings.AutoBackupBeforeRiskyActions)
            {
                BusyMessage = "Backing up Steam configuration...";
                var backup = await Services.Backups.CreateAsync(
                    BackupKind.PreRiskyAction, BackupScope.ConfigOnly, Services.AppInfo.Version).ConfigureAwait(true);

                if (backup.Ok) Log.Info($"Safety backup saved as {backup.Value!.FileName}.");
                else Log.Warning($"Safety backup failed: {backup.Message}");
            }

            var progress = new Progress<string>(message =>
            {
                BusyMessage = message;
                Log.Detail(message);
            });

            var result = await Services.Disk.CleanAsync(
                selected.Select(t => t.Target),
                progress,
                Services.CurrentSettings.LogVerbosity == LogVerbosity.Verbose).ConfigureAwait(true);

            Log.Success($"Cleared {result.FilesDeleted} file(s), freeing {DiskReclamationService.FormatBytes(result.BytesFreed)}.");

            if (result.Skipped > 0)
            {
                Log.Warning($"{result.Skipped} file(s) were in use and were left alone.");
            }

            foreach (var problem in result.Problems.Take(20)) Log.Detail(problem);

            if (wasRunning)
            {
                BusyMessage = "Restarting Steam...";
                Log.Result(await Services.Session.StartAsync(Services.CurrentSettings.CustomLaunchArguments).ConfigureAwait(true));
            }

            await MeasureAsync().ConfigureAwait(true);
        }
        catch (Exception ex)
        {
            Log.Error($"Cleaning failed: {ex.Message}");
        }
        finally
        {
            IsBusy = false;
            BusyMessage = string.Empty;
        }
    }

    private async Task ScanOrphansAsync()
    {
        IsBusy = true;
        BusyMessage = "Looking for leftover game folders...";

        try
        {
            var orphans = await Services.Disk.FindOrphansAsync().ConfigureAwait(true);
            Orphans.ReplaceAll(orphans.Select(o => new OrphanViewModel(o)));
            HasScannedOrphans = true;

            var total = orphans.Sum(o => o.Bytes);

            OrphanSummary = orphans.Count == 0
                ? "No leftover folders were found."
                : $"{orphans.Count} folder(s) using {DiskReclamationService.FormatBytes(total)} are not claimed by any installed game. Review each one before removing it.";

            Log.Success(OrphanSummary);
        }
        catch (Exception ex)
        {
            Log.Error($"Could not scan for leftover folders: {ex.Message}");
        }
        finally
        {
            IsBusy = false;
            BusyMessage = string.Empty;
        }
    }

    private async Task RemoveOrphansAsync()
    {
        var selected = Orphans.Where(o => o.IsSelected).ToList();
        if (selected.Count == 0)
        {
            Log.Warning("Tick the folders you want to remove first.");
            return;
        }

        IsBusy = true;

        try
        {
            foreach (var orphan in selected)
            {
                BusyMessage = $"Removing {orphan.Name}...";
                Log.Result(await Services.Disk.RecycleOrphanAsync(orphan.Orphan).ConfigureAwait(true));
            }

            Log.Info("Removed folders were sent to the Recycle Bin and can be restored from there.");
            await ScanOrphansAsync().ConfigureAwait(true);
        }
        finally
        {
            IsBusy = false;
            BusyMessage = string.Empty;
        }
    }

    private void SelectSafeTargets()
    {
        foreach (var target in Targets) target.IsSelected = !target.IsCaution;
        UpdateSelectionTotal();
    }

    private void UpdateSelectionTotal()
    {
        var bytes = Targets.Where(t => t.IsSelected && t.Measured).Sum(t => t.Bytes);
        SelectedSizeDisplay = bytes == 0 ? "-" : DiskReclamationService.FormatBytes(bytes);
    }
}
