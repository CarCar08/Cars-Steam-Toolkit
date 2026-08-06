using System.IO;
using System.Windows;
using System.Windows.Threading;
using SteamToolkit.Services;
using SteamToolkit.ViewModels;

namespace SteamToolkit;

public partial class App : Application
{
    private AppServices? _services;
    private SingleInstanceGuard? _instanceGuard;
    private MainWindow? _mainWindow;

    /// <summary>
    /// Set CSTK_TRACE=1 to write a startup trace beside the executable. Startup spans a mutex,
    /// a named pipe, settings loading and theme application before any window exists, so when it
    /// goes wrong there is otherwise nothing to look at.
    /// </summary>
    private static void Trace(string message)
    {
        if (Environment.GetEnvironmentVariable("CSTK_TRACE") != "1") return;

        try
        {
            var dir = Path.GetDirectoryName(Environment.ProcessPath ?? string.Empty);
            if (string.IsNullOrEmpty(dir)) return;

            File.AppendAllText(
                Path.Combine(dir, "startup-trace.log"),
                $"{DateTime.Now:HH:mm:ss.fff} [{Environment.ProcessId}] {message}{Environment.NewLine}");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Tracing must never affect startup.
        }
    }

    protected override async void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        Trace($"OnStartup args=[{string.Join(' ', e.Args ?? Array.Empty<string>())}]");

        DispatcherUnhandledException += OnDispatcherUnhandledException;
        AppDomain.CurrentDomain.UnhandledException += OnDomainUnhandledException;
        TaskScheduler.UnobservedTaskException += OnUnobservedTaskException;

        // One binary, several roles. Setup and uninstall run before the single-instance guard,
        // because setup's whole job may be to close a running copy and replace it.
        if (TryRunSetupMode(e.Args ?? Array.Empty<string>())) return;

        var args = e.Args ?? Array.Empty<string>();

        // Resolved before the guard because the single-instance identity is derived from the
        // data directory.
        var paths = AppPaths.Resolve(args);

        // Only one instance may run per installation. Without this, the run-at-startup shortcut
        // (which launches with --tray) plus a click on the desktop icon gives two processes, two
        // status timers and two writers racing on settings.json.
        //
        // Scoped by data directory so an installed copy and a portable copy do not block each
        // other: they keep completely separate settings, and a portable build silently refusing
        // to start because an installed one happened to be sitting in the tray looks exactly
        // like a crash.
        _instanceGuard = SingleInstanceGuard.Acquire(paths.DataDirectory);

        Trace($"instance guard: isFirst={_instanceGuard.IsFirstInstance} data='{paths.DataDirectory}'");

        if (!_instanceGuard.IsFirstInstance)
        {
            // Ask the running copy to show itself, then exit quietly.
            SingleInstanceGuard.SignalExistingInstance(paths.DataDirectory, TimeSpan.FromSeconds(2));
            _instanceGuard.Dispose();
            Trace("exiting: another instance of this installation is already running");
            Shutdown();
            return;
        }

        _services = new AppServices(args, Dispatcher);

        // Load settings and apply the theme BEFORE the window is created, so a light-theme user
        // never sees a dark frame flash on startup.
        var load = _services.Settings.Load();
        _services.CurrentSettings = load.Settings;
        _services.Theme.ApplyTheme(load.Settings.Theme);

        var viewModel = new MainWindowViewModel(_services);
        _mainWindow = new MainWindow(_services, viewModel);
        MainWindow = _mainWindow;

        _instanceGuard.ActivationRequested += () => Dispatcher.BeginInvoke(new Action(() => _mainWindow?.ShowAndActivate()));
        _instanceGuard.StartListening();

        _services.Log.Info($"{AppPaths.ProductName} {_services.AppInfo.Version} started ({_services.AppInfo.ModeDisplay.ToLowerInvariant()} mode).");

        if (load.Warning is not null)
        {
            if (load.WasReset) _services.Log.Warning(load.Warning);
            else _services.Log.Info(load.Warning);
        }

