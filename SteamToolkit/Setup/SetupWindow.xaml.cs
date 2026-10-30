using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using SteamToolkit.Shared.Diagnostics;

namespace SteamToolkit.Setup;

/// <summary>
/// The setup and uninstall wizard. One window, panels swapped in place - a wizard this short
/// does not need a navigation framework, and it keeps the whole flow readable in one file.
/// </summary>
public partial class SetupWindow : Window
{
    private readonly SetupService _setup = new();
    private readonly bool _uninstallMode;

    private InstallState _state;
    private bool _finished;

    public SetupWindow(bool uninstallMode)
    {
        _uninstallMode = uninstallMode;

        InitializeComponent();

        _state = _setup.Detect();

        if (_uninstallMode) ShowUninstallConfirm();
        else ShowWelcome();
    }

    private void ShowWelcome()
    {
        var version = FileVersionInfo.GetVersionInfo(Environment.ProcessPath ?? string.Empty).ProductVersion ?? "2.0.0";
        var plus = version.IndexOf('+');
        if (plus > 0) version = version[..plus];

        VersionText.Text = $"Version {version}";
        InstallDirBox.Text = _state.V2Location ?? SetupService.DefaultInstallDir;

        if (_state.V2Installed)
        {
            WelcomeMessage.Text =
                $"Version {_state.V2Version} is already installed. Setup will update it in place. Your settings and backups are kept.";
            PrimaryButton.Content = "Update";

            // An update must go back to where the app already lives. Letting the path be edited
            // here would install a second copy and leave the original behind, still registered.
            InstallDirBox.IsReadOnly = true;
            InstallDirBox.IsEnabled = false;
            BrowseButton.IsEnabled = false;
            BrowseButton.ToolTip = "The location cannot change during an update.";
        }
        else if (_state.V1Installed)
        {
            WelcomeMessage.Text =
                "Setup will install Car's Steam Toolkit for your account only.";

            UpgradeNotice.Visibility = Visibility.Visible;
            UpgradeNoticeText.Text =
                $"Steam Toolkit v{_state.V1Version ?? "1"} was found. Setup will carry your settings and Steam configuration backups across, then remove the old version so you are left with a single entry in Apps & features.";

            PrimaryButton.Content = "Upgrade";
        }
        else
        {
            WelcomeMessage.Text =
                "A toolkit for managing Steam: restart it cleanly, reclaim disk space, browse your library, back up your configuration and switch accounts.";
            PrimaryButton.Content = "Install";
        }
    }

    private void ShowUninstallConfirm()
    {
        WelcomePanel.Visibility = Visibility.Collapsed;
        UninstallPanel.Visibility = Visibility.Visible;

        PrimaryButton.Content = "Uninstall";
        PrimaryButton.Style = (Style)FindResource("DangerButtonStyle");
    }

