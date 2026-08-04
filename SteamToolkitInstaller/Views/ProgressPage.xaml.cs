using System.Windows.Controls;

namespace SteamToolkitInstaller.Views;

public partial class ProgressPage : UserControl
{
    private int _stepCount;

    public ProgressPage()
    {
        InitializeComponent();
    }

    public void SetTitle(string title) => TitleText.Text = title;

    public void ReportStep(string stepText)
    {
        StepText.Text = stepText;
        _stepCount = Math.Min(_stepCount + 1, (int)ProgressBarControl.Maximum);
        ProgressBarControl.Value = _stepCount;
    }
}
