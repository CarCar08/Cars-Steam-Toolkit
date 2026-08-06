using System.IO;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using SteamToolkit.Tests.Framework;

namespace SteamToolkit.Tests.Suites;

/// <summary>
/// Structural guards on the design system. Each one corresponds to a defect that actually
/// reached a build, and is written so the same class of mistake fails at test time rather than
/// being noticed in a screenshot weeks later.
/// </summary>
[TestFixture(Name = "Design system guards")]
public sealed class DesignSystemGuardTests
{
    private static readonly XNamespace X = "http://schemas.microsoft.com/winfx/2006/xaml";

    // ==================================================================
    // Typography
    // ==================================================================

    /// <summary>
    /// V2.0 drifted to fourteen distinct sizes because every view hardcoded its own. All sizes
    /// now come from FontSize* tokens.
    /// </summary>
    [Test]
    public static void No_live_xaml_declares_a_literal_font_size()
    {
        var literal = new Regex(@"FontSize\s*=\s*""[0-9]", RegexOptions.Compiled);
        var offenders = new List<string>();

        foreach (var file in RepoLocator.AppXamlFiles().Concat(RepoLocator.ThemeFiles()))
        {
            foreach (var line in File.ReadLines(file).Select((text, i) => (text, number: i + 1)))
            {
                if (literal.IsMatch(line.text))
                {
                    offenders.Add($"{Path.GetFileName(file)}:{line.number}");
                }
            }
        }

        Assert.Empty(offenders, "font sizes must come from a FontSize* token, not a literal");
    }

    /// <summary>
    /// Half-point sizes never land on a whole device pixel at 100% scaling, which is what made
    /// text look soft.
    /// </summary>
    [Test]
    public static void The_type_scale_contains_no_fractional_sizes()
    {
        foreach (var (key, value) in TokenValues("FontSize"))
        {
            Assert.True(double.TryParse(value, out var size), $"{key} is not a number");
            Assert.Equal(Math.Floor(size), size, $"{key} = {value} is fractional");
        }
    }

    // ==================================================================
    // Focus
    // ==================================================================

    /// <summary>
    /// The single highest-value guard here. V2.0 set BorderFocusColor to the exact same value as
    /// AccentColor in both palettes, so on an accent-filled button the focus ring was drawn in
    /// the button's own background - focus was invisible across the entire app.
    /// </summary>
    [Test]
    public static void Focus_colour_differs_from_the_accent_colour()
    {
        foreach (var palette in new[] { "Palette.Dark.xaml", "Palette.Light.xaml" })
        {
            var colours = ColourValues(palette);

            Assert.True(colours.ContainsKey("BorderFocusColor"), $"{palette} has no BorderFocusColor");
            Assert.True(colours.ContainsKey("AccentColor"), $"{palette} has no AccentColor");

            Assert.NotEqual(colours["AccentColor"], colours["BorderFocusColor"],
                $"{palette}: the focus ring is invisible on any accent-filled control");

            Assert.NotEqual(colours["SurfaceRaisedColor"], colours["BorderFocusColor"],
                $"{palette}: the focus ring is invisible on a card");
        }
    }

    /// <summary>
    /// Changing BorderThickness on focus shifts the content by a pixel every time you tab.
    /// The focus visual must be a separate ring instead.
    /// </summary>
    [Test]
    public static void Focus_triggers_do_not_change_border_thickness()
    {
        var offenders = new List<string>();

        foreach (var file in RepoLocator.ThemeFiles())
        {
            foreach (var trigger in XDocument.Load(file).Descendants()
                         .Where(e => e.Name.LocalName == "Trigger"
                                  && e.Attribute("Property")?.Value == "IsKeyboardFocused"))
            {
                foreach (var setter in trigger.Descendants().Where(e => e.Name.LocalName == "Setter"))
                {
                    if (setter.Attribute("Property")?.Value == "BorderThickness")
                    {
                        offenders.Add(Path.GetFileName(file));
                    }
                }
            }
        }

        Assert.Empty(offenders, "focus must not change BorderThickness - it jolts the content 1px");
    }

