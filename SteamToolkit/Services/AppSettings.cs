using System.Text.Json.Serialization;
using SteamToolkit.Shared.Theming;

namespace SteamToolkit.Services;

/// <summary>What the window's close button does.</summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum CloseBehavior
{
    MinimizeToTray,
    Exit
}

/// <summary>
/// How the activity log panel is displayed.
/// <para>
/// Three states rather than two: <see cref="Collapsed"/> keeps the header strip - which carries
/// the entry count and the copy/export/clear buttons - while <see cref="Hidden"/> reclaims that
/// space entirely.
/// </para>
/// </summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum LogPanelState
{
    Hidden,
    Collapsed,
    Expanded
}

/// <summary>How much detail the activity log records.</summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum LogVerbosity
{
    /// <summary>One summary line per folder. The sane default.</summary>
    Normal,

    /// <summary>One line per file touched. Useful for auditing a cache clean, noisy otherwise.</summary>
    Verbose
}

/// <summary>
/// Everything persisted to <c>settings.json</c>.
/// <para>
/// Property names are kept stable across versions so a V1 file deserialises directly; new
/// fields simply take their defaults. <see cref="SchemaVersion"/> exists so that a genuinely
/// breaking change can be migrated rather than silently misread - V1 had no version field at
/// all, which made any rename an undetectable data-loss migration.
/// </para>
/// </summary>
public sealed class AppSettings
{
    /// <summary>Bumped only when a change cannot be handled by defaults alone.</summary>
    public const int CurrentSchemaVersion = 3;

    /// <summary>
    /// Deliberately defaults to 0, not the current version. A Steam Toolkit v1 file has no
    /// SchemaVersion field at all, so it deserialises to whatever this default is - and if that
    /// default were the current version, a v1 file would look already-migrated and the upgrade
    /// path would never run. <see cref="SettingsService"/> stamps the real version on save.
    /// </summary>
    public int SchemaVersion { get; set; }

    // ---- Steam launch ----

    /// <summary>
    /// Extra arguments appended whenever this app starts or restarts Steam. In V1 this was
    /// bound, persisted and reloaded but never read by any launch path - a completely dead
    /// setting. It is wired up for real in V2.
    /// </summary>
    public string CustomLaunchArguments { get; set; } = string.Empty;

    public bool AutoLaunchSteam { get; set; }

    // ---- Window behaviour ----

    public CloseBehavior CloseBehavior { get; set; } = CloseBehavior.MinimizeToTray;

    public bool ShowNotifications { get; set; } = true;

    public bool GlobalHotkeyEnabled { get; set; }

    /// <summary>Gesture for the Quick Restart hotkey, e.g. <c>Ctrl+Alt+R</c>. V1 hardcoded this.</summary>
    public string GlobalHotkeyGesture { get; set; } = "Ctrl+Alt+R";

    // ---- Appearance ----

    public AppTheme Theme { get; set; } = AppTheme.Dark;

    /// <summary>Nav page shown at startup, by page key. Empty means the Dashboard.</summary>
    public string LastPage { get; set; } = string.Empty;

    public double WindowWidth { get; set; } = 1180;
    public double WindowHeight { get; set; } = 760;
    public bool WindowMaximized { get; set; }

    /// <summary>
    /// Superseded by <see cref="LogPanelState"/> in schema 3, but deliberately kept and still
    /// written on save: this class commits to stable property names, and keeping it means a
    /// downgrade to an older build still behaves sensibly rather than silently losing the setting.
    /// </summary>
    public bool LogPanelExpanded { get; set; } = true;

    public LogPanelState LogPanelState { get; set; } = LogPanelState.Expanded;

    /// <summary>Height of the activity log in pixels, as left by the drag handle.</summary>
    public double LogPanelHeight { get; set; } = 176;

    // ---- Safety ----

    public bool AutoBackupBeforeRiskyActions { get; set; } = true;

    /// <summary>How many routine backups to keep. Safety backups are never pruned regardless.</summary>
    public int BackupRetentionCount { get; set; } = 10;

    /// <summary>Free-space floor, in GB, below which verify/repair warns before running.</summary>
    public int LowDiskThresholdGb { get; set; } = 2;

    public LogVerbosity LogVerbosity { get; set; } = LogVerbosity.Normal;

    // ---- Migration bookkeeping ----

    /// <summary>Set by the installer when upgrading from Steam Toolkit v1, to show a one-time note.</summary>
    public bool MigratedFromV1 { get; set; }

    public AppSettings Clone() => (AppSettings)MemberwiseClone();

    /// <summary>
    /// Clamps out-of-range values that a hand-edited file could contain, so a bad number can
    /// never put the app into a broken state.
    /// </summary>
    public void Sanitize()
    {
        BackupRetentionCount = Math.Clamp(BackupRetentionCount, 1, 100);
        LowDiskThresholdGb = Math.Clamp(LowDiskThresholdGb, 0, 512);
        WindowWidth = double.IsFinite(WindowWidth) ? Math.Clamp(WindowWidth, 900, 6000) : 1180;
        WindowHeight = double.IsFinite(WindowHeight) ? Math.Clamp(WindowHeight, 600, 4000) : 760;
        CustomLaunchArguments = (CustomLaunchArguments ?? string.Empty).Trim();
        GlobalHotkeyGesture = string.IsNullOrWhiteSpace(GlobalHotkeyGesture) ? "Ctrl+Alt+R" : GlobalHotkeyGesture.Trim();
        LastPage ??= string.Empty;

        LogPanelHeight = double.IsFinite(LogPanelHeight) ? Math.Clamp(LogPanelHeight, 88, 480) : 176;

        if (!Enum.IsDefined(Theme)) Theme = AppTheme.Dark;
        if (!Enum.IsDefined(CloseBehavior)) CloseBehavior = CloseBehavior.MinimizeToTray;
        if (!Enum.IsDefined(LogVerbosity)) LogVerbosity = LogVerbosity.Normal;
        if (!Enum.IsDefined(LogPanelState)) LogPanelState = LogPanelState.Expanded;

        // Keep the legacy flag consistent with the state so a downgrade reads the right value.
        LogPanelExpanded = LogPanelState == LogPanelState.Expanded;
    }
}
