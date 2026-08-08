using System.ComponentModel;
using System.IO;
using System.Text;
using System.Windows.Data;
using Microsoft.Win32;
using SteamToolkit.Models;
using SteamToolkit.Services;
using SteamToolkit.Shared.Collections;
using SteamToolkit.Shared.Helpers;
using SteamToolkit.Steam;

namespace SteamToolkit.ViewModels;

public enum GameSortMode
{
    Size,
    Name,
    LastPlayed
}

/// <summary>One entry in a filter dropdown. <c>Value</c> of null means "no restriction".</summary>
public sealed record FilterOption<T>(T? Value, string Label)
{
    public override string ToString() => Label;
}

/// <summary>The installed-games browser.</summary>
public sealed class GamesPageViewModel : PageViewModelBase
{
    private ICollectionView? _view;
    private GameFilterCriteria _filter = GameFilterCriteria.None;

    private int _totalGames;
    private long _totalSizeBytes;
    private int _filteredCount;
    private string _filteredSize = "-";
    private string _problemSummary = string.Empty;
    private InstalledGame? _selectedGame;
    private string _launchOptionsText = string.Empty;
    private bool _isEditingLaunchOptions;

    private FilterOption<string>? _selectedLibrary;
    private FilterOption<string>? _selectedDrive;
    private FilterOption<GameStatusFilter> _selectedStatus;
    private FilterOption<GamePlayedFilter> _selectedPlayed;
    private FilterOption<GameSizeFilter> _selectedSize;

    private GameSortMode _sortMode = GameSortMode.Size;

    public GamesPageViewModel(AppServices services) : base(services)
    {
        StatusOptions = BuildOptions<GameStatusFilter>(GameFilterCriteria.LabelFor);
        PlayedOptions = BuildOptions<GamePlayedFilter>(GameFilterCriteria.LabelFor);
        SizeOptions = BuildOptions<GameSizeFilter>(GameFilterCriteria.LabelFor);

        _selectedStatus = StatusOptions[0];
        _selectedPlayed = PlayedOptions[0];
        _selectedSize = SizeOptions[0];

        RefreshCommand = new AsyncRelayCommand(() => LoadAsync(force: true));
        ExportCsvCommand = new RelayCommand(_ => ExportCsv());
        ClearFiltersCommand = new RelayCommand(_ => ClearFilters());

        LaunchCommand = new RelayCommand(p => WithGame(p, g => Log.Result(Services.Uri.RunGame(g.AppId, g.Name))));
        OpenFolderCommand = new RelayCommand(p => WithGame(p, g => Log.Result(Services.Uri.OpenFolder(g.FullInstallPath, $"the folder for '{g.Name}'"))));
        VerifyCommand = new RelayCommand(p => WithGame(p, g => Log.Result(Services.Uri.ValidateGame(g.AppId, g.Name))));
        StorePageCommand = new RelayCommand(p => WithGame(p, g => Log.Result(Services.Uri.OpenStorePage(g.AppId, g.Name))));
        UninstallCommand = new RelayCommand(p => WithGame(p, g => Log.Result(Services.Uri.UninstallGame(g.AppId, g.Name))));

        EditLaunchOptionsCommand = new AsyncRelayCommand(BeginEditLaunchOptionsAsync);
        SaveLaunchOptionsCommand = new AsyncRelayCommand(SaveLaunchOptionsAsync);
        CancelLaunchOptionsCommand = new RelayCommand(_ => IsEditingLaunchOptions = false);

        // Clicking a drive tile is the obvious way to ask "what is on this drive?". The tiles were
        // inert, leaving the drive dropdown as the only route.
        FilterByDriveCommand = new RelayCommand(p =>
        {
            if (p is not string label) return;

            SelectedDrive = DriveOptions.FirstOrDefault(
                option => string.Equals(option.Value, label, StringComparison.OrdinalIgnoreCase));
        });

        CopyGameFieldCommand = new RelayCommand(CopyGameField);
        ClearSearchCommand = new RelayCommand(_ => SearchText = string.Empty);
    }

    public override string Key => "games";
    public override string Title => "Games Library";
    public override string Subtitle => "Every installed game across all of your Steam libraries.";

    /// <summary>Ctrl+F focuses the search box on this page.</summary>
    public override bool HasSearch => true;

    public BulkObservableCollection<InstalledGame> Games { get; } = new();
    public BulkObservableCollection<LibraryFolder> Libraries { get; } = new();
    public BulkObservableCollection<DriveUsageInfo> Drives { get; } = new();

