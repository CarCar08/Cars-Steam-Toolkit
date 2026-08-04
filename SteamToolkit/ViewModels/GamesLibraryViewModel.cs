using System.Collections.ObjectModel;
using System.ComponentModel;
using System.IO;
using System.Text;
using System.Windows.Data;
using SteamToolkit.Models;
using SteamToolkit.Services;
using SteamToolkit.Shared.Helpers;

namespace SteamToolkit.ViewModels;

public enum GameSortMode
{
    SizeDescending,
    NameAscending,
    LastPlayedDescending
}

public sealed class GamesLibraryViewModel : ViewModelBase
{
    private readonly GamesLibraryService _gamesLibraryService;
    private readonly SteamUriService _uriService;
    private readonly Action<string, LogLevel> _log;

    public ObservableCollection<InstalledGame> Games { get; } = new();
    public ObservableCollection<LibraryFolder> LibraryBreakdown { get; } = new();
    public ObservableCollection<DriveUsageInfo> DriveUsage { get; } = new();

    public ICollectionView GamesView { get; }

    private int _totalGames;
    public int TotalGames
    {
        get => _totalGames;
        set => SetProperty(ref _totalGames, value);
    }

    private long _totalSize;
    public long TotalSize
    {
        get => _totalSize;
        set => SetProperty(ref _totalSize, value);
    }

    private bool _isLoading;
    public bool IsLoading
    {
        get => _isLoading;
        set => SetProperty(ref _isLoading, value);
    }

    private string _searchText = string.Empty;
    public string SearchText
    {
        get => _searchText;
        set
        {
            if (SetProperty(ref _searchText, value))
            {
                GamesView.Refresh();
            }
        }
    }

    private GameSortMode _sortMode = GameSortMode.SizeDescending;
    public GameSortMode SortMode
    {
        get => _sortMode;
        set
        {
            if (SetProperty(ref _sortMode, value))
            {
                ApplySort();
                OnPropertyChanged(nameof(IsSortBySize));
                OnPropertyChanged(nameof(IsSortByName));
                OnPropertyChanged(nameof(IsSortByLastPlayed));
            }
        }
    }

    public bool IsSortBySize
    {
        get => SortMode == GameSortMode.SizeDescending;
        set { if (value) SortMode = GameSortMode.SizeDescending; }
    }

    public bool IsSortByName
    {
        get => SortMode == GameSortMode.NameAscending;
        set { if (value) SortMode = GameSortMode.NameAscending; }
    }

    public bool IsSortByLastPlayed
    {
        get => SortMode == GameSortMode.LastPlayedDescending;
        set { if (value) SortMode = GameSortMode.LastPlayedDescending; }
    }

    public AsyncRelayCommand RefreshCommand { get; }
    public RelayCommand LaunchCommand { get; }
    public RelayCommand OpenFolderCommand { get; }
    public RelayCommand VerifyCommand { get; }
    public RelayCommand UninstallCommand { get; }
    public RelayCommand ExportCsvCommand { get; }

    public GamesLibraryViewModel(GamesLibraryService gamesLibraryService, SteamUriService uriService, Action<string, LogLevel> log)
    {
        _gamesLibraryService = gamesLibraryService;
        _uriService = uriService;
        _log = log;

        RefreshCommand = new AsyncRelayCommand(LoadAsync);

        LaunchCommand = new RelayCommand(p =>
        {
            if (p is InstalledGame g)
            {
                _uriService.RunGame(g.AppId);
                _log($"Launching {g.Name}...", LogLevel.Info);
            }
        });

        OpenFolderCommand = new RelayCommand(p =>
        {
            if (p is InstalledGame g)
            {
                _uriService.OpenFolder(g.FullInstallPath);
                _log($"Opened folder for {g.Name}.", LogLevel.Info);
            }
        });

        VerifyCommand = new RelayCommand(p =>
        {
            if (p is InstalledGame g)
            {
                _uriService.ValidateGame(g.AppId);
                _log($"Verifying {g.Name} via Steam...", LogLevel.Info);
            }
        });

        UninstallCommand = new RelayCommand(p =>
        {
            if (p is InstalledGame g)
            {
                _uriService.UninstallGame(g.AppId);
                _log($"Requested uninstall of {g.Name} (Steam's own confirm dialog will appear).", LogLevel.Warning);
            }
        });

        ExportCsvCommand = new RelayCommand(ExportCsv);

        GamesView = CollectionViewSource.GetDefaultView(Games);
        GamesView.Filter = FilterGame;
        ApplySort();

        _ = LoadAsync();
    }

