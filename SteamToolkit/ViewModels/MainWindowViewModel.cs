using System.IO;
using System.Windows;
using System.Windows.Threading;
using Microsoft.Win32;
using SteamToolkit.Models;
using SteamToolkit.Services;
using SteamToolkit.Shared.Collections;
using SteamToolkit.Shared.Helpers;

namespace SteamToolkit.ViewModels;

/// <summary>One entry in the navigation rail.</summary>
public sealed class NavItemViewModel : ViewModelBase
{
    private bool _isSelected;

    public NavItemViewModel(PageViewModelBase page, string glyph, Action<NavItemViewModel> onSelected)
    {
        Page = page;
        Glyph = glyph;
        OnSelected = onSelected;
    }

    public PageViewModelBase Page { get; }
    public string Glyph { get; }
    public string Label => Page.Title;
    public string Tooltip => Page.Subtitle;
    private Action<NavItemViewModel> OnSelected { get; }

    public bool IsSelected
    {
        get => _isSelected;
        set
        {
            if (!SetProperty(ref _isSelected, value)) return;
            if (value) OnSelected(this);
        }
    }
}

/// <summary>
/// The shell: navigation, window commands, status polling and the activity log.
/// </summary>
public sealed class MainWindowViewModel : ViewModelBase, IDisposable
{
    /// <summary>Poll interval while the window is visible.</summary>
    private static readonly TimeSpan VisiblePollInterval = TimeSpan.FromSeconds(3);

    /// <summary>
    /// Much slower while hidden in the tray. V1 polled every two seconds forever, which for a
    /// tray app meant thirty process enumerations a minute until reboot.
    /// </summary>
    private static readonly TimeSpan HiddenPollInterval = TimeSpan.FromSeconds(15);

    private readonly AppServices _services;
    private readonly DispatcherTimer _statusTimer;
    private readonly DispatcherTimer _serverStatusTimer;

    private PageViewModelBase? _currentPage;
    private bool _isSteamRunning;
    private string _steamStatusText = "Steam: checking...";
    private bool _isServicesOnline;
    private string _servicesStatusText = "Services: checking...";
    private LogPanelState _logState = LogPanelState.Expanded;
    private bool _isWindowVisible = true;
    private bool _isMaximized;
    private bool _disposed;

    public MainWindowViewModel(AppServices services)
    {
        _services = services;

        Control = new ControlPageViewModel(services);
        Dashboard = new DashboardPageViewModel(services, Control);
        Games = new GamesPageViewModel(services);
        Disk = new DiskPageViewModel(services);
        Maintenance = new MaintenancePageViewModel(services);
        Account = new AccountPageViewModel(services);
        SettingsPage = new SettingsPageViewModel(services, Control.NotifyLaunchArgumentsChanged, ApplyHotkey);

        NavItems = new BulkObservableCollection<NavItemViewModel>(new[]
        {
            NavItem(Dashboard, "IconDashboard"),
            NavItem(Control, "IconControl"),
            NavItem(Games, "IconGames"),
            NavItem(Disk, "IconDisk"),
            NavItem(Maintenance, "IconMaintenance"),
            NavItem(Account, "IconAccount"),
            NavItem(SettingsPage, "IconSettings")
        });

        CopyLogCommand = new RelayCommand(_ => CopyLog());
        ExportLogCommand = new RelayCommand(_ => ExportLog());
        ClearLogCommand = new RelayCommand(_ => _services.Log.Clear());
        ToggleLogCommand = new RelayCommand(_ =>
            LogState = LogState == LogPanelState.Expanded ? LogPanelState.Collapsed : LogPanelState.Expanded);
        HideLogCommand = new RelayCommand(_ => LogState = LogPanelState.Hidden);
        ShowLogCommand = new RelayCommand(_ => LogState = LogPanelState.Expanded);

        MinimizeCommand = new RelayCommand(_ => MinimizeRequested?.Invoke());
        MaximizeRestoreCommand = new RelayCommand(_ => MaximizeRestoreRequested?.Invoke());
        CloseCommand = new RelayCommand(_ => CloseRequested?.Invoke());

        // ---- keyboard shortcut targets ----
        RefreshCurrentPageCommand = new RelayCommand(_ => _ = CurrentPage?.ActivateAsync(force: true));
        FocusSearchCommand = new RelayCommand(_ => CurrentPage?.RequestSearchFocus());
        CopyDiagnosticsCommand = new RelayCommand(_ => CopyDiagnostics());

        // Ctrl+1..7 by nav-rail position. Out-of-range does nothing rather than throwing, since
        // the binding is registered for a fixed seven keys and the rail could shrink.
        GoToPageCommand = new RelayCommand(parameter =>
        {
            if (parameter is not int index || index < 0 || index >= NavItems.Count) return;
            Select(NavItems[index]);
        });

        _statusTimer = new DispatcherTimer { Interval = VisiblePollInterval };
        _statusTimer.Tick += (_, _) => RefreshSteamStatus();

        _serverStatusTimer = new DispatcherTimer { Interval = TimeSpan.FromMinutes(2) };
        _serverStatusTimer.Tick += (_, _) => _ = RefreshServerStatusAsync();

        WireTray();
    }

