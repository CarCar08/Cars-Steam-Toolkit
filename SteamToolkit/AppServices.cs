using System.Windows.Threading;
using SteamToolkit.Services;
using SteamToolkit.Shared.Theming;
using SteamToolkit.Steam;

namespace SteamToolkit;

/// <summary>
/// Builds and owns the object graph.
///
/// <para>Replaces V1's arrangement, where <c>MainViewModel</c>'s constructor newed up eleven
/// services by hand. That made the view model responsible for lifetime as well as presentation,
/// and nothing was ever disposed - timers, the tray icon and the HTTP client all outlived any
/// attempt to shut down cleanly.</para>
///
/// <para>Deliberately a plain composition root rather than a DI container: at this size,
/// constructor injection alone delivers the two things that actually matter - substitutability
/// for tests and deterministic teardown.</para>
/// </summary>
public sealed class AppServices : IDisposable
{
    private bool _disposed;

    public AppServices(IReadOnlyList<string> commandLineArgs, Dispatcher dispatcher)
    {
        CommandLineArgs = commandLineArgs;

        Paths = AppPaths.Resolve(commandLineArgs);
        Paths.TryEnsureDirectories(out _);

        Log = new ActivityLogService(dispatcher);
        Settings = new SettingsService(Paths);
        AppInfo = new AppInfo(Paths);

        Registry = new WindowsRegistryStore();
        SteamPaths = new SteamPathResolver(Registry);

        Session = new SteamSessionService(SteamPaths);
        Uri = new SteamUriService(Registry);
        Library = new GamesLibraryService(SteamPaths);
        Disk = new DiskReclamationService(SteamPaths, Library);
        Backups = new BackupService(SteamPaths, Session, Paths);
        Accounts = new SteamAccountService(SteamPaths, Registry, Session);
        LaunchOptions = new GameLaunchOptionsService(SteamPaths, Session);
        ServerStatus = new SteamServerStatusService();

        Theme = new ThemeService();
        Hotkeys = new HotkeyService();
        Tray = new TrayIcon();

        SteamStartup = new SteamStartupShortcutService();
        AppStartup = new AppStartupShortcutService();

        // Route service-level warnings and settings-write failures into the activity log so
        // they surface to the user rather than vanishing.
        Session.Warning += Log.Warning;
        Settings.SaveFailed += result => Log.Error(result.Message);
    }

    public IReadOnlyList<string> CommandLineArgs { get; }

    /// <summary>True when launched by the startup shortcut, which passes <c>--tray</c>.</summary>
    public bool StartHiddenInTray =>
        CommandLineArgs.Any(a => a.Equals("--tray", StringComparison.OrdinalIgnoreCase));

    public AppPaths Paths { get; }
    public ActivityLogService Log { get; }
    public SettingsService Settings { get; }
    public AppInfo AppInfo { get; }

    public IRegistryStore Registry { get; }
    public ISteamPathProvider SteamPaths { get; }

    public SteamSessionService Session { get; }
    public SteamUriService Uri { get; }
    public GamesLibraryService Library { get; }
    public DiskReclamationService Disk { get; }
    public BackupService Backups { get; }
    public SteamAccountService Accounts { get; }
    public GameLaunchOptionsService LaunchOptions { get; }
    public SteamServerStatusService ServerStatus { get; }

    public ThemeService Theme { get; }
    public HotkeyService Hotkeys { get; }
    public TrayIcon Tray { get; }

    public SteamStartupShortcutService SteamStartup { get; }
    public AppStartupShortcutService AppStartup { get; }

    /// <summary>Loaded settings for this session. Assigned during startup.</summary>
    public AppSettings CurrentSettings { get; set; } = new();

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;

        // Order matters: flush user state before tearing down the things that produce it.
        Settings.Flush();

        Hotkeys.Dispose();
        Tray.Dispose();
        Theme.Dispose();
        ServerStatus.Dispose();
        Settings.Dispose();
        Log.Dispose();
    }
}
