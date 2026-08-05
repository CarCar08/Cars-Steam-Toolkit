using System.IO;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using SteamToolkit.Tests.Framework;

namespace SteamToolkit.Tests.Suites;

/// <summary>
/// Structural guards on the views, covering layout and rendering faults that a compiler cannot
/// see. Every test here corresponds to a defect that actually reached a build.
/// </summary>
[TestFixture(Name = "UI guards")]
public sealed class UiGuardTests
{
    private static readonly XNamespace Presentation = "http://schemas.microsoft.com/winfx/2006/xaml/presentation";
    private static readonly XNamespace X = "http://schemas.microsoft.com/winfx/2006/xaml";

    /// <summary>
    /// A ScrollViewer that allows horizontal scrolling hands its content infinite width. Any
    /// WrapPanel inside then lays out in a single row and never wraps, so cards run off the
    /// right-hand edge instead of flowing onto the next line.
    /// </summary>
    [Test]
    public static void Page_scrollviewers_disable_horizontal_scrolling()
    {
        var offenders = new List<string>();

        foreach (var file in ViewFiles())
        {
            foreach (var scrollViewer in XDocument.Load(file).Descendants(Presentation + "ScrollViewer"))
            {
                // Only page-level scrollers matter; a deliberately capped inner list is fine
                // as long as it also disables horizontal scrolling.
                var horizontal = scrollViewer.Attribute("HorizontalScrollBarVisibility")?.Value;

                if (!string.Equals(horizontal, "Disabled", StringComparison.Ordinal))
                {
                    offenders.Add($"{Path.GetFileName(file)} -> HorizontalScrollBarVisibility=\"{horizontal ?? "(unset)"}\"");
                }
            }
        }

        Assert.Empty(offenders,
            "these ScrollViewers give their content unbounded width, which stops WrapPanels wrapping");
    }

    /// <summary>
    /// A fixed DataGrid RowHeight clips its own text once Windows display scaling goes above
    /// 100%. MinRowHeight sets the same floor while still allowing rows to grow.
    /// </summary>
    [Test]
    public static void DataGrid_does_not_fix_row_height()
    {
        var listsFile = Path.Combine(RepoLocator.ThemesDirectory, "Controls.Lists.xaml");
        Assert.True(File.Exists(listsFile), "Controls.Lists.xaml should exist");

        var text = File.ReadAllText(listsFile);
        Assert.DoesNotContain(text, "Property=\"RowHeight\"",
            "use MinRowHeight so rows can grow with display scaling");
    }

    /// <summary>
    /// The setup wizard is a fixed-size window. Without a scroller, its options and the
    /// install-location field drop below the visible area at higher display scaling and become
    /// completely unreachable.
    /// </summary>
    [Test]
    public static void Setup_window_content_is_scrollable()
    {
        var setupWindow = Path.Combine(RepoLocator.Root, "SteamToolkit", "Setup", "SetupWindow.xaml");
        Assert.True(File.Exists(setupWindow), "SetupWindow.xaml should exist");

        var document = XDocument.Load(setupWindow);
        Assert.True(document.Descendants(Presentation + "ScrollViewer").Any(),
            "the setup wizard body must scroll, or its fields become unreachable when scaled");
    }

    /// <summary>The install location must be both editable and pickable without typing a path.</summary>
    [Test]
    public static void Setup_window_offers_a_folder_picker()
    {
        var setupWindow = Path.Combine(RepoLocator.Root, "SteamToolkit", "Setup", "SetupWindow.xaml");
        var text = File.ReadAllText(setupWindow);

        Assert.Contains(text, "InstallDirBox", "the install path field must exist");
        Assert.Contains(text, "Browse_Click", "there must be a way to browse for the install folder");
    }