    // ===================== Pages =====================

    public DashboardPageViewModel Dashboard { get; }
    public ControlPageViewModel Control { get; }
    public GamesPageViewModel Games { get; }
    public DiskPageViewModel Disk { get; }
    public MaintenancePageViewModel Maintenance { get; }
    public AccountPageViewModel Account { get; }
    public SettingsPageViewModel SettingsPage { get; }

    public BulkObservableCollection<NavItemViewModel> NavItems { get; }

    public ActivityLogService ActivityLog => _services.Log;

    public PageViewModelBase? CurrentPage
    {
        get => _currentPage;
        private set => SetProperty(ref _currentPage, value);
    }

    // ===================== Status =====================

    public bool IsSteamRunning
    {
        get => _isSteamRunning;
        private set => SetProperty(ref _isSteamRunning, value);
    }

    public string SteamStatusText
    {
        get => _steamStatusText;
        private set => SetProperty(ref _steamStatusText, value);
    }

    public bool IsServicesOnline
    {
        get => _isServicesOnline;
        private set => SetProperty(ref _isServicesOnline, value);
    }

    public string ServicesStatusText
    {
        get => _servicesStatusText;
        private set => SetProperty(ref _servicesStatusText, value);
    }

    // ===================== Log panel =====================

    /// <summary>
    /// Three states rather than two. Collapsed keeps the header strip - which carries the entry
    /// count and the copy/export/clear buttons - while Hidden reclaims that space entirely.
    /// </summary>
    public LogPanelState LogState
    {
        get => _logState;
        set
        {
            if (!SetProperty(ref _logState, value)) return;

            OnPropertyChanged(nameof(IsLogExpanded));
            OnPropertyChanged(nameof(IsLogVisible));
            OnPropertyChanged(nameof(LogToggleGlyph));

            _services.CurrentSettings.LogPanelState = value;
            _services.CurrentSettings.LogPanelExpanded = value == LogPanelState.Expanded;
            _services.Settings.RequestSave(_services.CurrentSettings);

            LogStateChanged?.Invoke(value);
        }
    }

    public bool IsLogExpanded => LogState == LogPanelState.Expanded;

    public bool IsLogVisible => LogState != LogPanelState.Hidden;

    public string LogToggleGlyph => Glyph(IsLogExpanded ? "IconChevronDown" : "IconChevronUp");

    /// <summary>Raised so the window can animate the row height.</summary>
    public event Action<LogPanelState>? LogStateChanged;

    public string LogSummary => $"{ActivityLog.Entries.Count} entries";

    // ===================== Window =====================

    public bool IsMaximized
    {
        get => _isMaximized;
        set
        {
            if (SetProperty(ref _isMaximized, value)) OnPropertyChanged(nameof(MaximizeGlyph));
        }
    }

    /// <summary>Restore glyph when maximised, maximise glyph otherwise.</summary>
    public string MaximizeGlyph => Glyph(IsMaximized ? "IconWindowRestore" : "IconWindowMaximize");

    /// <summary>Looks an icon glyph up from the theme dictionaries.</summary>
    private static string Glyph(string key) => Application.Current?.TryFindResource(key) as string ?? string.Empty;

    public string WindowTitle => AppPaths.ProductName;

    public event Action? MinimizeRequested;
    public event Action? MaximizeRestoreRequested;
    public event Action? CloseRequested;
    public event Action? ShowWindowRequested;
    public event Action? ExitRequested;

