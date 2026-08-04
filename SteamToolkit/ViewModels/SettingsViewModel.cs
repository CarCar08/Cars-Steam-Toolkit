using System.Collections.ObjectModel;
using SteamToolkit.Models;
using SteamToolkit.Services;
using SteamToolkit.Shared.Helpers;

namespace SteamToolkit.ViewModels;

public sealed class SettingsViewModel : ViewModelBase
{
    private readonly SteamPathService _pathService;
    private readonly StartupShortcutService _startupShortcutService;
    private readonly AppStartupShortcutService _appStartupShortcutService;
    private readonly SettingsService _settingsService;
    private readonly AppInfoService _appInfoService;
    private readonly ThemeService _themeService;
    private readonly Action<string, LogLevel> _log;

    private readonly AppSettings _settings;

    public ObservableCollection<string> DetectedPaths { get; } = new();

    // ===================== Existing: Steam-itself startup toggle =====================
    private bool _isStartupEnabled;
    public bool IsStartupEnabled
    {
        get => _isStartupEnabled;
        set
        {
            if (_isStartupEnabled == value) return;
            ToggleStartup(value);
        }
    }

    private string _customLaunchArguments = string.Empty;
    public string CustomLaunchArguments
    {
        get => _customLaunchArguments;
        set
        {
            if (SetProperty(ref _customLaunchArguments, value))
            {
                _settings.CustomLaunchArguments = value;
                _settingsService.Save(_settings);
            }
        }
    }

    private string _detectedSteamExe = "(not found)";
    public string DetectedSteamExe
    {
        get => _detectedSteamExe;
        set => SetProperty(ref _detectedSteamExe, value);
    }

    public RelayCommand RefreshDetectedPathsCommand { get; }

    // ===================== Phase 2: Steam Toolkit's own startup toggle =====================
    private bool _isAppStartupEnabled;
    public bool IsAppStartupEnabled
    {
        get => _isAppStartupEnabled;
        set
        {
            if (_isAppStartupEnabled == value) return;
            ToggleAppStartup(value);
        }
    }

    // ===================== Phase 2: close behavior =====================
    public bool IsCloseMinimizeToTray
    {
        get => _settings.CloseBehavior == CloseBehavior.MinimizeToTray;
        set { if (value) SetCloseBehavior(CloseBehavior.MinimizeToTray); }
    }

    public bool IsCloseExit
    {
        get => _settings.CloseBehavior == CloseBehavior.Exit;
        set { if (value) SetCloseBehavior(CloseBehavior.Exit); }
    }

    // ===================== Phase 2: notifications / hotkey / auto-launch toggles =====================
    public bool ShowNotifications
    {
        get => _settings.ShowNotifications;
        set
        {
            if (_settings.ShowNotifications == value) return;
            _settings.ShowNotifications = value;
            _settingsService.Save(_settings);
            OnPropertyChanged();
        }
    }

    public bool GlobalHotkeyEnabled
    {
        get => _settings.GlobalHotkeyEnabled;
        set
        {
            if (_settings.GlobalHotkeyEnabled == value) return;
            _settings.GlobalHotkeyEnabled = value;
            _settingsService.Save(_settings);
            OnPropertyChanged();
        }
    }

    public bool AutoLaunchSteam
    {
        get => _settings.AutoLaunchSteam;
        set
        {
            if (_settings.AutoLaunchSteam == value) return;
            _settings.AutoLaunchSteam = value;
            _settingsService.Save(_settings);
            OnPropertyChanged();
        }
    }

    // ===================== Phase 3: auto-backup toggle =====================
    public bool AutoBackupBeforeRiskyActions
    {
        get => _settings.AutoBackupBeforeRiskyActions;
        set
        {
            if (_settings.AutoBackupBeforeRiskyActions == value) return;
            _settings.AutoBackupBeforeRiskyActions = value;
            _settingsService.Save(_settings);
            OnPropertyChanged();
        }
    }

    // ===================== Phase 3: theme picker =====================
    public AppTheme SelectedTheme
    {
        get => _settings.Theme;
        private set
        {
            if (_settings.Theme == value) return;
            _settings.Theme = value;
            _settingsService.Save(_settings);
            OnPropertyChanged();
            OnPropertyChanged(nameof(IsThemeDark));
            OnPropertyChanged(nameof(IsThemeLight));
            OnPropertyChanged(nameof(IsThemeSystem));
        }
    }

