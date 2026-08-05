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

    protected override async void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        DispatcherUnhandledException += OnDispatcherUnhandledException;
        AppDomain.CurrentDomain.UnhandledException += OnDomainUnhandledException;
        TaskScheduler.UnobservedTaskException += OnUnobservedTaskException;

        // Only one instance may run. Without this, the run-at-startup shortcut (which launches
        // with --tray) plus a click on the desktop icon gives two processes, two status timers
        // and two writers racing on settings.json.
        _instanceGuard = SingleInstanceGuard.Acquire();

        if (!_instanceGuard.IsFirstInstance)
        {
            // Ask the running copy to show itself, then exit quietly.
            SingleInstanceGuard.SignalExistingInstance(TimeSpan.FromSeconds(2));
            _instanceGuard.Dispose();
            Shutdown();
            return;
        }

        var args = e.Args ?? Array.Empty<string>();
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

        await viewModel.InitializeAsync().ConfigureAwait(true);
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
