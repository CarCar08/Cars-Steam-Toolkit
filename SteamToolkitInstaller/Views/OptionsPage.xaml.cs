using System.Windows;
using System.Windows.Controls;

namespace SteamToolkitInstaller.Views;

public sealed record InstallOptions(bool CreateStartMenuShortcut, bool CreateDesktopShortcut, bool LaunchAfterInstall);

public partial class OptionsPage : UserControl
{
    public event EventHandler<InstallOptions>? ContinueRequested;
    public event EventHandler? BackRequested;

    public OptionsPage()
    {
        InitializeComponent();
    }

    private void Continue_Click(object sender, RoutedEventArgs e)
    {
        var options = new InstallOptions(
            StartMenuCheckBox.IsChecked == true,
            DesktopCheckBox.IsChecked == true,
            LaunchAfterCheckBox.IsChecked == true);

        ContinueRequested?.Invoke(this, options);
    }

    private void Back_Click(object sender, RoutedEventArgs e)
    {
        BackRequested?.Invoke(this, EventArgs.Empty);
    }
}
