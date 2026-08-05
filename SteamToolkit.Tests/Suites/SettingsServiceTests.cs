using System.IO;
using SteamToolkit.Services;
using SteamToolkit.Shared.Theming;
using SteamToolkit.Tests.Framework;

namespace SteamToolkit.Tests.Suites;

[TestFixture(Name = "Settings persistence")]
public sealed class SettingsServiceTests : IDisposable
{
    private readonly TempDirectory _temp = new("settings");

    private SettingsService NewService() => new(AppPaths.ForDataDirectory(_temp.Path));

    public void Dispose() => _temp.Dispose();

    [Test]
    public void Missing_file_yields_defaults_without_warning()
    {
        using var service = NewService();
        var result = service.Load();

        Assert.False(result.WasReset);
        Assert.Null(result.Warning);
        Assert.Equal(AppTheme.Dark, result.Settings.Theme);
        Assert.True(result.Settings.AutoBackupBeforeRiskyActions);
    }

    [Test]
    public void Round_trips_every_setting()
    {
        using (var service = NewService())
        {
            var settings = new AppSettings
            {
                Theme = AppTheme.Light,
                CustomLaunchArguments = "-silent -noreactlogin",
                CloseBehavior = CloseBehavior.Exit,
                ShowNotifications = false,
                GlobalHotkeyEnabled = true,
                GlobalHotkeyGesture = "Ctrl+Shift+S",
                AutoLaunchSteam = true,
                BackupRetentionCount = 25,
                LogVerbosity = LogVerbosity.Verbose,
                LastPage = "disk"
            };

            Assert.True(service.Save(settings).Ok);
        }

        using var reloaded = NewService();
        var loaded = reloaded.Load().Settings;

        Assert.Equal(AppTheme.Light, loaded.Theme);
        Assert.Equal("-silent -noreactlogin", loaded.CustomLaunchArguments);
        Assert.Equal(CloseBehavior.Exit, loaded.CloseBehavior);
        Assert.False(loaded.ShowNotifications);
        Assert.True(loaded.GlobalHotkeyEnabled);
        Assert.Equal("Ctrl+Shift+S", loaded.GlobalHotkeyGesture);
        Assert.True(loaded.AutoLaunchSteam);
        Assert.Equal(25, loaded.BackupRetentionCount);
        Assert.Equal(LogVerbosity.Verbose, loaded.LogVerbosity);
        Assert.Equal("disk", loaded.LastPage);
    }

    [Test]
    public void Migrates_a_v1_file_that_has_no_schema_version()
    {
        // Exactly the shape Steam Toolkit v1 wrote.
        _temp.WriteFile("settings.json", """
            {
              "CustomLaunchArguments": "-bigpicture",
              "CloseBehavior": "Exit",
              "ShowNotifications": false,
              "GlobalHotkeyEnabled": true,
              "AutoLaunchSteam": true,
              "AutoBackupBeforeRiskyActions": false,
              "Theme": "Light"
            }
            """);

        using var service = NewService();
        var result = service.Load();

        Assert.True(result.Migrated, "a file without SchemaVersion must be recognised as v1");
        Assert.Contains(result.Warning ?? string.Empty, "upgraded", "the user should be told the file was upgraded");
        Assert.False(result.WasReset, "migration must never be mistaken for a reset");

        // Every v1 preference must survive the upgrade untouched.
        Assert.Equal("-bigpicture", result.Settings.CustomLaunchArguments);
        Assert.Equal(CloseBehavior.Exit, result.Settings.CloseBehavior);
        Assert.False(result.Settings.ShowNotifications);
        Assert.True(result.Settings.GlobalHotkeyEnabled);
        Assert.True(result.Settings.AutoLaunchSteam);
        Assert.False(result.Settings.AutoBackupBeforeRiskyActions);
        Assert.Equal(AppTheme.Light, result.Settings.Theme);

        // New V2 fields take their defaults.
        Assert.Equal("Ctrl+Alt+R", result.Settings.GlobalHotkeyGesture);
        Assert.Equal(AppSettings.CurrentSchemaVersion, result.Settings.SchemaVersion);
    }

    [Test]
    public void Corrupt_file_is_quarantined_rather_than_silently_reset()
    {
        _temp.WriteFile("settings.json", "{ this is not valid json ");

        using var service = NewService();
        var result = service.Load();

        Assert.True(result.WasReset);
        Assert.NotNull(result.Warning);
        Assert.Contains(result.Warning!, "settings.corrupt.");

        var quarantined = Directory.GetFiles(_temp.Path, "settings.corrupt.*.json");
        Assert.Count(1, quarantined, "the unreadable file must be preserved, not discarded");
        Assert.Contains(File.ReadAllText(quarantined[0]), "this is not valid json");
    }

    [Test]
    public void Save_is_atomic_and_leaves_no_temp_file()
    {
        using var service = NewService();
        Assert.True(service.Save(new AppSettings { Theme = AppTheme.Light }).Ok);

        Assert.Empty(Directory.GetFiles(_temp.Path, "*.tmp"));
        Assert.True(File.Exists(Path.Combine(_temp.Path, "settings.json")));
    }