    public ICollectionView? GamesView
    {
        get => _view;
        private set => SetProperty(ref _view, value);
    }

    // ===================== Filter option sources =====================

    public BulkObservableCollection<FilterOption<string>> LibraryOptions { get; } = new();
    public BulkObservableCollection<FilterOption<string>> DriveOptions { get; } = new();
    public IReadOnlyList<FilterOption<GameStatusFilter>> StatusOptions { get; }
    public IReadOnlyList<FilterOption<GamePlayedFilter>> PlayedOptions { get; }
    public IReadOnlyList<FilterOption<GameSizeFilter>> SizeOptions { get; }

    public string SearchText
    {
        get => _filter.SearchText ?? string.Empty;
        set => UpdateFilter(_filter with { SearchText = value });
    }

    public FilterOption<string>? SelectedLibrary
    {
        get => _selectedLibrary;
        set
        {
            if (!SetProperty(ref _selectedLibrary, value)) return;
            UpdateFilter(_filter with { LibraryPath = value?.Value });
        }
    }

    public FilterOption<string>? SelectedDrive
    {
        get => _selectedDrive;
        set
        {
            if (!SetProperty(ref _selectedDrive, value)) return;
            UpdateFilter(_filter with { DriveLabel = value?.Value });
        }
    }

    public FilterOption<GameStatusFilter> SelectedStatus
    {
        get => _selectedStatus;
        set
        {
            if (!SetProperty(ref _selectedStatus, value)) return;
            UpdateFilter(_filter with { Status = value?.Value ?? GameStatusFilter.All });
        }
    }

    public FilterOption<GamePlayedFilter> SelectedPlayed
    {
        get => _selectedPlayed;
        set
        {
            if (!SetProperty(ref _selectedPlayed, value)) return;
            UpdateFilter(_filter with { Played = value?.Value ?? GamePlayedFilter.All });
        }
    }

    public FilterOption<GameSizeFilter> SelectedSize
    {
        get => _selectedSize;
        set
        {
            if (!SetProperty(ref _selectedSize, value)) return;
            UpdateFilter(_filter with { Size = value?.Value ?? GameSizeFilter.All });
        }
    }

    // ===================== Counts =====================

    public int TotalGames
    {
        get => _totalGames;
        private set => SetProperty(ref _totalGames, value);
    }

    public string TotalSize => DiskReclamationService.FormatBytes(_totalSizeBytes);

    /// <summary>
    /// How many games survive the filter. Without this the stat tiles would silently
    /// contradict the grid the moment any filter was applied.
    /// </summary>
    public int FilteredCount
    {
        get => _filteredCount;
        private set
        {
            if (SetProperty(ref _filteredCount, value)) OnPropertyChanged(nameof(CountSummary));
        }
    }

    public string FilteredSize
    {
        get => _filteredSize;
        private set => SetProperty(ref _filteredSize, value);
    }

    public string CountSummary => IsFilterActive
        ? $"Showing {FilteredCount} of {TotalGames} games"
        : $"{TotalGames} games";

    public bool IsFilterActive => _filter.IsActive;

    public string ClearFiltersLabel => $"Clear filters ({_filter.ActiveCount})";

    /// <summary>True when a filter is hiding everything - drives the empty state's wording.</summary>
    public bool HasNoMatches => TotalGames > 0 && FilteredCount == 0;

    public bool HasNoGames => TotalGames == 0 && !IsBusy;

    public string ProblemSummary
    {
        get => _problemSummary;
        private set
        {
            if (SetProperty(ref _problemSummary, value)) OnPropertyChanged(nameof(HasProblems));
        }
    }

    public bool HasProblems => !string.IsNullOrEmpty(ProblemSummary);

    // ===================== Sort =====================

    public GameSortMode SortMode
    {
        get => _sortMode;
        set
        {
            if (!SetProperty(ref _sortMode, value)) return;

            ApplySort();
            OnPropertyChanged(nameof(IsSortBySize));
            OnPropertyChanged(nameof(IsSortByName));
            OnPropertyChanged(nameof(IsSortByLastPlayed));
        }
    }

    public bool IsSortBySize
    {
        get => SortMode == GameSortMode.Size;
        set { if (value) SortMode = GameSortMode.Size; }
    }

    public bool IsSortByName
    {
        get => SortMode == GameSortMode.Name;
        set { if (value) SortMode = GameSortMode.Name; }
    }

    public bool IsSortByLastPlayed
    {
        get => SortMode == GameSortMode.LastPlayed;
        set { if (value) SortMode = GameSortMode.LastPlayed; }
    }

    // ===================== Selection =====================

