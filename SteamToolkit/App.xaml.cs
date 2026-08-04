using System.Windows;
using System.Windows.Threading;

namespace SteamToolkit;

/// <summary>
/// Interaction logic for App.xaml
/// </summary>
public partial class App : Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        DispatcherUnhandledException += OnDispatcherUnhandledException;

        // "--tray" is baked into the AppStartupShortcutService's boot-time shortcut so a
        // Windows-startup launch starts fully hidden, reachable only via the tray icon.
        // Manual launches (Start Menu/desktop, no arg) always show the window normally.
        bool startHidden = Array.Exists(e.Args, a => a.Equals("--tray", StringComparison.OrdinalIgnoreCase));

        var window = new MainWindow();
        MainWindow = window;

        if (!startHidden)
        {
            window.Show();
        }
    }

    private void OnDispatcherUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        MessageBox.Show(
            $"An unexpected error occurred:\n\n{e.Exception.Message}",
            "Steam Toolkit",
            MessageBoxButton.OK,
            MessageBoxImage.Warning);
        e.Handled = true;
    }
}
