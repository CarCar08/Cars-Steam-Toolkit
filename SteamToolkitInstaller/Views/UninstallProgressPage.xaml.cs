using System.Windows.Controls;

namespace SteamToolkitInstaller.Views;

public partial class UninstallProgressPage : UserControl
{
    private int _stepCount;

    public UninstallProgressPage()
    {
        InitializeComponent();
    }

    public void ReportStep(string stepText)
    {
        StepText.Text = stepText;
        _stepCount = Math.Min(_stepCount + 1, (int)ProgressBarControl.Maximum);
        ProgressBarControl.Value = _stepCount;
    }
}
