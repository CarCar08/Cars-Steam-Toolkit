using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Threading;
using SteamToolkit.Models;
using SteamToolkit.Services;
using SteamToolkit.Shared.Helpers;

namespace SteamToolkit.ViewModels;

public sealed class MainViewModel : ViewModelBase
{
    private readonly SteamPathService _pathService;
    private readonly SteamProcessService _processService;
    private readonly AppSettings _appSettings;

    private readonly DispatcherTimer _statusTimer;

    public ObservableCollection<LogEntry> LogEntries { get; } = new();

    public ControlViewModel Control { get; }
    public GamesLibraryViewModel GamesLibrary { get; }
    public MaintenanceViewModel Maintenance { get; }
    public SettingsViewModel Settings { get; }

    /// <summary>Shared, single-source-of-truth persisted settings instance (mutated in place by SettingsViewModel).</summary>
    public AppSettings AppSettings => _appSettings;

    public TrayIconService Tray { get; }

    public ThemeService ThemeService { get; }

    private object _currentView;
    public object CurrentView
    {
        get => _currentView;
        set => SetProperty(ref _currentView, value);
    }

    private string _steamStatusText = "Steam: Not Running";
    public string SteamStatusText
    {
        get => _steamStatusText;
        set => SetProperty(ref _steamStatusText, value);
    }

    private bool _isSteamRunning;
    public bool IsSteamRunning
    {
        get => _isSteamRunning;
        set => SetProperty(ref _isSteamRunning, value);
    }

    private string _servicesStatusText = "Services: Offline";
    public string ServicesStatusText
    {
        get => _servicesStatusText;
        set => SetProperty(ref _servicesStatusText, value);
    }

    private bool _isServicesOnline;
    public bool IsServicesOnline
    {
        get => _isServicesOnline;
        set => SetProperty(ref _isServicesOnline, value);
    }

    private int _selectedNavIndex;
    public int SelectedNavIndex
    {
        get => _selectedNavIndex;
        set
        {
            if (SetProperty(ref _selectedNavIndex, value))
            {
                CurrentView = value switch
                {
                    0 => Control,
                    1 => GamesLibrary,
                    2 => Maintenance,
                    3 => Settings,
                    _ => Control
                };
            }
        }
    }

    public RelayCommand SelectNavCommand { get; }
    public RelayCommand CopyLogCommand { get; }
    public RelayCommand ExportLogCommand { get; }

    public MainViewModel()
    {
        _pathService = new SteamPathService();
        _processService = new SteamProcessService(_pathService);
        _processService.Warning += msg => Log(msg, LogLevel.Warning);

        var gamesLibraryService = new GamesLibraryService(_pathService);
        var cacheCleanerService = new CacheCleanerService(_processService);
        var startupShortcutService = new StartupShortcutService();
        var appStartupShortcutService = new AppStartupShortcutService();
        var uriService = new SteamUriService();
        var statusService = new SteamStatusService();
        var settingsService = new SettingsService();
        var configBackupService = new ConfigBackupService(_pathService, _processService);
        var appInfoService = new AppInfoService();

        _appSettings = settingsService.Load();

        ThemeService = new ThemeService();
        ThemeService.ApplyTheme(_appSettings.Theme);

        Tray = new TrayIconService(_processService);
        Tray.ShowRequested += () => ShowWindowRequested?.Invoke();
        Tray.ExitRequested += () => ExitRequested?.Invoke();

        Control = new ControlViewModel(_pathService, _processService, uriService, Log);
        GamesLibrary = new GamesLibraryViewModel(gamesLibraryService, uriService, Log);
        Maintenance = new MaintenanceViewModel(_pathService, _processService, cacheCleanerService, statusService, configBackupService, _appSettings, Log);
        Settings = new SettingsViewModel(_pathService, startupShortcutService, appStartupShortcutService, settingsService, _appSettings, appInfoService, ThemeService, Log);

        _currentView = Control;

        SelectNavCommand = new RelayCommand(p =>
        {
            if (p is string s && int.TryParse(s, out var idx)) SelectedNavIndex = idx;
        });

        CopyLogCommand = new RelayCommand(CopyLog);
        ExportLogCommand = new RelayCommand(ExportLog);

        _statusTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
        _statusTimer.Tick += (_, _) => RefreshStatus();
        _statusTimer.Start();

        Log("Steam Toolkit started.", LogLevel.Info);
        RefreshStatus();

        if (_appSettings.AutoLaunchSteam)
        {
            _ = AutoLaunchSteamIfNeededAsync();
        }
    }

