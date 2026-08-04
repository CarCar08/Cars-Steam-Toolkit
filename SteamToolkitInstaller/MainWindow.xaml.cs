using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using SteamToolkitInstaller.Services;
using SteamToolkitInstaller.Views;

namespace SteamToolkitInstaller;

/// <summary>
/// Single-window host: a ContentControl ("PageHost") swapped between the install/uninstall
/// page UserControls. No separate navigation framework - each page just raises a plain event
/// when the user picks Next/Back/Cancel/Close, and this class decides what page comes next.
/// </summary>
public partial class MainWindow : Window
{
    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int attrValue, int attrSize);

    private readonly bool _isUninstall;
    private readonly InstallerService _installerService = new();
    private readonly UninstallerService _uninstallerService = new();
    private readonly InstallStateDetector _installStateDetector = new();

    // Carried across the install wizard's pages.
    private string _installDir = InstallerService.DefaultInstallDir;
    private InstallOptions _options = new(true, false, true);

    public MainWindow(bool isUninstall)
    {
        InitializeComponent();
        _isUninstall = isUninstall;
        Title = isUninstall ? "Steam Toolkit Uninstall" : "Steam Toolkit Setup";

        Loaded += (_, _) =>
        {
            if (_isUninstall) ShowUninstallConfirm();
            else ShowWelcome();
        };
    }

    // ===================== Install flow =====================

    private void ShowWelcome()
    {
        var page = new WelcomePage(_installStateDetector);
        page.InstallRequested += (_, dir) =>
        {
            _installDir = dir;
            ShowOptions();
        };
        page.UpdateRequested += async (_, _) =>
        {
            _installDir = _installStateDetector.InstallLocation ?? InstallerService.DefaultInstallDir;
            await RunUpdateAsync();
        };
        page.UninstallInsteadRequested += (_, _) => ShowUninstallConfirm();
        page.CancelRequested += (_, _) => Close();
        PageHost.Content = page;
    }

    private async Task RunUpdateAsync()
    {
        var page = new ProgressPage();
        page.SetTitle("Updating Steam Toolkit...");
        PageHost.Content = page;

        var progress = new Progress<string>(page.ReportStep);

        try
        {
            var desktopShortcutPath = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), "Steam Toolkit.lnk");
            var refreshDesktopShortcut = File.Exists(desktopShortcutPath);

            await _installerService.UpdateAsync(_installDir, refreshDesktopShortcut, progress);
            ShowFinish(isUpdate: true);
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, $"Update failed:\n\n{ex.Message}", "Steam Toolkit Setup", MessageBoxButton.OK, MessageBoxImage.Error);
            ShowWelcome();
        }
    }

    private void ShowOptions()
    {
        var page = new OptionsPage();
        page.ContinueRequested += async (_, options) =>
        {
            _options = options;
            await RunInstallAsync();
        };
        page.BackRequested += (_, _) => ShowWelcome();
        PageHost.Content = page;
    }

    private async Task RunInstallAsync()
    {
        var page = new ProgressPage();
        page.SetTitle("Installing Steam Toolkit...");
        PageHost.Content = page;

        var progress = new Progress<string>(page.ReportStep);

        try
        {
            await _installerService.InstallAsync(_installDir, _options.CreateStartMenuShortcut, _options.CreateDesktopShortcut, progress);
            ShowFinish();
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, $"Installation failed:\n\n{ex.Message}", "Steam Toolkit Setup", MessageBoxButton.OK, MessageBoxImage.Error);
            ShowWelcome();
        }
    }

    private void ShowFinish(bool isUpdate = false)
    {
        var page = new FinishPage(isUpdate) { LaunchNowDefault = _options.LaunchAfterInstall };
        page.CloseRequested += (_, launchNow) =>
        {
            if (launchNow)
            {
                TryLaunchApp();
            }
            Close();
        };
        PageHost.Content = page;
    }

    private void TryLaunchApp()
    {
        try
        {
            var exePath = Path.Combine(_installDir, "SteamToolkit.exe");
            if (File.Exists(exePath))
            {
                Process.Start(new ProcessStartInfo(exePath) { UseShellExecute = true, WorkingDirectory = _installDir });
            }
        }
        catch
        {
            // Best-effort - a failed post-install launch shouldn't block Setup from closing.
        }
    }

    // ===================== Uninstall flow =====================

    private void ShowUninstallConfirm()
    {
        var page = new UninstallConfirmPage();
        page.UninstallRequested += async (_, _) => await RunUninstallAsync();
        page.CancelRequested += (_, _) => Close();
        PageHost.Content = page;
    }

    private async Task RunUninstallAsync()
    {
        var page = new UninstallProgressPage();
        PageHost.Content = page;

        var progress = new Progress<string>(page.ReportStep);
        var installDir = ResolveOwnInstallDir();

        try
        {
            await _uninstallerService.UninstallAsync(installDir, progress);
            ShowUninstallDone();
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, $"Uninstall failed:\n\n{ex.Message}", "Steam Toolkit Uninstall", MessageBoxButton.OK, MessageBoxImage.Error);
            Close();
        }
    }

    private static string ResolveOwnInstallDir()
    {
        // The running uninstaller is expected to be the copy inside the install directory
        // (that's how the Start Menu shortcut / Add-Remove-Programs UninstallString invoke it).
        var selfPath = Environment.ProcessPath;
        if (!string.IsNullOrEmpty(selfPath))
        {
            var dir = Path.GetDirectoryName(selfPath);
            if (!string.IsNullOrEmpty(dir)) return dir;
        }

        return InstallerService.DefaultInstallDir;
    }

    private void ShowUninstallDone()
    {
        var page = new UninstallDonePage();
        page.CloseRequested += (_, _) => Close();
        PageHost.Content = page;
    }

    // ===================== Dark title bar =====================

    private void Window_SourceInitialized(object? sender, EventArgs e)
    {
        var hwnd = new WindowInteropHelper(this).Handle;
        int useImmersiveDarkMode = 1;
        if (DwmSetWindowAttribute(hwnd, 20, ref useImmersiveDarkMode, sizeof(int)) != 0)
            DwmSetWindowAttribute(hwnd, 19, ref useImmersiveDarkMode, sizeof(int));
    }
}