    // ==================================================================
    // Animation
    // ==================================================================

    /// <summary>
    /// Palette brushes are frozen. Animating a frozen Freezable throws at runtime, so motion must
    /// always target Opacity or a Transform - never a brush or colour.
    /// </summary>
    [Test]
    public static void Storyboards_never_animate_a_brush_property()
    {
        var forbidden = new[] { "Background", "Foreground", "BorderBrush", "Fill", "Stroke", "Color" };
        var offenders = new List<string>();

        foreach (var file in RepoLocator.ThemeFiles())
        {
            foreach (var animation in XDocument.Load(file).Descendants()
                         .Where(e => e.Name.LocalName.EndsWith("Animation", StringComparison.Ordinal)))
            {
                var target = animation.Attribute(Storyboard("TargetProperty"))?.Value
                             ?? animation.Attribute("Storyboard.TargetProperty")?.Value;

                if (target is null) continue;

                foreach (var property in forbidden)
                {
                    if (target.Contains(property, StringComparison.Ordinal))
                    {
                        offenders.Add($"{Path.GetFileName(file)} -> {target}");
                    }
                }
            }
        }

        Assert.Empty(offenders,
            "frozen palette brushes cannot be animated; animate an overlay's Opacity instead");
    }

    /// <summary>
    /// A Binding anywhere inside a Storyboard makes the timeline non-freezable. WPF freezes
    /// storyboards when it seals a ControlTemplate, so the control then throws on construction -
    /// "Initialization of 'System.Windows.Controls.ProgressBar' threw an exception". Values
    /// inside an animation must be literals.
    /// </summary>
    [Test]
    public static void Storyboards_contain_no_bindings()
    {
        var offenders = new List<string>();

        foreach (var file in RepoLocator.ThemeFiles())
        {
            foreach (var storyboard in XDocument.Load(file).Descendants()
                         .Where(e => e.Name.LocalName == "Storyboard"))
            {
                foreach (var element in storyboard.DescendantsAndSelf())
                {
                    foreach (var attribute in element.Attributes())
                    {
                        if (attribute.Value.Contains("{Binding", StringComparison.Ordinal)
                            || attribute.Value.Contains("{TemplateBinding", StringComparison.Ordinal))
                        {
                            offenders.Add($"{Path.GetFileName(file)}: {element.Name.LocalName}.{attribute.Name.LocalName} = {attribute.Value}");
                        }
                    }
                }
            }
        }

        Assert.Empty(offenders,
            "a binding inside a storyboard makes it non-freezable, so the templated control throws on construction");
    }

    /// <summary>
    /// An unnamed Transform inside a ControlTemplate is frozen along with the template and
    /// throws the moment an animation targets it.
    /// </summary>
    [Test]
    public static void Transforms_inside_templates_are_named()
    {
        var offenders = new List<string>();

        foreach (var file in RepoLocator.ThemeFiles())
        {
            foreach (var template in XDocument.Load(file).Descendants()
                         .Where(e => e.Name.LocalName == "ControlTemplate"))
            {
                foreach (var transform in template.Descendants()
                             .Where(e => e.Name.LocalName is "ScaleTransform" or "TranslateTransform" or "RotateTransform"))
                {
                    if (transform.Attribute(X + "Name") is null)
                    {
                        offenders.Add($"{Path.GetFileName(file)} -> {transform.Name.LocalName}");
                    }
                }
            }
        }

        Assert.Empty(offenders, "an unnamed transform in a template cannot be animated");
    }

    /// <summary>The direct regression test for the setup wizard's static, permanently-full bar.</summary>
    [Test]
    public static void Progress_bar_has_a_working_indeterminate_state()
    {
        var chrome = Path.Combine(RepoLocator.ThemesDirectory, "Controls.Chrome.xaml");
        var text = File.ReadAllText(chrome);

        Assert.Contains(text, "IsIndeterminate", "the progress bar needs an indeterminate trigger");
        Assert.Contains(text, "RepeatBehavior=\"Forever\"", "the indeterminate state must actually animate");
        Assert.Contains(text, "StopStoryboard", "a looping storyboard must be stopped when the state exits");
    }