    /// <summary>Raised when the tray icon requests the main window be shown/restored.</summary>
    public event Action? ShowWindowRequested;

    /// <summary>Raised when "Exit Steam Toolkit" is chosen from the tray menu.</summary>
    public event Action? ExitRequested;

    private async Task AutoLaunchSteamIfNeededAsync()
    {
        try
        {
            if (_processService.GetStatus().IsRunning) return;
            Log("Auto-launching Steam (enabled in Settings)...", LogLevel.Info);
            await _processService.StartIfNotRunningAsync();
        }
        catch (Exception ex)
        {
            Log($"Auto-launch of Steam failed: {ex.Message}", LogLevel.Warning);
        }
    }

    private void RefreshStatus()
    {
        var status = _processService.GetStatus();
        IsSteamRunning = status.IsRunning;
        SteamStatusText = status.DisplayText;
        Tray.UpdateStatus(status.IsRunning, status.ProcessId);

        var installDir = _pathService.GetSteamInstallDir();
        IsServicesOnline = installDir is not null;
        ServicesStatusText = IsServicesOnline ? "Services: Online" : "Services: Offline";
    }

    public void Log(string message, LogLevel level)
    {
        void Append()
        {
            LogEntries.Add(new LogEntry(DateTime.Now, message, level));
            while (LogEntries.Count > 500) LogEntries.RemoveAt(0);

            if (level != LogLevel.Info && _appSettings.ShowNotifications)
            {
                var icon = level switch
                {
                    LogLevel.Success => System.Windows.Forms.ToolTipIcon.Info,
                    LogLevel.Warning => System.Windows.Forms.ToolTipIcon.Warning,
                    LogLevel.Error => System.Windows.Forms.ToolTipIcon.Error,
                    _ => System.Windows.Forms.ToolTipIcon.None
                };
                Tray.ShowBalloon("Steam Toolkit", message, icon);
            }
        }

        if (Application.Current?.Dispatcher.CheckAccess() == true)
        {
            Append();
        }
        else
        {
            Application.Current?.Dispatcher.Invoke(Append);
        }
    }

    private void CopyLog()
    {
        try
        {
            var text = string.Join(Environment.NewLine, LogEntries.Select(e => e.DisplayText));
            if (text.Length > 0)
            {
                Clipboard.SetText(text);
                Log("Activity log copied to clipboard.", LogLevel.Success);
            }
        }
        catch (Exception ex)
        {
            Log($"Failed to copy log: {ex.Message}", LogLevel.Error);
        }
    }

    private void ExportLog()
    {
        try
        {
            var dlg = new Microsoft.Win32.SaveFileDialog
            {
                FileName = $"SteamToolkit_Log_{DateTime.Now:yyyyMMdd_HHmmss}.txt",
                Filter = "Text files (*.txt)|*.txt|All files (*.*)|*.*"
            };
            if (dlg.ShowDialog() != true) return;

            var text = string.Join(Environment.NewLine, LogEntries.Select(e => e.DisplayText));
            System.IO.File.WriteAllText(dlg.FileName, text);
            Log($"Activity log exported to {dlg.FileName}.", LogLevel.Success);
        }
        catch (Exception ex)
        {
            Log($"Failed to export log: {ex.Message}", LogLevel.Error);
        }
    }
}