    [Test]
    public void Overwriting_an_existing_file_preserves_the_new_content()
    {
        using var service = NewService();
        service.Save(new AppSettings { Theme = AppTheme.Dark, BackupRetentionCount = 5 });
        service.Save(new AppSettings { Theme = AppTheme.Light, BackupRetentionCount = 42 });

        var loaded = service.Load().Settings;
        Assert.Equal(AppTheme.Light, loaded.Theme);
        Assert.Equal(42, loaded.BackupRetentionCount);
        Assert.Empty(Directory.GetFiles(_temp.Path, "*.tmp"));
    }

    [Test]
    public void Debounced_saves_collapse_and_flush_writes_them()
    {
        using var service = NewService();

        for (var i = 1; i <= 10; i++)
        {
            service.RequestSave(new AppSettings { BackupRetentionCount = i });
        }

        Assert.True(service.Flush().Ok);
        Assert.Equal(10, service.Load().Settings.BackupRetentionCount, "the last queued value must win");
    }

    [Test]
    public void Flush_with_nothing_pending_is_a_noop()
    {
        using var service = NewService();
        var result = service.Flush();

        Assert.True(result.Ok);
        Assert.True(result.IsNoOp);
    }

    [Test]
    public void Dispose_flushes_pending_changes()
    {
        using (var service = NewService())
        {
            service.RequestSave(new AppSettings { CustomLaunchArguments = "-flushed-on-dispose" });
        }

        using var reopened = NewService();
        Assert.Equal("-flushed-on-dispose", reopened.Load().Settings.CustomLaunchArguments);
    }

    [Test]
    public void Sanitize_clamps_hand_edited_out_of_range_values()
    {
        _temp.WriteFile("settings.json", """
            {
              "SchemaVersion": 2,
              "BackupRetentionCount": 99999,
              "LowDiskThresholdGb": -40,
              "WindowWidth": 5,
              "WindowHeight": 0,
              "GlobalHotkeyGesture": "   ",
              "Theme": "Dark"
            }
            """);

        using var service = NewService();
        var s = service.Load().Settings;

        Assert.Equal(100, s.BackupRetentionCount);
        Assert.Equal(0, s.LowDiskThresholdGb);
        // Out-of-range sizes are clamped to the nearest allowed bound, not reset to the default.
        Assert.Equal(900d, s.WindowWidth);
        Assert.Equal(600d, s.WindowHeight);
        Assert.Equal("Ctrl+Alt+R", s.GlobalHotkeyGesture);
    }

    [Test]
    public void Unknown_enum_value_falls_back_to_a_safe_default()
    {
        _temp.WriteFile("settings.json", """
            { "SchemaVersion": 2, "Theme": "Dark", "CloseBehavior": "MinimizeToTray" }
            """);

        using var service = NewService();
        Assert.Equal(AppTheme.Dark, service.Load().Settings.Theme);
    }

    [Test]
    public void Log_panel_state_and_height_round_trip()
    {
        using (var service = NewService())
        {
            service.Save(new AppSettings { LogPanelState = LogPanelState.Hidden, LogPanelHeight = 240 });
        }

        using var reopened = NewService();
        var loaded = reopened.Load().Settings;

        Assert.Equal(LogPanelState.Hidden, loaded.LogPanelState);
        Assert.Equal(240d, loaded.LogPanelHeight);
    }

    [Test]
    public void Schema_2_log_panel_flag_migrates_to_the_new_state()
    {
        // A V2.0 file: no LogPanelState, only the old boolean.
        _temp.WriteFile("settings.json", """
            {
              "SchemaVersion": 2,
              "Theme": "Dark",
              "LogPanelExpanded": false
            }
            """);

        using var service = NewService();
        var result = service.Load();

        Assert.True(result.Migrated);
        Assert.Equal(LogPanelState.Collapsed, result.Settings.LogPanelState,
            "a collapsed V2 log must not silently reopen as expanded");
    }

    [Test]
    public void Legacy_log_panel_flag_stays_consistent_with_the_new_state()
    {
        using var service = NewService();
        service.Save(new AppSettings { LogPanelState = LogPanelState.Expanded });

        // The old flag is still written so downgrading to a V2.0 build behaves.
        Assert.Contains(File.ReadAllText(Path.Combine(_temp.Path, "settings.json")), "\"LogPanelExpanded\": true");
    }

    [Test]
    public void Log_panel_height_is_clamped()
    {
        _temp.WriteFile("settings.json", """
            { "SchemaVersion": 3, "Theme": "Dark", "LogPanelHeight": 9999 }
            """);

        using var service = NewService();
        Assert.Equal(480d, service.Load().Settings.LogPanelHeight);
    }

    [Test]
    public void Empty_file_is_treated_as_corrupt()
    {
        _temp.WriteFile("settings.json", "   ");

        using var service = NewService();
        var result = service.Load();

        Assert.True(result.WasReset);
        Assert.NotNull(result.Warning);
    }
}
