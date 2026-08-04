using System.Windows;
using System.Windows.Controls;
using SteamToolkitInstaller.Services;

namespace SteamToolkitInstaller.Views;

public partial class FinishPage : UserControl
{
    public event EventHandler<bool>? CloseRequested;

    public FinishPage(bool isUpdate = false)
    {
        InitializeComponent();

        if (isUpdate)
        {
            TitleText.Text = "Update Complete";
            DescriptionText.Text = $"Steam Toolkit has been updated to v{InstallerService.GetOwnVersion()}!";
        }
    }

    public bool LaunchNowDefault
    {
        set => LaunchNowCheckBox.IsChecked = value;
    }

    private void Close_Click(object sender, RoutedEventArgs e)
    {
        CloseRequested?.Invoke(this, LaunchNowCheckBox.IsChecked == true);
    }
}
