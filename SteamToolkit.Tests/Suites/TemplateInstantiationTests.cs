using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using SteamToolkit.Tests.Framework;

namespace SteamToolkit.Tests.Suites;

/// <summary>
/// Builds every templated control against the real theme dictionaries, catching faults that
/// only appear when WPF applies a template rather than when XAML is read as text.
///
/// <para><b>Known limit, measured rather than assumed.</b> These tests were written in response
/// to a shipped crash - "Initialization of 'System.Windows.Controls.ProgressBar' threw an
/// exception", caused by a Binding inside a Storyboard. Reinstating that exact fault was tried,
/// and <em>these tests still passed</em>: loading a ResourceDictionary from a pack URI at test
/// time does not seal and freeze templates the way the compiled BAML in a running app does.</para>
///
/// <para>The test that does catch it is
/// <c>DesignSystemGuardTests.Storyboards_contain_no_bindings</c>, which was verified to fail on
/// the reinstated fault. Treat this fixture as coverage for template construction generally, not
/// as protection against freezable violations.</para>
///
/// <para>The suite runs STA (see Program.Main), which is what makes any of this possible.</para>
/// </summary>
[TestFixture(Name = "Template instantiation")]
public sealed class TemplateInstantiationTests
{
    /// <summary>Loads the full theme stack once, exactly as App.xaml merges it.</summary>
    private static Application EnsureApplication()
    {
        if (Application.Current is not null) return Application.Current;

        var app = new Application();

        string[] dictionaries =
        [
            "Themes/Palette.Dark.xaml",
            "Themes/Tokens.xaml",
            "Themes/Icons.xaml",
            "Themes/Typography.xaml",
            "Themes/Controls.Buttons.xaml",
            "Themes/Controls.Inputs.xaml",
            "Themes/Controls.Cards.xaml",
            "Themes/Controls.Lists.xaml",
            "Themes/Controls.Chrome.xaml"
        ];

        foreach (var relative in dictionaries)
        {
            app.Resources.MergedDictionaries.Add(new ResourceDictionary
            {
                Source = new Uri($"pack://application:,,,/SteamToolkit.Shared;component/{relative}", UriKind.Absolute)
            });
        }

        return app;
    }

    /// <summary>Forces WPF to seal the template and build the visual tree.</summary>
    private static void Realise(FrameworkElement element)
    {
        // Fully qualified: the WinForms global using makes Size ambiguous in this project.
        element.Measure(new System.Windows.Size(400, 200));
        element.Arrange(new Rect(0, 0, 400, 200));
        element.UpdateLayout();
    }

    /// <summary>
    /// The direct regression test for the crash the setup wizard shipped with. An indeterminate
    /// ProgressBar is exactly the case that threw.
    /// </summary>
    [Test]
    public static void Indeterminate_progress_bar_can_be_created()
    {
        EnsureApplication();

        Assert.DoesNotThrow(() =>
        {
            var bar = new ProgressBar { IsIndeterminate = true, Width = 300, Height = 6 };
            Realise(bar);
        }, "an indeterminate ProgressBar must survive template sealing");
    }

    [Test]
    public static void Determinate_progress_bar_can_be_created()
    {
        EnsureApplication();

        Assert.DoesNotThrow(() =>
        {
            var bar = new ProgressBar { Minimum = 0, Maximum = 5, Value = 3, Width = 300, Height = 6 };
            Realise(bar);
        });
    }

    /// <summary>Every button skin, since they all share one animated template.</summary>
    [Test]
    public static void Every_button_style_can_be_created()
    {
        var app = EnsureApplication();

        string[] styles =
        [
            "ButtonBaseStyle", "PrimaryButtonStyle", "HeroButtonStyle", "GoButtonStyle",
            "SecondaryButtonStyle", "DangerButtonStyle", "WarningButtonStyle",
            "GhostButtonStyle", "IconButtonStyle", "LinkButtonStyle"
        ];

        foreach (var key in styles)
        {
            var style = app.TryFindResource(key) as Style;
            Assert.NotNull(style, $"{key} is missing from the theme");

            Assert.DoesNotThrow(() =>
            {
                var button = new Button { Style = style, Content = "Test" };
                Realise(button);
            }, $"{key} threw while building its template");
        }
    }

