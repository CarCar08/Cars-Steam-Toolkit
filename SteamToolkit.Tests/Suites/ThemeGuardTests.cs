using System.IO;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using SteamToolkit.Tests.Framework;

namespace SteamToolkit.Tests.Suites;

/// <summary>
/// Structural guards on the theme layer.
/// <para>
/// These exist because of a specific V1 failure: <c>Controls.xaml</c> merged the dark palette
/// as its own nested dictionary, WPF resolved merged dictionaries in reverse order, and the
/// theme service's palette swap was therefore a complete no-op. Light mode did nothing at all
/// and nothing in the build complained.
/// </para>
/// <para>
/// Each test below would have caught that bug. Test 4 in particular - verifying that every
/// referenced brush key actually exists - catches the entire class of "silently resolves to
/// nothing" errors, including simple typos in a resource key.
/// </para>
/// </summary>
[TestFixture(Name = "Theme guards")]
public sealed class ThemeGuardTests
{
    private static readonly XNamespace X = "http://schemas.microsoft.com/winfx/2006/xaml";
    private static readonly XNamespace Presentation = "http://schemas.microsoft.com/winfx/2006/xaml/presentation";

    // ==================================================================
    // GUARD 1 - the two palettes must expose an identical key set
    // ==================================================================
    [Test]
    public static void Dark_and_light_palettes_define_identical_keys()
    {
        var dark = KeysIn(PalettePath("Palette.Dark.xaml"));
        var light = KeysIn(PalettePath("Palette.Light.xaml"));

        Assert.True(dark.Count > 40, $"the dark palette looks too small ({dark.Count} keys)");

        Assert.SetEqual(dark, light,
            "a key defined in one palette but not the other resolves to nothing after a theme swap");
    }

    [Test]
    public static void Palettes_define_a_brush_for_every_colour()
    {
        foreach (var palette in new[] { "Palette.Dark.xaml", "Palette.Light.xaml" })
        {
            var doc = XDocument.Load(PalettePath(palette));
            var colours = doc.Root!.Elements()
                .Where(e => e.Name.LocalName == "Color")
                .Select(e => e.Attribute(X + "Key")!.Value)
                .ToList();

            var brushKeys = KeysIn(PalettePath(palette));

            foreach (var colour in colours)
            {
                // "AccentColor" should have a matching "AccentBrush". Gradient stop colours
                // (GoStartColor, ShellGradientEndColor, ...) feed a gradient brush instead, so
                // they are exempt.
                if (colour.Contains("Gradient", StringComparison.Ordinal)
                    || colour.StartsWith("Go", StringComparison.Ordinal)) continue;

                var expected = colour.Replace("Color", "Brush", StringComparison.Ordinal);
                Assert.True(brushKeys.Contains(expected),
                    $"{palette}: '{colour}' has no matching '{expected}'");
            }
        }
    }

    // ==================================================================
    // GUARD 2 - no theme dictionary may merge a palette
    // This is the exact line that broke V1.
    // ==================================================================
    [Test]
    public static void No_theme_dictionary_merges_a_palette()
    {
        foreach (var file in RepoLocator.ThemeFiles())
        {
            var doc = XDocument.Load(file);

            var mergedSources = doc.Descendants(Presentation + "ResourceDictionary")
                .Select(e => e.Attribute("Source")?.Value)
                .Where(s => s is not null)
                .ToList();

            foreach (var source in mergedSources)
            {
                Assert.False(source!.Contains("Palette.", StringComparison.OrdinalIgnoreCase),
                    $"{Path.GetFileName(file)} merges '{source}'. Only App.xaml may merge a palette - " +
                    "a nested palette shadows the one ThemeService swaps and silently disables theming.");
            }
        }
    }

    [Test]
    public static void Theme_dictionaries_do_not_merge_anything_at_all()
    {
        // Stronger form of the guard above: flat dictionaries keep resolution order obvious.
        foreach (var file in RepoLocator.ThemeFiles())
        {
            var doc = XDocument.Load(file);
            var merges = doc.Descendants(Presentation + "ResourceDictionary")
                .Count(e => e.Attribute("Source") is not null);

            Assert.Equal(0, merges,
                $"{Path.GetFileName(file)} merges {merges} dictionary/dictionaries; theme files must be flat");
        }
    }

    // ==================================================================
    // GUARD 3 - no literal colours outside the palettes
    // ==================================================================
    [Test]
    public static void Non_palette_theme_files_contain_no_literal_colours()
    {
        // #RGB / #RRGGBB / #AARRGGBB in an attribute value.
        var hexColour = new Regex("\"\\s*#[0-9A-Fa-f]{3,8}\\s*\"", RegexOptions.Compiled);

        var namedColours = new[]
        {
            "White", "Black", "Red", "Green", "Blue", "Gray", "Grey",
            "LightGray", "DarkGray", "Yellow", "Orange", "Silver"
        };

        foreach (var file in RepoLocator.NonPaletteThemeFiles())
        {
            var name = Path.GetFileName(file);

            // Icons.xaml is character-entity data (&#xE80F;), not colours.
            if (name.Equals("Icons.xaml", StringComparison.OrdinalIgnoreCase)) continue;

            var text = File.ReadAllText(file);

            var hex = hexColour.Match(text);
            Assert.False(hex.Success,
                $"{name} contains the literal colour {hex.Value}. Colours belong in a palette, " +
                "or they cannot change with the theme.");

            foreach (var colour in namedColours)
            {
                Assert.DoesNotContain(text, $"\"{colour}\"",
                    $"{name} uses the named colour '{colour}'; use a palette token instead");
            }
        }
    }