    private bool FilterGame(object obj)
    {
        if (string.IsNullOrWhiteSpace(SearchText)) return true;
        return obj is InstalledGame g && g.Name.Contains(SearchText, StringComparison.OrdinalIgnoreCase);
    }

    private void ApplySort()
    {
        GamesView.SortDescriptions.Clear();
        switch (SortMode)
        {
            case GameSortMode.SizeDescending:
                GamesView.SortDescriptions.Add(new SortDescription(nameof(InstalledGame.SizeOnDisk), ListSortDirection.Descending));
                break;
            case GameSortMode.NameAscending:
                GamesView.SortDescriptions.Add(new SortDescription(nameof(InstalledGame.Name), ListSortDirection.Ascending));
                break;
            case GameSortMode.LastPlayedDescending:
                GamesView.SortDescriptions.Add(new SortDescription(nameof(InstalledGame.LastPlayed), ListSortDirection.Descending));
                break;
        }
    }

    private async Task LoadAsync()
    {
        IsLoading = true;
        try
        {
            _log("Scanning installed games...", LogLevel.Info);
            var games = await _gamesLibraryService.GetInstalledGamesAsync();

            Games.Clear();
            foreach (var g in games) Games.Add(g);
            ApplySort();

            LibraryBreakdown.Clear();
            foreach (var lf in games
                         .GroupBy(g => g.LibraryPath, StringComparer.OrdinalIgnoreCase)
                         .Select(grp => new LibraryFolder(grp.Key, grp.ToList()))
                         .OrderByDescending(lf => lf.TotalSizeOnDisk))
            {
                LibraryBreakdown.Add(lf);
            }

            RefreshDriveUsage(games);

            TotalGames = games.Count;
            TotalSize = games.Sum(g => g.SizeOnDisk);

            _log($"Found {TotalGames} installed game(s) across {LibraryBreakdown.Count} librar{(LibraryBreakdown.Count == 1 ? "y" : "ies")}.", LogLevel.Success);
        }
        catch (Exception ex)
        {
            _log($"Failed to scan games library: {ex.Message}", LogLevel.Error);
        }
        finally
        {
            IsLoading = false;
        }
    }

    private void RefreshDriveUsage(List<InstalledGame> games)
    {
        DriveUsage.Clear();

        var byDrive = games
            .GroupBy(g => Path.GetPathRoot(g.LibraryPath) ?? g.LibraryPath, StringComparer.OrdinalIgnoreCase)
            .OrderBy(grp => grp.Key, StringComparer.OrdinalIgnoreCase);

        foreach (var group in byDrive)
        {
            try
            {
                var drive = new DriveInfo(group.Key);
                var used = group.Sum(g => g.SizeOnDisk);
                DriveUsage.Add(new DriveUsageInfo(group.Key, used, drive.TotalSize, drive.AvailableFreeSpace));
            }
            catch
            {
                // Drive info unavailable (e.g. network path) - skip this drive's bar.
            }
        }
    }

    private void ExportCsv()
    {
        try
        {
            var dlg = new Microsoft.Win32.SaveFileDialog
            {
                FileName = $"SteamToolkit_Games_{DateTime.Now:yyyyMMdd_HHmmss}.csv",
                Filter = "CSV files (*.csv)|*.csv|All files (*.*)|*.*"
            };
            if (dlg.ShowDialog() != true) return;

            var sb = new StringBuilder();
            sb.AppendLine("Name,AppId,SizeOnDiskBytes,Library,LastPlayed");
            foreach (var g in Games)
            {
                var lastPlayed = g.LastPlayed.HasValue ? g.LastPlayed.Value.ToString("s") : "Never";
                sb.AppendLine($"{CsvEscape(g.Name)},{g.AppId},{g.SizeOnDisk},{CsvEscape(g.LibraryPath)},{lastPlayed}");
            }

            File.WriteAllText(dlg.FileName, sb.ToString());
            _log($"Exported games library to {dlg.FileName}.", LogLevel.Success);
        }
        catch (Exception ex)
        {
            _log($"Failed to export CSV: {ex.Message}", LogLevel.Error);
        }
    }

    private static string CsvEscape(string s) =>
        s.Contains(',') || s.Contains('"') ? $"\"{s.Replace("\"", "\"\"")}\"" : s;
}
