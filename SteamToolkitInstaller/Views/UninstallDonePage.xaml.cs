using System.Windows;
using System.Windows.Controls;

namespace SteamToolkitInstaller.Views;

public partial class UninstallDonePage : UserControl
{
    public event EventHandler? CloseRequested;

    public UninstallDonePage()
    {
        InitializeComponent();
    }

    private void Close_Click(object sender, RoutedEventArgs e)
    {
        CloseRequested?.Invoke(this, EventArgs.Empty);
    }
}