    [Test]
    public static void Non_palette_theme_files_reference_brushes_dynamically()
    {
        // A StaticResource to a palette brush bakes the value in at load time and will not
        // repaint on a theme swap - the second half of the V1 failure mode.
        var staticBrushRef = new Regex(@"\{StaticResource\s+(\w*(?:Brush|Color))\}", RegexOptions.Compiled);

        foreach (var file in RepoLocator.NonPaletteThemeFiles())
        {
            var text = File.ReadAllText(file);
            var match = staticBrushRef.Match(text);

            Assert.False(match.Success,
                $"{Path.GetFileName(file)} references '{match.Groups[1].Value}' with StaticResource; " +
                "palette brushes must use DynamicResource to survive a theme change");
        }
    }

    // ==================================================================
    // GUARD 4 - every referenced key must exist
    // The single highest-value test here: it catches typos and renames that
    // would otherwise silently resolve to nothing at runtime.
    // ==================================================================
    [Test]
    public static void Every_dynamic_resource_key_referenced_in_themes_is_defined()
    {
        var defined = AllDefinedThemeKeys();
        var reference = new Regex(@"\{DynamicResource\s+([^\}\s]+)\s*\}", RegexOptions.Compiled);
        var missing = new List<string>();

        foreach (var file in RepoLocator.ThemeFiles())
        {
            var text = File.ReadAllText(file);
            foreach (Match match in reference.Matches(text))
            {
                var key = match.Groups[1].Value;
                if (!defined.Contains(key)) missing.Add($"{Path.GetFileName(file)} -> {key}");
            }
        }

        Assert.Empty(missing, "these DynamicResource keys are referenced but never defined");
    }

    [Test]
    public static void Every_static_resource_key_referenced_in_themes_is_defined()
    {
        var defined = AllDefinedThemeKeys();
        var reference = new Regex(@"\{StaticResource\s+([^\}\s]+)\s*\}", RegexOptions.Compiled);
        var missing = new List<string>();

        foreach (var file in RepoLocator.ThemeFiles())
        {
            var text = File.ReadAllText(file);
            foreach (Match match in reference.Matches(text))
            {
                var key = match.Groups[1].Value;
                if (!defined.Contains(key)) missing.Add($"{Path.GetFileName(file)} -> {key}");
            }
        }

        Assert.Empty(missing, "these StaticResource keys are referenced but never defined");
    }

    [Test]
    public static void Every_resource_key_referenced_by_the_app_is_defined()
    {
        // Views may also reference styles they define locally, so local keys count too.
        var themeKeys = AllDefinedThemeKeys();
        var reference = new Regex(@"\{(?:Dynamic|Static)Resource\s+([^\}\s]+)\s*\}", RegexOptions.Compiled);
        var missing = new List<string>();

        foreach (var file in RepoLocator.AppXamlFiles())
        {
            var text = File.ReadAllText(file);
            var localKeys = KeysIn(file);

            foreach (Match match in reference.Matches(text))
            {
                var key = match.Groups[1].Value;

                // Skip framework and markup-extension references.
                if (key.Contains('.', StringComparison.Ordinal)) continue;

                if (!themeKeys.Contains(key) && !localKeys.Contains(key))
                {
                    missing.Add($"{Path.GetFileName(file)} -> {key}");
                }
            }
        }

        Assert.Empty(missing, "these resource keys are referenced by the app but defined nowhere");
    }

    // ==================================================================
    // Sanity: the app merges exactly one palette
    // ==================================================================
    [Test]
    public static void App_xaml_merges_exactly_one_palette()
    {
        var appXaml = Path.Combine(RepoLocator.Root, "SteamToolkit", "App.xaml");
        Assert.True(File.Exists(appXaml), $"App.xaml not found at {appXaml}");

        var doc = XDocument.Load(appXaml);
        var palettes = doc.Descendants(Presentation + "ResourceDictionary")
            .Select(e => e.Attribute("Source")?.Value)
            .Where(s => s is not null && s.Contains("Palette.", StringComparison.OrdinalIgnoreCase))
            .ToList();

        Assert.Count(1, palettes, "App.xaml must merge exactly one palette for ThemeService to swap");
    }

    [Test]
    public static void The_old_v1_theme_files_are_gone()
    {
        foreach (var stale in new[] { "Controls.xaml", "SteamDarkTheme.xaml", "SteamLightTheme.xaml" })
        {
            Assert.False(File.Exists(Path.Combine(RepoLocator.ThemesDirectory, stale)),
                $"{stale} is the V1 theme layer and must not be reintroduced");
        }
    }

    // ==================================================================
    // Helpers
    // ==================================================================
    private static string PalettePath(string fileName) => Path.Combine(RepoLocator.ThemesDirectory, fileName);

    /// <summary>Every x:Key declared anywhere in a XAML file.</summary>
    private static HashSet<string> KeysIn(string path)
    {
        if (!File.Exists(path)) return new HashSet<string>(StringComparer.Ordinal);

        return XDocument.Load(path)
            .Descendants()
            .Select(e => e.Attribute(X + "Key")?.Value)
            .Where(k => k is not null)
            .Select(k => k!)
            .ToHashSet(StringComparer.Ordinal);
    }

    private static HashSet<string> AllDefinedThemeKeys()
    {
        var all = new HashSet<string>(StringComparer.Ordinal);
        foreach (var file in RepoLocator.ThemeFiles())
        {
            all.UnionWith(KeysIn(file));
        }

        return all;
    }
}
