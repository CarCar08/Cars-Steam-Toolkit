using System.Windows;
using System.Windows.Controls;

namespace SteamToolkitInstaller.Views;

public partial class UninstallConfirmPage : UserControl
{
    public event EventHandler? UninstallRequested;
    public event EventHandler? CancelRequested;

    public UninstallConfirmPage()
    {
        InitializeComponent();
    }

    private void Uninstall_Click(object sender, RoutedEventArgs e)
    {
        UninstallRequested?.Invoke(this, EventArgs.Empty);
    }

    private void Cancel_Click(object sender, RoutedEventArgs e)
    {
        CancelRequested?.Invoke(this, EventArgs.Empty);
    }
}