    public RelayCommand CopyLogCommand { get; }
    public RelayCommand ExportLogCommand { get; }
    public RelayCommand ClearLogCommand { get; }
    public RelayCommand ToggleLogCommand { get; }
    public RelayCommand HideLogCommand { get; }
    public RelayCommand ShowLogCommand { get; }
    public RelayCommand MinimizeCommand { get; }
    public RelayCommand MaximizeRestoreCommand { get; }
    public RelayCommand CloseCommand { get; }
    public RelayCommand RefreshCurrentPageCommand { get; }
    public RelayCommand FocusSearchCommand { get; }
    public RelayCommand GoToPageCommand { get; }
    public RelayCommand CopyDiagnosticsCommand { get; }

    // ===================== Lifecycle =====================

    /// <summary>Called once after the window exists and settings have loaded.</summary>
    public async Task InitializeAsync()
    {
        LogState = _services.CurrentSettings.LogPanelState;
        _services.Log.VerboseEnabled = _services.CurrentSettings.LogVerbosity == LogVerbosity.Verbose;

        _services.Log.Entries.CollectionChanged += (_, _) => OnPropertyChanged(nameof(LogSummary));
        _services.Log.NotableEntryLogged += OnNotableEntry;

        RefreshSteamStatus();
        _statusTimer.Start();
        _serverStatusTimer.Start();

        var startingKey = string.IsNullOrWhiteSpace(_services.CurrentSettings.LastPage)
            ? Dashboard.Key
            : _services.CurrentSettings.LastPage;

        var target = NavItems.FirstOrDefault(n => n.Page.Key == startingKey) ?? NavItems[0];
        target.IsSelected = true;

        if (_services.CurrentSettings.GlobalHotkeyEnabled)
        {
            ApplyHotkey(_services.CurrentSettings.GlobalHotkeyGesture);
        }

        if (_services.CurrentSettings.AutoLaunchSteam && !IsSteamRunning)
        {
            _services.Log.Info("Starting Steam because 'Launch Steam on start' is enabled.");
            _services.Log.Result(await _services.Session.StartAsync(_services.CurrentSettings.CustomLaunchArguments)
                .ConfigureAwait(true));
        }

        await RefreshServerStatusAsync().ConfigureAwait(true);
    }

    /// <summary>Lets the shell slow polling right down while hidden in the tray.</summary>
    public void SetWindowVisible(bool visible)
    {
        _isWindowVisible = visible;
        _statusTimer.Interval = visible ? VisiblePollInterval : HiddenPollInterval;

        if (visible) RefreshSteamStatus();
    }

    private NavItemViewModel NavItem(PageViewModelBase page, string glyphKey)
    {
        var glyph = Application.Current?.TryFindResource(glyphKey) as string ?? "?";
        return new NavItemViewModel(page, glyph, Select);
    }

    private void Select(NavItemViewModel item)
    {
        foreach (var other in NavItems)
        {
            if (!ReferenceEquals(other, item)) other.IsSelected = false;
        }

        CurrentPage = item.Page;

        _services.CurrentSettings.LastPage = item.Page.Key;
        _services.Settings.RequestSave(_services.CurrentSettings);

        PageChanged?.Invoke();

        // Pages load their data on first navigation rather than at startup.
        _ = item.Page.ActivateAsync();
    }

    public event Action? PageChanged;

    private void RefreshSteamStatus()
    {
        var status = _services.Session.GetStatus();

        IsSteamRunning = status.IsRunning;
        SteamStatusText = status.DisplayText;

        _services.Tray.UpdateStatus(status.IsRunning, status.ProcessId);
        Account.NotifySteamStatusChanged(status.IsRunning);
    }

    private async Task RefreshServerStatusAsync()
    {
        try
        {
            var results = await _services.ServerStatus.CheckAllAsync().ConfigureAwait(true);
            var online = results.Count(r => r.IsOnline);

            IsServicesOnline = online == results.Count;
            ServicesStatusText = online == results.Count
                ? "Steam services: Online"
                : online == 0 ? "Steam services: Unreachable" : "Steam services: Partly reachable";
        }
        catch (Exception ex)
        {
            // Never allowed to escape: V1's equivalent ran from an async void handler and its
            // exceptions reached the global handler, popping a dialog every 30 seconds.
            IsServicesOnline = false;
            ServicesStatusText = "Steam services: Unknown";
            _services.Log.Detail($"Server status check failed: {ex.Message}");
        }
    }