    [Test]
    public static void Every_input_style_can_be_created()
    {
        var app = EnsureApplication();

        Assert.DoesNotThrow(() =>
        {
            Realise(new TextBox { Style = app.TryFindResource("TextBoxStyle") as Style, Text = "x" });
            Realise(new TextBox { Style = app.TryFindResource("SearchBoxStyle") as Style });
            Realise(new CheckBox { Style = app.TryFindResource("CheckBoxStyle") as Style, Content = "x", IsChecked = true });
            Realise(new CheckBox { Style = app.TryFindResource("ToggleSwitchStyle") as Style, IsChecked = true });
            Realise(new RadioButton { Style = app.TryFindResource("RadioButtonStyle") as Style, Content = "x", IsChecked = true });
            Realise(new RadioButton { Style = app.TryFindResource("SegmentedRadioStyle") as Style, Content = "x", IsChecked = true });
        });
    }

    [Test]
    public static void Nav_item_and_chrome_styles_can_be_created()
    {
        var app = EnsureApplication();

        Assert.DoesNotThrow(() =>
        {
            Realise(new RadioButton { Style = app.TryFindResource("NavItemStyle") as Style, Content = "Dashboard", IsChecked = true });
            Realise(new Button { Style = app.TryFindResource("CaptionButtonStyle") as Style, Content = "_" });
            Realise(new Button { Style = app.TryFindResource("CaptionCloseButtonStyle") as Style, Content = "x" });
            Realise(new GridSplitter { Style = app.TryFindResource("HorizontalGridSplitterStyle") as Style, Height = 6 });
        });
    }

    [Test]
    public static void List_and_card_styles_can_be_created()
    {
        var app = EnsureApplication();

        Assert.DoesNotThrow(() =>
        {
            Realise(new ListBox { Style = app.TryFindResource("ListBoxStyle") as Style });
            Realise(new ComboBox { Style = app.TryFindResource("ComboBoxStyle") as Style });
            Realise(new DataGrid { Style = app.TryFindResource("DataGridStyle") as Style });

            foreach (var key in new[] { "CardStyle", "GridCardStyle", "HeroCardStyle", "StatTileStyle",
                                        "ChipStyle", "ChipSuccessStyle", "ChipWarningStyle",
                                        "ChipDangerStyle", "ChipAccentStyle" })
            {
                var style = app.TryFindResource(key) as Style;
                Assert.NotNull(style, $"{key} is missing");
                Realise(new Border { Style = style });
            }
        });
    }

    /// <summary>
    /// The light palette must build every template too - it is swapped in at runtime, so a fault
    /// there would only ever appear for users who prefer light mode.
    /// </summary>
    [Test]
    public static void Templates_build_against_the_light_palette()
    {
        var app = EnsureApplication();

        var original = app.Resources.MergedDictionaries[0];
        app.Resources.MergedDictionaries[0] = new ResourceDictionary
        {
            Source = new Uri("pack://application:,,,/SteamToolkit.Shared;component/Themes/Palette.Light.xaml", UriKind.Absolute)
        };

        try
        {
            Assert.DoesNotThrow(() =>
            {
                Realise(new ProgressBar { IsIndeterminate = true, Width = 300 });
                Realise(new Button { Style = app.TryFindResource("PrimaryButtonStyle") as Style, Content = "Test" });
                Realise(new CheckBox { Style = app.TryFindResource("ToggleSwitchStyle") as Style, IsChecked = true });
            });
        }
        finally
        {
            app.Resources.MergedDictionaries[0] = original;
        }
    }
}