    private async void Primary_Click(object sender, RoutedEventArgs e)
    {
        if (_finished)
        {
            LaunchIfRequested();
            Close();
            return;
        }

        var keepSettings = KeepSettingsCheck.IsChecked == true;
        var installDir = InstallDirBox.Text?.Trim();

        if (!_uninstallMode && string.IsNullOrWhiteSpace(installDir))
        {
            MessageBox.Show(this, "Choose where to install.", "Setup", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        ShowProgress(_uninstallMode ? "Removing..." : "Installing...");

        var progress = new Progress<string>(step => ProgressStep.Text = step);

        var result = _uninstallMode
            ? await _setup.UninstallAsync(keepSettings, progress).ConfigureAwait(true)
            : await _setup.InstallAsync(installDir!, ReadOptions(), progress).ConfigureAwait(true);

        ShowFinish(result);
    }

    private SetupOptions ReadOptions() => new(
        StartMenuCheck.IsChecked == true,
        DesktopCheck.IsChecked == true,
        LaunchCheck.IsChecked == true);

    private void ShowProgress(string title)
    {
        WelcomePanel.Visibility = Visibility.Collapsed;
        UninstallPanel.Visibility = Visibility.Collapsed;
        ProgressPanel.Visibility = Visibility.Visible;

        ProgressTitle.Text = title;
        PrimaryButton.IsEnabled = false;
        CancelButton.IsEnabled = false;
    }

    private void ShowFinish(OpResult result)
    {
        _finished = true;

        ProgressPanel.Visibility = Visibility.Collapsed;
        FinishPanel.Visibility = Visibility.Visible;

        if (result.Ok)
        {
            FinishTitle.Text = _uninstallMode ? "Removed" : "All set";
            FinishGlyph.Text = (string)FindResource("IconSuccess");
            FinishGlyph.Foreground = (System.Windows.Media.Brush)FindResource("SuccessBrush");
        }
        else
        {
            FinishTitle.Text = "Something went wrong";
            FinishGlyph.Text = (string)FindResource("IconError");
            FinishGlyph.Foreground = (System.Windows.Media.Brush)FindResource("DangerBrush");
        }

        FinishMessage.Text = result.Message;

        CancelButton.Visibility = Visibility.Collapsed;
        PrimaryButton.IsEnabled = true;
        PrimaryButton.Content = "Close";
        PrimaryButton.Style = (Style)FindResource("PrimaryButtonStyle");
    }

    private void LaunchIfRequested()
    {
        if (_uninstallMode || LaunchCheck.IsChecked != true) return;

        try
        {
            var exe = Path.Combine(SetupService.NormalizeInstallDir(InstallDirBox.Text.Trim()), SetupService.ExeName);
            if (File.Exists(exe))
            {
                Process.Start(new ProcessStartInfo(exe) { UseShellExecute = true });
            }
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException or IOException)
        {
            // The install succeeded; failing to auto-launch is not worth an error dialog.
        }
    }

    /// <summary>
    /// Picks an install folder. Uses the Win32 folder browser via <see cref="OpenFolderDialog"/>
    /// so the field is reachable without typing a path by hand.
    /// </summary>
    private void Browse_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new Microsoft.Win32.OpenFolderDialog
        {
            Title = "Choose where to install Car's Steam Toolkit",
            Multiselect = false
        };

        var current = InstallDirBox.Text?.Trim();
        if (!string.IsNullOrEmpty(current))
        {
            var parent = Path.GetDirectoryName(current);
            if (!string.IsNullOrEmpty(parent) && Directory.Exists(parent)) dialog.InitialDirectory = parent;
        }

        if (dialog.ShowDialog(this) == true)
        {
            // Append the product name unless the user already picked a folder of that name, so
            // the app never scatters itself loose into something like C:\Program Files.
            var chosen = dialog.FolderName;
            InstallDirBox.Text = string.Equals(Path.GetFileName(chosen), SetupService.DisplayName, StringComparison.OrdinalIgnoreCase)
                ? chosen
                : Path.Combine(chosen, SetupService.DisplayName);
        }
    }

    private void Close_Click(object sender, RoutedEventArgs e) => Close();

    private void Minimize_Click(object sender, RoutedEventArgs e) => WindowState = WindowState.Minimized;

    private void Window_SourceInitialized(object? sender, EventArgs e)
    {
        var handle = new WindowInteropHelper(this).Handle;
        if (handle == IntPtr.Zero) return;

        var useDark = 1;
        if (DwmSetWindowAttribute(handle, 20, ref useDark, sizeof(int)) != 0)
        {
            _ = DwmSetWindowAttribute(handle, 19, ref useDark, sizeof(int));
        }

        // Windows 11 rounded corners. WindowChrome.CornerRadius does NOT produce these - it only
        // clips the client area, which looks wrong under custom chrome. Rounding is a DWM
        // attribute. Silently ignored on Windows 10, which is the desired fallback.
        var round = DWMWCP_ROUND;
        _ = DwmSetWindowAttribute(handle, DWMWA_WINDOW_CORNER_PREFERENCE, ref round, sizeof(int));
    }

    private const int DWMWA_WINDOW_CORNER_PREFERENCE = 33;
    private const int DWMWCP_ROUND = 2;

    [DllImport("dwmapi.dll", PreserveSig = true)]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);
}