    /// <summary>
    /// Views must not hardcode colours; every colour belongs to a palette so it changes with
    /// the theme. This is the view-level counterpart to the theme guards.
    /// </summary>
    [Test]
    public static void Views_contain_no_literal_colours()
    {
        var hexColour = new Regex("\"\\s*#[0-9A-Fa-f]{3,8}\\s*\"", RegexOptions.Compiled);
        var offenders = new List<string>();

        foreach (var file in RepoLocator.AppXamlFiles())
        {
            var text = File.ReadAllText(file);
            var match = hexColour.Match(text);

            if (match.Success) offenders.Add($"{Path.GetFileName(file)} -> {match.Value}");

            foreach (var named in new[] { "White", "Black", "Red", "Gray", "Grey" })
            {
                if (text.Contains($"=\"{named}\"", StringComparison.Ordinal))
                {
                    offenders.Add($"{Path.GetFileName(file)} -> named colour '{named}'");
                }
            }
        }

        Assert.Empty(offenders, "views must use palette tokens so colours follow the theme");
    }

    /// <summary>Every page view needs a DataTemplate in the shell, or it silently renders as its type name.</summary>
    [Test]
    public static void Every_page_view_has_a_datatemplate_in_the_shell()
    {
        var mainWindow = Path.Combine(RepoLocator.Root, "SteamToolkit", "MainWindow.xaml");
        var shell = File.ReadAllText(mainWindow);

        var missing = new List<string>();

        foreach (var file in ViewFiles())
        {
            var name = Path.GetFileNameWithoutExtension(file);
            if (!shell.Contains($"<views:{name}/>", StringComparison.Ordinal)
                && !shell.Contains($"<views:{name} ", StringComparison.Ordinal))
            {
                missing.Add(name);
            }
        }

        Assert.Empty(missing, "these views are never reachable from the shell");
    }

    /// <summary>Each view must declare the converters it references locally.</summary>
    [Test]
    public static void Views_declare_every_converter_they_use()
    {
        var reference = new Regex(@"\{StaticResource\s+(\w+)\}", RegexOptions.Compiled);
        var missing = new List<string>();

        foreach (var file in RepoLocator.AppXamlFiles())
        {
            var document = XDocument.Load(file);

            var declared = document.Descendants()
                .Select(e => e.Attribute(X + "Key")?.Value)
                .Where(k => k is not null)
                .ToHashSet(StringComparer.Ordinal)!;

            var themeKeys = ThemeKeys();
            var text = File.ReadAllText(file);

            foreach (Match match in reference.Matches(text))
            {
                var key = match.Groups[1].Value;

                // Converter keys are the ones a view has to declare itself; style keys come
                // from the shared theme dictionaries.
                if (!key.EndsWith("Converter", StringComparison.Ordinal)
                    && !key.Contains("Vis", StringComparison.Ordinal)
                    && !key.Contains("Brush", StringComparison.Ordinal)
                    && !key.Contains("Bytes", StringComparison.Ordinal)) continue;

                if (!declared.Contains(key) && !themeKeys.Contains(key))
                {
                    missing.Add($"{Path.GetFileName(file)} -> {key}");
                }
            }
        }

        Assert.Empty(missing, "these converter keys are used but never declared");
    }

    private static IReadOnlyList<string> ViewFiles()
    {
        var dir = Path.Combine(RepoLocator.Root, "SteamToolkit", "Views");
        if (!Directory.Exists(dir)) return Array.Empty<string>();

        var excluded = RepoLocator.AppXamlFiles()
            .Select(Path.GetFileName)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        // Only views that are actually compiled into the app.
        return Directory.GetFiles(dir, "*.xaml")
            .Where(f => excluded.Contains(Path.GetFileName(f)))
            .OrderBy(f => f, StringComparer.Ordinal)
            .ToList();
    }

    private static HashSet<string> ThemeKeys()
    {
        var all = new HashSet<string>(StringComparer.Ordinal);

        foreach (var file in RepoLocator.ThemeFiles())
        {
            foreach (var key in XDocument.Load(file).Descendants().Select(e => e.Attribute(X + "Key")?.Value))
            {
                if (key is not null) all.Add(key);
            }
        }

        return all;
    }
}
