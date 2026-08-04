using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using SteamToolkitInstaller.Services;

namespace SteamToolkitInstaller.Views;

public partial class WelcomePage : UserControl
{
    public event EventHandler<string>? InstallRequested;
    public event EventHandler? UpdateRequested;
    public event EventHandler? UninstallInsteadRequested;
    public event EventHandler? CancelRequested;

    private readonly bool _isUpdateMode;

    public WelcomePage() : this(null)
    {
    }

    public WelcomePage(InstallStateDetector? existingInstall)
    {
        InitializeComponent();
        InstallDirBox.Text = InstallerService.DefaultInstallDir;

        if (existingInstall is { IsAlreadyInstalled: true })
        {
            _isUpdateMode = true;

            var installedVersion = string.IsNullOrWhiteSpace(existingInstall.InstalledVersion) ? "an earlier version" : $"v{existingInstall.InstalledVersion}";
            DescriptionText.Text = $"Steam Toolkit {installedVersion} is already installed. Update to v{InstallerService.GetOwnVersion()}?";

            InstallButton.Content = "Update";
            AdvancedExpander.Visibility = Visibility.Collapsed;
            UninstallInsteadLink.Visibility = Visibility.Visible;
        }
    }

    private void Install_Click(object sender, RoutedEventArgs e)
    {
        if (_isUpdateMode)
        {
            UpdateRequested?.Invoke(this, EventArgs.Empty);
            return;
        }

        var dir = string.IsNullOrWhiteSpace(InstallDirBox.Text) ? InstallerService.DefaultInstallDir : InstallDirBox.Text.Trim();
        InstallRequested?.Invoke(this, dir);
    }

    private void Cancel_Click(object sender, RoutedEventArgs e)
    {
        CancelRequested?.Invoke(this, EventArgs.Empty);
    }

    private void UninstallInstead_Click(object sender, MouseButtonEventArgs e)
    {
        UninstallInsteadRequested?.Invoke(this, EventArgs.Empty);
    }
}