    public InstalledGame? SelectedGame
    {
        get => _selectedGame;
        set
        {
            if (SetProperty(ref _selectedGame, value))
            {
                IsEditingLaunchOptions = false;
                OnPropertyChanged(nameof(HasSelection));
            }
        }
    }

    public bool HasSelection => SelectedGame is not null;

    public string LaunchOptionsText
    {
        get => _launchOptionsText;
        set => SetProperty(ref _launchOptionsText, value);
    }

    public bool IsEditingLaunchOptions
    {
        get => _isEditingLaunchOptions;
        private set => SetProperty(ref _isEditingLaunchOptions, value);
    }

    public AsyncRelayCommand RefreshCommand { get; }
    public RelayCommand ExportCsvCommand { get; }
    public RelayCommand ClearFiltersCommand { get; }
    public RelayCommand LaunchCommand { get; }
    public RelayCommand OpenFolderCommand { get; }
    public RelayCommand VerifyCommand { get; }
    public RelayCommand StorePageCommand { get; }
    public RelayCommand UninstallCommand { get; }
    public AsyncRelayCommand EditLaunchOptionsCommand { get; }
    public AsyncRelayCommand SaveLaunchOptionsCommand { get; }
    public RelayCommand CancelLaunchOptionsCommand { get; }
    public RelayCommand FilterByDriveCommand { get; }
    public RelayCommand CopyGameFieldCommand { get; }
    public RelayCommand ClearSearchCommand { get; }

    /// <summary>
    /// Copies one field of a game. The parameter is "field|appid" so a single command can serve
    /// every entry in the row's context menu without a converter per field.
    /// </summary>
    private void CopyGameField(object? parameter)
    {
        if (parameter is not string request) return;

        var separator = request.IndexOf('|');
        if (separator <= 0) return;

        var field = request[..separator];
        var appId = request[(separator + 1)..];

        var game = Games.FirstOrDefault(g => g.AppId == appId);
        if (game is null) return;

        var text = field switch
        {
            "name" => game.Name,
            "path" => game.FullInstallPath,
            "appid" => game.AppId,
            "size" => Shared.Converters.BytesToHumanReadableConverter.FormatBytes(game.SizeOnDisk),
            _ => null
        };

        if (string.IsNullOrEmpty(text)) return;

        try
        {
            System.Windows.Clipboard.SetText(text);
            Log.Success($"Copied: {text}");
        }
        catch (Exception ex) when (ex is System.Runtime.InteropServices.COMException or InvalidOperationException)
        {
            Log.Error($"Could not copy to the clipboard: {ex.Message}");
        }
    }

    protected override Task OnActivatedAsync() => LoadAsync(force: false);

    // ===================== Loading =====================

    private async Task LoadAsync(bool force)
    {
        if (IsBusy) return;

        IsBusy = true;
        BusyMessage = "Scanning your Steam libraries...";

        try
        {
            var result = await Services.Library.ScanAsync().ConfigureAwait(true);

            // One Reset rather than a notification per game.
            Games.ReplaceAll(result.Games);
            Libraries.ReplaceAll(result.Libraries);
            Drives.ReplaceAll(result.Drives);

            TotalGames = result.TotalGames;
            _totalSizeBytes = result.TotalSize;
            OnPropertyChanged(nameof(TotalSize));

            RebuildFilterOptions(result);

            if (GamesView is null)
            {
                GamesView = CollectionViewSource.GetDefaultView(Games);
                GamesView.Filter = FilterGame;
                ApplySort();
            }
            else
            {
                GamesView.Refresh();
            }

            RecalculateFilteredTotals();

            ProblemSummary = result.Problems.Count == 0
                ? string.Empty
                : $"{result.Problems.Count} item(s) could not be read. See the activity log for details.";

            foreach (var problem in result.Problems) Log.Warning(problem);

            if (force) Log.Success($"Found {result.TotalGames} game(s) using {TotalSize}.");
        }
        catch (Exception ex)
        {
            Log.Error($"Could not read your games library: {ex.Message}");
        }
        finally
        {
            IsBusy = false;
            BusyMessage = string.Empty;
            OnPropertyChanged(nameof(HasNoGames));
        }
    }

