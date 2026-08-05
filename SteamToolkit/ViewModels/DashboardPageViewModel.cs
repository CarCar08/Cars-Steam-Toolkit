using SteamToolkit.Models;
using SteamToolkit.Shared.Collections;
using SteamToolkit.Shared.Helpers;
using SteamToolkit.Steam;

namespace SteamToolkit.ViewModels;

/// <summary>
/// At-a-glance overview. Entirely read-only apart from the quick actions, which delegate to the
/// Control page's commands rather than reimplementing them.
/// </summary>
public sealed class DashboardPageViewModel : PageViewModelBase
{
    private readonly ControlPageViewModel _control;

    private string _totalGames = "-";
    private string _totalSize = "-";
    private string _libraryCount = "-";
    private string _reclaimable = "Not measured";
    private bool _hasMeasuredReclaimable;
    private string _accountName = "-";

    public DashboardPageViewModel(AppServices services, ControlPageViewModel control) : base(services)
    {
        _control = control;

        RefreshCommand = new AsyncRelayCommand(() => LoadAsync(force: true));
        MeasureReclaimableCommand = new AsyncRelayCommand(MeasureReclaimableAsync);
    }

    public override string Key => "dashboard";
    public override string Title => "Dashboard";
    public override string Subtitle => "Everything at a glance.";

    public BulkObservableCollection<InstalledGame> RecentlyPlayed { get; } = new();
    public BulkObservableCollection<InstalledGame> BiggestGames { get; } = new();
    public BulkObservableCollection<DriveUsageInfo> Drives { get; } = new();

    public string TotalGames
    {
        get => _totalGames;
        private set => SetProperty(ref _totalGames, value);
    }

    public string TotalSize
    {
        get => _totalSize;
        private set => SetProperty(ref _totalSize, value);
    }

    public string LibraryCount
    {
        get => _libraryCount;
        private set => SetProperty(ref _libraryCount, value);
    }

    public string Reclaimable
    {
        get => _reclaimable;
        private set => SetProperty(ref _reclaimable, value);
    }

    public bool HasMeasuredReclaimable
    {
        get => _hasMeasuredReclaimable;
        private set => SetProperty(ref _hasMeasuredReclaimable, value);
    }

    public string AccountName
    {
        get => _accountName;
        private set => SetProperty(ref _accountName, value);
    }

    public string SteamPathDisplay => Services.SteamPaths.Current.InstallDir ?? "Steam was not found";

    /// <summary>Quick actions reuse the Control page's commands so behaviour cannot drift.</summary>
    public AsyncRelayCommand QuickRestartCommand => _control.QuickRestartCommand;
    public AsyncRelayCommand StartCommand => _control.StartCommand;
    public AsyncRelayCommand StopCommand => _control.StopCommand;
    public RelayCommand OpenLibraryCommand => _control.OpenLibraryCommand;

    public AsyncRelayCommand RefreshCommand { get; }
    public AsyncRelayCommand MeasureReclaimableCommand { get; }

    protected override Task OnActivatedAsync() => LoadAsync(force: false);

    private async Task LoadAsync(bool force)
    {
        IsBusy = true;
        BusyMessage = "Gathering library information...";

        try
        {
            var result = await Services.Library.ScanAsync().ConfigureAwait(true);

            TotalGames = result.TotalGames.ToString(System.Globalization.CultureInfo.CurrentCulture);
            TotalSize = DiskReclamationService.FormatBytes(result.TotalSize);
            LibraryCount = result.Libraries.Count.ToString(System.Globalization.CultureInfo.CurrentCulture);

            Drives.ReplaceAll(result.Drives);

            RecentlyPlayed.ReplaceAll(result.Games
                .Where(g => g.LastPlayed is not null)
                .OrderByDescending(g => g.LastPlayed)
                .Take(6));

            BiggestGames.ReplaceAll(result.Games
                .OrderByDescending(g => g.SizeOnDisk)
                .Take(6));

            var accounts = await Services.Accounts.ListAsync().ConfigureAwait(true);
            var current = Services.Accounts.CurrentAutoLoginUser;
            AccountName = accounts.FirstOrDefault(a =>
                string.Equals(a.AccountName, current, StringComparison.OrdinalIgnoreCase))?.DisplayName
                ?? current ?? "Not signed in";

            OnPropertyChanged(nameof(SteamPathDisplay));

            if (force) Log.Success("Dashboard refreshed.");
        }
        catch (Exception ex)
        {
            Log.Error($"Could not load the dashboard: {ex.Message}");
        }
        finally
        {
            IsBusy = false;
            BusyMessage = string.Empty;
        }
    }

    private async Task MeasureReclaimableAsync()
    {
        IsBusy = true;
        BusyMessage = "Measuring reclaimable space...";

        try
        {
            var targets = Services.Disk.GetTargets().Where(t => t.Tier == RiskTier.Safe);
            var sizes = await Services.Disk.MeasureAllAsync(targets).ConfigureAwait(true);

            var total = sizes.Sum(s => s.Bytes);
            Reclaimable = DiskReclamationService.FormatBytes(total);
            HasMeasuredReclaimable = true;

            Log.Success($"About {Reclaimable} can be reclaimed from Steam's caches.");
        }
        catch (Exception ex)
        {
            Log.Error($"Could not measure reclaimable space: {ex.Message}");
        }
        finally
        {
            IsBusy = false;
            BusyMessage = string.Empty;
        }
    }
}