        if (load.Settings.MigratedFromV1)
        {
            _services.Log.Success("Your settings were carried over from Steam Toolkit v1.");
            load.Settings.MigratedFromV1 = false;
            _services.Settings.RequestSave(load.Settings);
        }

        // --tray comes from the startup shortcut: start hidden, with only the tray icon.
        if (!_services.StartHiddenInTray)
        {
            _mainWindow.Show();
        }
        else
        {
            _services.Log.Info("Started in the notification area. Double-click the tray icon to open.");
        }

        viewModel.SetWindowVisible(!_services.StartHiddenInTray);
        Trace("window shown; initialising view model");

        await viewModel.InitializeAsync().ConfigureAwait(true);
        Trace("startup complete");
    }

    /// <summary>
    /// Decides whether this launch is the setup wizard rather than the app.
    ///
    /// <para>Explicit flags win. Otherwise the executable's own name decides: the setup
    /// deliverable is a copy of this same binary named "…Setup.exe", which is what lets one
    /// build serve as the app, the installer, the uninstaller and the portable edition - and is
    /// why the installer is half the size of V1's, which embedded a second copy of the whole
    /// .NET runtime inside itself.</para>
    /// </summary>
    private bool TryRunSetupMode(IReadOnlyList<string> args)
    {
        var uninstall = args.Any(a => a.Equals("--uninstall", StringComparison.OrdinalIgnoreCase));
        var setup = args.Any(a => a.Equals("--setup", StringComparison.OrdinalIgnoreCase));

        if (!uninstall && !setup)
        {
            // Portable mode is explicitly not setup, even if the file has been renamed.
            if (args.Any(a => a.Equals("--portable", StringComparison.OrdinalIgnoreCase))) return false;

            var fileName = Path.GetFileNameWithoutExtension(Environment.ProcessPath ?? string.Empty);
            if (!fileName.Contains("Setup", StringComparison.OrdinalIgnoreCase)) return false;

            setup = true;
        }

        ShutdownMode = ShutdownMode.OnMainWindowClose;

        var window = new Setup.SetupWindow(uninstall);
        MainWindow = window;
        window.Show();

        return true;
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _services?.Dispose();
        _instanceGuard?.Dispose();

        base.OnExit(e);
    }

    // ================================================================
    // Crash handling
    // ================================================================

    private void OnDispatcherUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        // Record it before showing anything, so the detail survives even if the dialog is dismissed.
        WriteCrashLog(e.Exception, "UI thread");
        _services?.Log.Error($"Unexpected error: {e.Exception.Message}");

        MessageBox.Show(
            $"Something went wrong:\n\n{e.Exception.Message}\n\nDetails were written to the log folder. The app will keep running.",
            AppPaths.ProductName,
            MessageBoxButton.OK,
            MessageBoxImage.Warning);

        e.Handled = true;
    }

    private void OnDomainUnhandledException(object sender, UnhandledExceptionEventArgs e)
    {
        if (e.ExceptionObject is Exception exception) WriteCrashLog(exception, "background thread");
    }

    private void OnUnobservedTaskException(object? sender, UnobservedTaskExceptionEventArgs e)
    {
        WriteCrashLog(e.Exception, "unobserved task");
        _services?.Log.Detail($"Background task error: {e.Exception.Message}");

        // Nothing here should be allowed to tear the process down.
        e.SetObserved();
    }

    private void WriteCrashLog(Exception exception, string source)
    {
        try
        {
            var directory = _services?.Paths.LogsDirectory;
            if (directory is null) return;

            Directory.CreateDirectory(directory);

            var file = Path.Combine(directory, $"error_{DateTime.Now:yyyyMMdd}.log");
            var entry = $"""

                ===== {DateTime.Now:yyyy-MM-dd HH:mm:ss} ({source}) =====
                {exception}

                """;

            File.AppendAllText(file, entry);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Failing to write a crash log must never itself crash the app.
        }
    }
}