    /// <summary>
    /// Rebuilds the library and drive dropdowns after a scan, re-selecting whatever the user had
    /// chosen if it still exists. Without that, pressing Refresh silently cleared their filter.
    /// </summary>
    private void RebuildFilterOptions(LibraryScanResult result)
    {
        var previousLibrary = _selectedLibrary?.Value;
        var previousDrive = _selectedDrive?.Value;

        var libraries = new List<FilterOption<string>> { new(null, "All libraries") };
        foreach (var library in result.Libraries)
        {
            // Labelled by path, not drive: two libraries on one drive would otherwise be
            // indistinguishable in the list.
            libraries.Add(new FilterOption<string>(library.Path, $"{library.DriveLabel}  {ShortenPath(library.Path)}"));
        }

        var drives = new List<FilterOption<string>> { new(null, "All drives") };
        foreach (var drive in result.Drives)
        {
            drives.Add(new FilterOption<string>(drive.DriveLabel, drive.DriveLabel));
        }

        LibraryOptions.ReplaceAll(libraries);
        DriveOptions.ReplaceAll(drives);

        _selectedLibrary = libraries.FirstOrDefault(o => PathUtil.AreSame(o.Value, previousLibrary)) ?? libraries[0];
        _selectedDrive = drives.FirstOrDefault(o => string.Equals(o.Value, previousDrive, StringComparison.OrdinalIgnoreCase)) ?? drives[0];

        OnPropertyChanged(nameof(SelectedLibrary));
        OnPropertyChanged(nameof(SelectedDrive));

        // The criteria must follow the re-selection, or a filter could survive whose library
        // no longer exists and which therefore matches nothing.
        _filter = _filter with { LibraryPath = _selectedLibrary.Value, DriveLabel = _selectedDrive.Value };
    }

    private static string ShortenPath(string path)
    {
        var trimmed = path.TrimEnd(Path.DirectorySeparatorChar);
        var name = Path.GetFileName(trimmed);
        return string.IsNullOrEmpty(name) ? trimmed : name;
    }

    // ===================== Filtering =====================

    private void UpdateFilter(GameFilterCriteria updated)
    {
        _filter = updated;

        GamesView?.Refresh();
        RecalculateFilteredTotals();

        OnPropertyChanged(nameof(SearchText));
        OnPropertyChanged(nameof(IsFilterActive));
        OnPropertyChanged(nameof(ClearFiltersLabel));
    }

    private bool FilterGame(object item) => item is InstalledGame game && _filter.Matches(game);

    private void RecalculateFilteredTotals()
    {
        var matching = Games.Where(g => _filter.Matches(g)).ToList();

        FilteredCount = matching.Count;
        FilteredSize = DiskReclamationService.FormatBytes(matching.Sum(g => g.SizeOnDisk));

        OnPropertyChanged(nameof(HasNoMatches));
        OnPropertyChanged(nameof(CountSummary));
    }

    private void ClearFilters()
    {
        _selectedLibrary = LibraryOptions.FirstOrDefault();
        _selectedDrive = DriveOptions.FirstOrDefault();
        _selectedStatus = StatusOptions[0];
        _selectedPlayed = PlayedOptions[0];
        _selectedSize = SizeOptions[0];

        OnPropertyChanged(nameof(SelectedLibrary));
        OnPropertyChanged(nameof(SelectedDrive));
        OnPropertyChanged(nameof(SelectedStatus));
        OnPropertyChanged(nameof(SelectedPlayed));
        OnPropertyChanged(nameof(SelectedSize));

        UpdateFilter(GameFilterCriteria.None);
    }

    private void ApplySort()
    {
        if (GamesView is null) return;

        GamesView.SortDescriptions.Clear();

        // Sorting is driven only from here. The DataGrid has CanUserSortColumns="False", because
        // a header click would otherwise rewrite these descriptions behind the view model's back
        // and leave the Sort buttons showing a mode that is no longer in effect.
        switch (SortMode)
        {
            case GameSortMode.Name:
                GamesView.SortDescriptions.Add(new SortDescription(nameof(InstalledGame.Name), ListSortDirection.Ascending));
                break;
            case GameSortMode.LastPlayed:
                GamesView.SortDescriptions.Add(new SortDescription(nameof(InstalledGame.LastPlayedSortKey), ListSortDirection.Descending));
                break;
            default:
                GamesView.SortDescriptions.Add(new SortDescription(nameof(InstalledGame.SizeOnDisk), ListSortDirection.Descending));
                break;
        }
    }

    private static IReadOnlyList<FilterOption<T>> BuildOptions<T>(Func<T, string> label) where T : struct, Enum =>
        Enum.GetValues<T>().Select(v => new FilterOption<T>(v, label(v))).ToList();

    // ===================== Row actions =====================

    private void WithGame(object? parameter, Action<InstalledGame> action)
    {
        var game = parameter as InstalledGame ?? SelectedGame;
        if (game is null)
        {
            Log.Warning("Select a game first.");
            return;
        }

        action(game);
    }