    // ==================================================================
    // Trigger contention
    // ==================================================================

    /// <summary>
    /// The specific contention that bites: a SELECTION state and a TRANSIENT state both painting
    /// the same background. The later trigger silently wins, so V2.0's selected nav item lost its
    /// fill the moment it was clicked (focus overrode checked), and hovering the selected sort
    /// button made it look unselected (hover overrode checked).
    ///
    /// <para>Deliberately narrow. Hover-then-press writing one property is a normal escalation,
    /// and two values of the SAME property (SortDirection ascending vs descending) are mutually
    /// exclusive and can never both apply - flagging either would be noise that gets the test
    /// suppressed rather than obeyed.</para>
    /// </summary>
    [Test]
    public static void Selection_and_transient_states_do_not_share_a_background()
    {
        var transient = new[] { "IsMouseOver", "IsKeyboardFocused", "IsKeyboardFocusWithin", "IsFocused" };
        var offenders = new List<string>();

        foreach (var file in RepoLocator.ThemeFiles())
        {
            foreach (var triggers in XDocument.Load(file).Descendants()
                         .Where(e => e.Name.LocalName == "ControlTemplate.Triggers"))
            {
                var selectionTargets = new HashSet<string>(StringComparer.Ordinal);
                var transientTargets = new Dictionary<string, string>(StringComparer.Ordinal);

                foreach (var trigger in triggers.Elements().Where(e => e.Name.LocalName == "Trigger"))
                {
                    var property = trigger.Attribute("Property")?.Value;
                    if (property is null) continue;

                    var isSelection = property == "IsChecked";
                    var isTransient = transient.Contains(property, StringComparer.Ordinal);
                    if (!isSelection && !isTransient) continue;

                    foreach (var setter in trigger.Elements().Where(e => e.Name.LocalName == "Setter"))
                    {
                        if (setter.Attribute("Property")?.Value != "Background") continue;

                        var target = setter.Attribute("TargetName")?.Value ?? "(self)";

                        if (isSelection) selectionTargets.Add(target);
                        else transientTargets[target] = property;
                    }
                }

                foreach (var target in selectionTargets.Where(transientTargets.ContainsKey))
                {
                    offenders.Add($"{Path.GetFileName(file)}: '{target}' background written by both IsChecked and {transientTargets[target]}");
                }
            }
        }

        Assert.Empty(offenders,
            "selection and hover/focus must paint separate layers, or one silently erases the other");
    }

    // ==================================================================
    // Icons
    // ==================================================================

    /// <summary>
    /// V2.0 had three colliding codepoints, so the Steam Control nav entry showed the same glyph
    /// as the Start Steam action.
    /// </summary>
    [Test]
    public static void Icon_codepoints_are_unique()
    {
        var icons = Path.Combine(RepoLocator.ThemesDirectory, "Icons.xaml");
        var pattern = new Regex(@"x:Key=""(\w+)"">(&#x[0-9A-Fa-f]+;)<", RegexOptions.Compiled);

        var byCode = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);

        foreach (Match match in pattern.Matches(File.ReadAllText(icons)))
        {
            var code = match.Groups[2].Value;
            if (!byCode.TryGetValue(code, out var keys)) byCode[code] = keys = new List<string>();
            keys.Add(match.Groups[1].Value);
        }

        var duplicates = byCode.Where(kv => kv.Value.Count > 1)
            .Select(kv => $"{kv.Key} shared by {string.Join(", ", kv.Value)}")
            .ToList();