    public bool IsThemeDark
    {
        get => SelectedTheme == AppTheme.Dark;
        set { if (value) SetTheme(AppTheme.Dark); }
    }

    public bool IsThemeLight
    {
        get => SelectedTheme == AppTheme.Light;
        set { if (value) SetTheme(AppTheme.Light); }
    }

    public bool IsThemeSystem
    {
        get => SelectedTheme == AppTheme.System;
        set { if (value) SetTheme(AppTheme.System); }
    }

    // ===================== Phase 3: About card =====================
    public string AppVersionText => _appInfoService.GetVersion();
    public string InstallPathText => _appInfoService.GetInstallPath();
    public string BuildDateText => _appInfoService.GetBuildDate() is { } d ? d.ToString("yyyy-MM-dd HH:mm") : "Unknown";

    public SettingsViewModel(
        SteamPathService pathService,
        StartupShortcutService startupShortcutService,
        AppStartupShortcutService appStartupShortcutService,
        SettingsService settingsService,
        AppSettings settings,
        AppInfoService appInfoService,
        ThemeService themeService,
        Action<string, LogLevel> log)
    {
        _pathService = pathService;
        _startupShortcutService = startupShortcutService;
        _appStartupShortcutService = appStartupShortcutService;
        _settingsService = settingsService;
        _settings = settings;
        _appInfoService = appInfoService;
        _themeService = themeService;
        _log = log;

        _customLaunchArguments = _settings.CustomLaunchArguments;

        RefreshDetectedPathsCommand = new RelayCommand(RefreshDetectedPaths);

        _isStartupEnabled = _startupShortcutService.IsEnabled;
        _isAppStartupEnabled = _appStartupShortcutService.IsEnabled;
        RefreshDetectedPaths();
    }

    private void ToggleStartup(bool enable)
    {
        try
        {
            if (enable)
            {
                var exe = _pathService.GetSteamExePath();
                if (exe is null)
                {
                    _log("Cannot enable startup: Steam executable not found.", LogLevel.Warning);
                    // Re-sync with actual state and bail.
                    OnPropertyChanged(nameof(IsStartupEnabled));
                    return;
                }

                _startupShortcutService.Enable(exe);
                _log("Enabled: Steam will run at Windows startup.", LogLevel.Success);
            }
            else
            {
                _startupShortcutService.Disable();
                _log("Disabled: Steam will no longer run at Windows startup.", LogLevel.Success);
            }
        }
        catch (Exception ex)
        {
            _log($"Failed to update startup shortcut: {ex.Message}", LogLevel.Error);
        }
        finally
        {
            // Re-read the actual on-disk state rather than trusting the requested value.
            _isStartupEnabled = _startupShortcutService.IsEnabled;
            OnPropertyChanged(nameof(IsStartupEnabled));
        }
    }

    private void ToggleAppStartup(bool enable)
    {
        try
        {
            if (enable)
            {
                _appStartupShortcutService.Enable();
                _log("Enabled: Steam Toolkit will run at Windows startup (minimized to tray).", LogLevel.Success);
            }
            else
            {
                _appStartupShortcutService.Disable();
                _log("Disabled: Steam Toolkit will no longer run at Windows startup.", LogLevel.Success);
            }
        }
        catch (Exception ex)
        {
            _log($"Failed to update Steam Toolkit startup shortcut: {ex.Message}", LogLevel.Error);
        }
        finally
        {
            _isAppStartupEnabled = _appStartupShortcutService.IsEnabled;
            OnPropertyChanged(nameof(IsAppStartupEnabled));
        }
    }

    private void SetCloseBehavior(CloseBehavior behavior)
    {
        if (_settings.CloseBehavior == behavior) return;
        _settings.CloseBehavior = behavior;
        _settingsService.Save(_settings);
        OnPropertyChanged(nameof(IsCloseMinimizeToTray));
        OnPropertyChanged(nameof(IsCloseExit));
    }

    private void SetTheme(AppTheme theme)
    {
        SelectedTheme = theme;
        _themeService.ApplyTheme(theme);
    }

    private void RefreshDetectedPaths()
    {
        DetectedPaths.Clear();

        var exe = _pathService.GetSteamExePath();
        DetectedSteamExe = exe ?? "(not found)";

        foreach (var path in _pathService.GetAllLibraryPaths())
        {
            DetectedPaths.Add(path);
        }
    }
}