    private async Task BeginEditLaunchOptionsAsync()
    {
        var game = SelectedGame;
        if (game is null) return;

        var accountId = await ResolveAccountIdAsync().ConfigureAwait(true);
        if (accountId == 0)
        {
            Log.Warning("No Steam account was found on this computer, so launch options cannot be read.");
            return;
        }

        var result = await Services.LaunchOptions.GetAsync(accountId, game.AppId).ConfigureAwait(true);
        if (!result.Ok)
        {
            Log.Error(result.Message);
            return;
        }

        LaunchOptionsText = result.Value ?? string.Empty;
        IsEditingLaunchOptions = true;
    }

    private async Task SaveLaunchOptionsAsync()
    {
        var game = SelectedGame;
        if (game is null) return;

        var accountId = await ResolveAccountIdAsync().ConfigureAwait(true);
        if (accountId == 0) return;

        // localconfig.vdf is large and Steam-owned; always take a safety copy before editing.
        var backup = await Services.Backups.CreateAsync(
            BackupKind.PreLaunchOptions, BackupScope.ConfigPlusUserConfig, Services.AppInfo.Version).ConfigureAwait(true);

        if (!backup.Ok)
        {
            Log.Error($"Refusing to change launch options because the safety backup failed: {backup.Message}");
            return;
        }

        Log.Info($"Safety backup saved as {backup.Value!.FileName}.");

        var result = await Services.LaunchOptions
            .SetAsync(accountId, game.AppId, game.Name, LaunchOptionsText).ConfigureAwait(true);

        Log.Result(result);
        if (result.Ok) IsEditingLaunchOptions = false;
    }

    private async Task<uint> ResolveAccountIdAsync()
    {
        var accounts = await Services.Accounts.ListAsync().ConfigureAwait(true);
        var current = Services.Accounts.CurrentAutoLoginUser;

        var match = accounts.FirstOrDefault(a => string.Equals(a.AccountName, current, StringComparison.OrdinalIgnoreCase))
                    ?? accounts.FirstOrDefault(a => a.IsMostRecent)
                    ?? (accounts.Count > 0 ? accounts[0] : null);

        return match?.AccountId ?? 0;
    }

    // ===================== Export =====================

    private void ExportCsv()
    {
        // Exports what the user is actually looking at. V2.0 iterated the unfiltered
        // collection, so the export silently ignored the search box.
        var rows = Games.Where(g => _filter.Matches(g)).ToList();

        if (rows.Count == 0)
        {
            Log.Warning("There are no games to export with the current filters.");
            return;
        }

        var dialog = new SaveFileDialog
        {
            Title = "Export games list",
            Filter = "CSV file (*.csv)|*.csv",
            FileName = $"SteamGames_{DateTime.Now:yyyyMMdd}.csv"
        };

        if (dialog.ShowDialog() != true) return;

        try
        {
            var builder = new StringBuilder();
            builder.AppendLine("Name,AppId,SizeBytes,SizeReadable,Library,Drive,LastPlayed,Status");

            foreach (var game in rows)
            {
                builder.AppendLine(string.Join(',',
                    Csv(game.Name),
                    Csv(game.AppId),
                    game.SizeOnDisk.ToString(System.Globalization.CultureInfo.InvariantCulture),
                    Csv(DiskReclamationService.FormatBytes(game.SizeOnDisk)),
                    Csv(game.LibraryPath),
                    Csv(game.DriveLabel),
                    Csv(game.LastPlayedDisplay),
                    Csv(game.StatusDisplay)));
            }

            File.WriteAllText(dialog.FileName, builder.ToString(), Encoding.UTF8);

            Log.Success(IsFilterActive
                ? $"Exported {rows.Count} filtered game(s) to {Path.GetFileName(dialog.FileName)}."
                : $"Exported {rows.Count} game(s) to {Path.GetFileName(dialog.FileName)}.");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log.Error($"Could not export the games list: {ex.Message}");
        }
    }

    /// <summary>Quotes a CSV field, escaping embedded newlines that would break the row.</summary>
    private static string Csv(string? value)
    {
        var text = (value ?? string.Empty).Replace("\r", " ", StringComparison.Ordinal)
                                          .Replace("\n", " ", StringComparison.Ordinal);

        return text.Contains(',', StringComparison.Ordinal) || text.Contains('"', StringComparison.Ordinal)
            ? $"\"{text.Replace("\"", "\"\"", StringComparison.Ordinal)}\""
            : text;
    }
}
