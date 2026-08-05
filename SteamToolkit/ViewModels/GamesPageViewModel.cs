using System.ComponentModel;
using System.IO;
using System.Text;
using System.Windows.Data;
using Microsoft.Win32;
using SteamToolkit.Models;
using SteamToolkit.Shared.Collections;
using SteamToolkit.Shared.Diagnostics;
using SteamToolkit.Shared.Helpers;
using SteamToolkit.Steam;

namespace SteamToolkit.ViewModels;

public enum GameSortMode
{
    Size,
    Name,
    LastPlayed
}

/// <summary>The installed-games browser.</summary>
public sealed class GamesPageViewModel : PageViewModelBase
{
    private ICollectionView? _view;
    private string _searchText = string.Empty;
    private GameSortMode _sortMode = GameSortMode.Size;
    private int _totalGames;
    private string _totalSize = "-";
    private string _problemSummary = string.Empty;
    private InstalledGame? _selectedGame;
    private string _launchOptionsText = string.Empty;
    private bool _isEditingLaunchOptions;

    public GamesPageViewModel(AppServices services) : base(services)
    {
        RefreshCommand = new AsyncRelayCommand(() => LoadAsync(force: true));
        ExportCsvCommand = new RelayCommand(_ => ExportCsv());

        LaunchCommand = new RelayCommand(p => WithGame(p, g => Log.Result(Services.Uri.RunGame(g.AppId, g.Name))));
        OpenFolderCommand = new RelayCommand(p => WithGame(p, g => Log.Result(Services.Uri.OpenFolder(g.FullInstallPath, $"the folder for '{g.Name}'"))));
        VerifyCommand = new RelayCommand(p => WithGame(p, g => Log.Result(Services.Uri.ValidateGame(g.AppId, g.Name))));
        StorePageCommand = new RelayCommand(p => WithGame(p, g => Log.Result(Services.Uri.OpenStorePage(g.AppId, g.Name))));
        UninstallCommand = new RelayCommand(p => WithGame(p, g => Log.Result(Services.Uri.UninstallGame(g.AppId, g.Name))));

        EditLaunchOptionsCommand = new AsyncRelayCommand(BeginEditLaunchOptionsAsync);
        SaveLaunchOptionsCommand = new AsyncRelayCommand(SaveLaunchOptionsAsync);
        CancelLaunchOptionsCommand = new RelayCommand(_ => IsEditingLaunchOptions = false);
    }

    public override string Key => "games";
    public override string Title => "Games Library";
    public override string Subtitle => "Every installed game across all of your Steam libraries.";

    public BulkObservableCollection<InstalledGame> Games { get; } = new();
    public BulkObservableCollection<LibraryFolder> Libraries { get; } = new();
    public BulkObservableCollection<DriveUsageInfo> Drives { get; } = new();

    public ICollectionView? GamesView
    {
        get => _view;
        private set => SetProperty(ref _view, value);
    }

    public int TotalGames
    {
        get => _totalGames;
        private set => SetProperty(ref _totalGames, value);
    }

    public string TotalSize
    {
        get => _totalSize;
        private set => SetProperty(ref _totalSize, value);
    }

    /// <summary>
    /// Surfaces manifests that could not be read. V1 dropped these games silently, so the count
    /// shown was quietly wrong with nothing to indicate it.
    /// </summary>
    public string ProblemSummary
    {
        get => _problemSummary;
        private set
        {
            if (SetProperty(ref _problemSummary, value)) OnPropertyChanged(nameof(HasProblems));
        }
    }

    public bool HasProblems => !string.IsNullOrEmpty(ProblemSummary);

    public string SearchText
    {
        get => _searchText;
        set
        {
            if (SetProperty(ref _searchText, value)) GamesView?.Refresh();
        }
    }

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
    public RelayCommand LaunchCommand { get; }
    public RelayCommand OpenFolderCommand { get; }
    public RelayCommand VerifyCommand { get; }
    public RelayCommand StorePageCommand { get; }
    public RelayCommand UninstallCommand { get; }
    public AsyncRelayCommand EditLaunchOptionsCommand { get; }
    public AsyncRelayCommand SaveLaunchOptionsCommand { get; }
    public RelayCommand CancelLaunchOptionsCommand { get; }

    protected override Task OnActivatedAsync() => LoadAsync(force: false);

    private async Task LoadAsync(bool force)
    {
        if (IsBusy) return;

        IsBusy = true;
        BusyMessage = "Scanning your Steam libraries...";

        try
        {
            var result = await Services.Library.ScanAsync().ConfigureAwait(true);

            // One Reset rather than a change notification per game. V1 cleared and re-added
            // against a live sorted view, which re-sorted on every single Add.
            Games.ReplaceAll(result.Games);
            Libraries.ReplaceAll(result.Libraries);
            Drives.ReplaceAll(result.Drives);

            TotalGames = result.TotalGames;
            TotalSize = DiskReclamationService.FormatBytes(result.TotalSize);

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
        }
    }

    private bool FilterGame(object item)
    {
        if (string.IsNullOrWhiteSpace(SearchText)) return true;
        return item is InstalledGame game
            && game.Name.Contains(SearchText.Trim(), StringComparison.OrdinalIgnoreCase);
    }

    private void ApplySort()
    {
        if (GamesView is null) return;

        GamesView.SortDescriptions.Clear();

        switch (SortMode)
        {
            case GameSortMode.Name:
                GamesView.SortDescriptions.Add(new SortDescription(nameof(InstalledGame.Name), ListSortDirection.Ascending));
                break;
            case GameSortMode.LastPlayed:
                GamesView.SortDescriptions.Add(new SortDescription(nameof(InstalledGame.LastPlayed), ListSortDirection.Descending));
                break;
            default:
                GamesView.SortDescriptions.Add(new SortDescription(nameof(InstalledGame.SizeOnDisk), ListSortDirection.Descending));
                break;
        }
    }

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

        // localconfig.vdf is large and Steam-owned; always take a safety copy before editing it.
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

    private void ExportCsv()
    {
        if (Games.Count == 0)
        {
            Log.Warning("There are no games to export.");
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

            foreach (var game in Games)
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
            Log.Success($"Exported {Games.Count} game(s) to {Path.GetFileName(dialog.FileName)}.");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log.Error($"Could not export the games list: {ex.Message}");
        }
    }

    /// <summary>
    /// Quotes a CSV field. V1's version did not escape embedded newlines, so a game name
    /// containing one produced a malformed row.
    /// </summary>
    private static string Csv(string? value)
    {
        var text = (value ?? string.Empty).Replace("\r", " ", StringComparison.Ordinal)
                                          .Replace("\n", " ", StringComparison.Ordinal);

        return text.Contains(',', StringComparison.Ordinal) || text.Contains('"', StringComparison.Ordinal)
            ? $"\"{text.Replace("\"", "\"\"", StringComparison.Ordinal)}\""
            : text;
    }
}
