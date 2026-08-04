using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace SteamToolkit.Services;

/// <summary>Behavior of the main window's X (close) button.</summary>
public enum CloseBehavior
{
    MinimizeToTray,
    Exit
}

public sealed class AppSettings
{
    public string CustomLaunchArguments { get; set; } = string.Empty;

    // ===================== Phase 2 =====================
    [JsonConverter(typeof(JsonStringEnumConverter))]
    public CloseBehavior CloseBehavior { get; set; } = CloseBehavior.MinimizeToTray;

    public bool ShowNotifications { get; set; } = true;

    public bool GlobalHotkeyEnabled { get; set; } = false;

    public bool AutoLaunchSteam { get; set; } = false;

    // ===================== Phase 3 =====================
    public bool AutoBackupBeforeRiskyActions { get; set; } = true;

    [JsonConverter(typeof(JsonStringEnumConverter))]
    public AppTheme Theme { get; set; } = AppTheme.Dark;
}

/// <summary>
/// Trivial local settings persistence - a single JSON file under %LOCALAPPDATA%\SteamToolkit.
/// Deliberately simple: no framework, read on startup, write on change.
/// </summary>
public sealed class SettingsService
{
    private static readonly string SettingsDir =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "SteamToolkit");

    private static readonly string SettingsPath = Path.Combine(SettingsDir, "settings.json");

    public AppSettings Load()
    {
        try
        {
            if (File.Exists(SettingsPath))
            {
                var json = File.ReadAllText(SettingsPath);
                var settings = JsonSerializer.Deserialize<AppSettings>(json);
                if (settings is not null) return settings;
            }
        }
        catch
        {
            // Fall through to defaults on any read/parse failure.
        }

        return new AppSettings();
    }

    public void Save(AppSettings settings)
    {
        try
        {
            Directory.CreateDirectory(SettingsDir);
            var json = JsonSerializer.Serialize(settings, new JsonSerializerOptions { WriteIndented = true });
            File.WriteAllText(SettingsPath, json);
        }
        catch
        {
            // Best-effort persistence - never crash the app over a settings write failure.
        }
    }
}
