using SteamToolkit.Services;
using SteamToolkit.Shared.Collections;
using SteamToolkit.Shared.Helpers;
using SteamToolkit.Shared.Theming;

namespace SteamToolkit.ViewModels;

/// <summary>All user preferences, plus the About and detected-paths readouts.</summary>
public sealed class SettingsPageViewModel : PageViewModelBase
{
    private readonly Action _onLaunchArgumentsChanged;
    private readonly Action<string> _onHotkeyChanged;

    private string _hotkeyStatus = string.Empty;

    public SettingsPageViewModel(AppServices services, Action onLaunchArgumentsChanged, Action<string> onHotkeyChanged)
        : base(services)
    {
        _onLaunchArgumentsChanged = onLaunchArgumentsChanged;
        _onHotkeyChanged = onHotkeyChanged;

        RefreshPathsCommand = new RelayCommand(_ => RefreshPaths());
        OpenDataFolderCommand = new RelayCommand(_ =>
            Log.Result(Services.Uri.OpenFolder(Services.Paths.DataDirectory, "the settings folder")));
    }

    /// <summary>
    /// Path detection is deferred to first navigation. Doing it in the constructor would put a
    /// registry read and several filesystem probes on the startup path, for a page the user may
    /// never open - the same mistake V1 made by scanning the whole games library at launch.
    /// </summary>
    protected override Task OnActivatedAsync()
    {
        RefreshPaths();
        return Task.CompletedTask;
    }

    public override string Key => "settings";
    public override string Title => "Settings";
    public override string Subtitle => "Appearance, startup behaviour and safety options.";

    private AppSettings Settings => Services.CurrentSettings;

    private void Save() => Services.Settings.RequestSave(Settings);

    // ===================== Appearance =====================

    public bool IsThemeDark
    {
        get => Settings.Theme == AppTheme.Dark;
        set { if (value) ApplyTheme(AppTheme.Dark); }
    }

    public bool IsThemeLight
    {
        get => Settings.Theme == AppTheme.Light;
        set { if (value) ApplyTheme(AppTheme.Light); }
    }

    public bool IsThemeSystem
    {
        get => Settings.Theme == AppTheme.System;
        set { if (value) ApplyTheme(AppTheme.System); }
    }

    private void ApplyTheme(AppTheme theme)
    {
        Settings.Theme = theme;
        Services.Theme.ApplyTheme(theme);
        Save();

        OnPropertyChanged(nameof(IsThemeDark));
        OnPropertyChanged(nameof(IsThemeLight));
        OnPropertyChanged(nameof(IsThemeSystem));

        Log.Info($"Theme set to {theme}.");
    }

    // ===================== Steam launch =====================

    public string CustomLaunchArguments
    {
        get => Settings.CustomLaunchArguments;
        set
        {
            if (Settings.CustomLaunchArguments == value) return;

            Settings.CustomLaunchArguments = value ?? string.Empty;
            Save();
            OnPropertyChanged();
            _onLaunchArgumentsChanged();
        }
    }

    public bool AutoLaunchSteam
    {
        get => Settings.AutoLaunchSteam;
        set
        {
            if (Settings.AutoLaunchSteam == value) return;
            Settings.AutoLaunchSteam = value;
            Save();
            OnPropertyChanged();
        }
    }

    // ===================== Startup =====================

    /// <summary>
    /// Both startup toggles verify the shortcut's actual target rather than merely that a file
    /// with the right name exists, and revert visibly if the operation fails.
    /// </summary>
    public bool IsSteamStartupEnabled
    {
        get
        {
            var exe = Services.SteamPaths.Current.ExePath;
            return exe is not null && Services.SteamStartup.IsEnabled(exe);
        }
        set
        {
            var exe = Services.SteamPaths.Current.ExePath;
            if (exe is null)
            {
                Log.Warning("Steam was not found, so it cannot be set to start with Windows.");
                OnPropertyChanged();
                return;
            }

            Log.Result(value ? Services.SteamStartup.Enable(exe) : Services.SteamStartup.Disable());
            OnPropertyChanged();
        }
    }

    public bool IsAppStartupEnabled
    {
        get => Services.AppStartup.IsEnabled(Services.Paths.ExePath);
        set
        {
            Log.Result(value
                ? Services.AppStartup.Enable(Services.Paths.ExePath)
                : Services.AppStartup.Disable());

            OnPropertyChanged();
        }
    }

    // ===================== Window behaviour =====================