    private void ApplyHotkey(string gesture)
    {
        if (!_services.CurrentSettings.GlobalHotkeyEnabled)
        {
            _services.Hotkeys.Unregister();
            SettingsPage.HotkeyStatus = "Global shortcut is turned off.";
            return;
        }

        var result = _services.Hotkeys.Register(gesture);
        SettingsPage.HotkeyStatus = result.Message;

        if (!result.Ok) _services.Log.Warning(result.Message);
        else _services.Log.Info(result.Message);
    }

    private void WireTray()
    {
        var tray = _services.Tray;

        tray.ShowRequested += () => ShowWindowRequested?.Invoke();
        tray.ExitRequested += () => ExitRequested?.Invoke();

        // Tray actions run the same commands as the buttons, so they log and notify identically.
        // V1's tray called the services directly and produced no feedback whatsoever.
        tray.QuickRestartRequested += () => Dispatch(() => _ = Control.QuickRestartCommand.ExecuteAsync());
        tray.StartRequested += () => Dispatch(() => _ = Control.StartCommand.ExecuteAsync());
        tray.StopRequested += () => Dispatch(() => _ = Control.StopCommand.ExecuteAsync());
        tray.RestartWebHelperRequested += () => Dispatch(() => _ = Control.RestartWebHelperCommand.ExecuteAsync());

        _services.Hotkeys.HotkeyPressed += () => Dispatch(() =>
        {
            _services.Log.Info("Quick Restart triggered by global shortcut.");
            _ = Control.QuickRestartCommand.ExecuteAsync();
        });
    }

    private static void Dispatch(Action action)
    {
        var dispatcher = Application.Current?.Dispatcher;
        if (dispatcher is null || dispatcher.CheckAccess()) action();
        else dispatcher.BeginInvoke(action);
    }

    private void OnNotableEntry(LogEntry entry)
    {
        // The log is where failures go. Silently keeping it hidden is how a user misses one,
        // so a warning or error reveals the panel rather than disappearing into it.
        if (entry.Level is LogLevel.Warning or LogLevel.Error && LogState == LogPanelState.Hidden)
        {
            LogState = LogPanelState.Collapsed;
        }

        if (!_services.CurrentSettings.ShowNotifications) return;

        // Only notify when the window is not in front of the user anyway.
        if (_isWindowVisible) return;

        _services.Tray.ShowBalloon(AppPaths.ProductName, entry.Message, TrayIcon.IconFor(entry.Level));
    }

    private void CopyLog()
    {
        try
        {
            Clipboard.SetText(_services.Log.ToPlainText());
            _services.Log.Success("Activity log copied to the clipboard.");
        }
        catch (Exception ex) when (ex is System.Runtime.InteropServices.COMException or InvalidOperationException)
        {
            _services.Log.Error($"Could not copy the log: {ex.Message}");
        }
    }

    /// <summary>
    /// Puts a full environment summary on the clipboard - version, Steam paths, every library
    /// with its live status, the real drive list and the recent log.
    /// <para>
    /// The library list comes from <c>libraryfolders.vdf</c> rather than the resolved path list,
    /// because an entry that no longer resolves is exactly the kind of thing being chased and is
    /// invisible in the verified list.
    /// </para>
    /// </summary>
    private void CopyDiagnostics()
    {
        try
        {
            var scan = new Steam.LibraryFoldersEditor(() => _services.Session.GetStatus().IsRunning)
                .Scan(_services.SteamPaths.Current);

            Clipboard.SetText(DiagnosticsReport.Build(_services, scan.Ok ? scan.Value : null));
            _services.Log.Success("Diagnostics copied to the clipboard.");
        }
        catch (Exception ex) when (ex is System.Runtime.InteropServices.COMException or InvalidOperationException or IOException)
        {
            _services.Log.Error($"Could not copy diagnostics: {ex.Message}");
        }
    }

    private void ExportLog()
    {
        var dialog = new SaveFileDialog
        {
            Title = "Export activity log",
            Filter = "Text file (*.txt)|*.txt",
            FileName = $"SteamToolkitLog_{DateTime.Now:yyyyMMdd_HHmmss}.txt"
        };

        if (dialog.ShowDialog() != true) return;

        try
        {
            File.WriteAllText(dialog.FileName, _services.Log.ToPlainText());
            _services.Log.Success($"Activity log exported to {Path.GetFileName(dialog.FileName)}.");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _services.Log.Error($"Could not export the log: {ex.Message}");
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;

        _statusTimer.Stop();
        _serverStatusTimer.Stop();
        _services.Log.NotableEntryLogged -= OnNotableEntry;
    }
}