        Assert.Empty(duplicates, "two icons sharing a codepoint render identically");
    }

    // ==================================================================
    // Cards
    // ==================================================================

    /// <summary>
    /// CardStyle carries no right margin and GridCardStyle does. Using the grid variant for a
    /// stacked card (or vice versa) is what left card right edges 12px apart on four pages.
    /// </summary>
    [Test]
    public static void Grid_cards_and_stacked_cards_use_the_right_style()
    {
        var offenders = new List<string>();

        foreach (var file in RepoLocator.AppXamlFiles())
        {
            foreach (var wrapPanel in XDocument.Load(file).Descendants().Where(e => e.Name.LocalName == "WrapPanel"))
            {
                foreach (var child in wrapPanel.Elements().Where(e => e.Name.LocalName == "Border"))
                {
                    var style = child.Attribute("Style")?.Value ?? string.Empty;

                    if (style.Contains("CardStyle", StringComparison.Ordinal)
                        && !style.Contains("GridCardStyle", StringComparison.Ordinal)
                        && !style.Contains("StatTileStyle", StringComparison.Ordinal))
                    {
                        offenders.Add($"{Path.GetFileName(file)}: CardStyle directly inside a WrapPanel");
                    }
                }
            }
        }

        Assert.Empty(offenders, "cards in a WrapPanel need GridCardStyle for the column gutter");
    }

    // ==================================================================
    // Chips
    // ==================================================================

    /// <summary>
    /// The chip must not use a pill radius: it clamps to half the height and turns a short label
    /// into an ellipse - the "weird low-res oval".
    /// </summary>
    [Test]
    public static void Chip_is_a_rounded_rectangle_not_a_pill()
    {
        var cards = Path.Combine(RepoLocator.ThemesDirectory, "Controls.Cards.xaml");
        var document = XDocument.Load(cards);

        var chip = document.Descendants()
            .First(e => e.Name.LocalName == "Style" && e.Attribute(X + "Key")?.Value == "ChipStyle");

        var radius = chip.Elements()
            .First(e => e.Attribute("Property")?.Value == "CornerRadius")
            .Attribute("Value")!.Value;

        Assert.DoesNotContain(radius, "Pill", "a pill radius makes a short chip read as an ellipse");
    }

    // ==================================================================
    // Setup window
    // ==================================================================

    [Test]
    public static void Setup_window_can_actually_be_resized()
    {
        var setup = Path.Combine(RepoLocator.Root, "SteamToolkit", "Setup", "SetupWindow.xaml");
        var text = File.ReadAllText(setup);

        if (text.Contains("ResizeMode=\"CanResize\"", StringComparison.Ordinal))
        {
            Assert.DoesNotContain(text, "ResizeBorderThickness=\"0\"",
                "CanResize with a zero resize border means no edge can actually be dragged");
        }
    }

    [Test]
    public static void Setup_window_honours_enter_and_escape()
    {
        var setup = Path.Combine(RepoLocator.Root, "SteamToolkit", "Setup", "SetupWindow.xaml");
        var text = File.ReadAllText(setup);

        Assert.Contains(text, "IsDefault=\"True\"", "Enter should trigger the primary action");
        Assert.Contains(text, "IsCancel=\"True\"", "Escape should cancel");
    }

    // ==================================================================
    // Helpers
    // ==================================================================

    private static XName Storyboard(string name) =>
        XName.Get(name, "http://schemas.microsoft.com/winfx/2006/xaml/presentation");

    private static IEnumerable<(string Key, string Value)> TokenValues(string prefix)
    {
        var tokens = Path.Combine(RepoLocator.ThemesDirectory, "Tokens.xaml");

        foreach (var element in XDocument.Load(tokens).Root!.Elements())
        {
            var key = element.Attribute(X + "Key")?.Value;
            if (key is not null && key.StartsWith(prefix, StringComparison.Ordinal))
            {
                yield return (key, element.Value.Trim());
            }
        }
    }

    private static Dictionary<string, string> ColourValues(string paletteFile)
    {
        var path = Path.Combine(RepoLocator.ThemesDirectory, paletteFile);
        var result = new Dictionary<string, string>(StringComparer.Ordinal);

        foreach (var element in XDocument.Load(path).Root!.Elements().Where(e => e.Name.LocalName == "Color"))
        {
            var key = element.Attribute(X + "Key")?.Value;
            if (key is not null) result[key] = element.Value.Trim().ToUpperInvariant();
        }

        return result;
    }
}