    public bool IsCloseMinimizeToTray
    {
        get => Settings.CloseBehavior == CloseBehavior.MinimizeToTray;
        set { if (value) SetCloseBehavior(CloseBehavior.MinimizeToTray); }
    }

    public bool IsCloseExit
    {
        get => Settings.CloseBehavior == CloseBehavior.Exit;
        set { if (value) SetCloseBehavior(CloseBehavior.Exit); }
    }

    private void SetCloseBehavior(CloseBehavior behavior)
    {
        Settings.CloseBehavior = behavior;
        Save();
        OnPropertyChanged(nameof(IsCloseMinimizeToTray));
        OnPropertyChanged(nameof(IsCloseExit));
    }

    public bool ShowNotifications
    {
        get => Settings.ShowNotifications;
        set
        {
            if (Settings.ShowNotifications == value) return;
            Settings.ShowNotifications = value;
            Save();
            OnPropertyChanged();
        }
    }

    // ===================== Hotkey =====================

    public bool GlobalHotkeyEnabled
    {
        get => Settings.GlobalHotkeyEnabled;
        set
        {
            if (Settings.GlobalHotkeyEnabled == value) return;
            Settings.GlobalHotkeyEnabled = value;
            Save();
            OnPropertyChanged();
            _onHotkeyChanged(Settings.GlobalHotkeyGesture);
        }
    }

    public string GlobalHotkeyGesture
    {
        get => Settings.GlobalHotkeyGesture;
        set
        {
            if (Settings.GlobalHotkeyGesture == value) return;
            Settings.GlobalHotkeyGesture = value ?? string.Empty;
            Save();
            OnPropertyChanged();
            _onHotkeyChanged(Settings.GlobalHotkeyGesture);
        }
    }

    public string HotkeyStatus
    {
        get => _hotkeyStatus;
        set => SetProperty(ref _hotkeyStatus, value);
    }

    // ===================== Safety =====================

    public bool AutoBackupBeforeRiskyActions
    {
        get => Settings.AutoBackupBeforeRiskyActions;
        set
        {
            if (Settings.AutoBackupBeforeRiskyActions == value) return;
            Settings.AutoBackupBeforeRiskyActions = value;
            Save();
            OnPropertyChanged();
        }
    }

    public bool VerboseLogging
    {
        get => Settings.LogVerbosity == LogVerbosity.Verbose;
        set
        {
            Settings.LogVerbosity = value ? LogVerbosity.Verbose : LogVerbosity.Normal;
            Services.Log.VerboseEnabled = value;
            Save();
            OnPropertyChanged();
        }
    }

    public int BackupRetentionCount
    {
        get => Settings.BackupRetentionCount;
        set
        {
            if (Settings.BackupRetentionCount == value) return;
            Settings.BackupRetentionCount = value;
            Save();
            OnPropertyChanged();
        }
    }

    public int LowDiskThresholdGb
    {
        get => Settings.LowDiskThresholdGb;
        set
        {
            if (Settings.LowDiskThresholdGb == value) return;
            Settings.LowDiskThresholdGb = value;
            Save();
            OnPropertyChanged();
        }
    }

    // ===================== About =====================

    public string AppVersion => Services.AppInfo.VersionDisplay;
    public string BuildDate => Services.AppInfo.BuildDateDisplay;
    public string InstallPath => Services.AppInfo.InstallPath;
    public string RunMode => Services.AppInfo.ModeDisplay;
    public string SettingsPath => Services.Settings.SettingsFilePath;

    public BulkObservableCollection<string> DetectedPaths { get; } = new();

    public RelayCommand RefreshPathsCommand { get; }
    public RelayCommand OpenDataFolderCommand { get; }

    private void RefreshPaths()
    {
        var paths = Services.SteamPaths.Refresh();
        var lines = new List<string>();

        lines.Add($"Steam executable:  {paths.ExePath ?? "not found"}");
        lines.Add($"Steam folder:      {paths.InstallDir ?? "not found"}");

        if (paths.Libraries.Count == 0)
        {
            lines.Add("Libraries:         none detected");
        }
        else
        {
            for (var i = 0; i < paths.Libraries.Count; i++)
            {
                lines.Add($"Library {i + 1}:         {paths.Libraries[i]}");
            }
        }

        lines.Add($"App data:          {Services.Paths.DataDirectory}");

        foreach (var diagnostic in Services.SteamPaths.Diagnostics)
        {
            lines.Add($"Note:              {diagnostic}");
        }

        DetectedPaths.ReplaceAll(lines);
    }
}
