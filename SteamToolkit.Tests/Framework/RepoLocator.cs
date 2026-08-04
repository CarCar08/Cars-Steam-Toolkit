using System.IO;

namespace SteamToolkit.Tests.Framework;

/// <summary>
/// Finds source files relative to the repository root. Tests run from
/// <c>SteamToolkit.Tests\bin\...</c>, so the theme XAML has to be located by walking up to the
/// directory containing the solution file rather than assuming a fixed relative path.
/// </summary>
public static class RepoLocator
{
    private static readonly Lazy<string> RootLazy = new(FindRoot);

    public static string Root => RootLazy.Value;

    public static string ThemesDirectory => Path.Combine(Root, "SteamToolkit.Shared", "Themes");

    /// <summary>Every theme dictionary on disk.</summary>
    public static IReadOnlyList<string> ThemeFiles() =>
        Directory.Exists(ThemesDirectory)
            ? Directory.GetFiles(ThemesDirectory, "*.xaml").OrderBy(f => f, StringComparer.Ordinal).ToList()
            : Array.Empty<string>();

    /// <summary>Theme dictionaries that are not palettes - i.e. everything that must be colour-literal-free.</summary>
    public static IReadOnlyList<string> NonPaletteThemeFiles() =>
        ThemeFiles().Where(f => !Path.GetFileName(f).StartsWith("Palette.", StringComparison.OrdinalIgnoreCase)).ToList();

    /// <summary>All XAML in the app project (views, windows, App.xaml).</summary>
    public static IReadOnlyList<string> AppXamlFiles()
    {
        var appDir = Path.Combine(Root, "SteamToolkit");
        if (!Directory.Exists(appDir)) return Array.Empty<string>();

        return Directory.GetFiles(appDir, "*.xaml", SearchOption.AllDirectories)
            .Where(f => !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.OrdinalIgnoreCase))
            .Where(f => !f.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}", StringComparison.OrdinalIgnoreCase))
            .OrderBy(f => f, StringComparer.Ordinal)
            .ToList();
    }

    private static string FindRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);

        while (dir is not null)
        {
            if (File.Exists(Path.Combine(dir.FullName, "SteamToolkit.sln")))
            {
                return dir.FullName;
            }

            dir = dir.Parent;
        }

        throw new InvalidOperationException(
            $"Could not locate SteamToolkit.sln by walking up from '{AppContext.BaseDirectory}'.");
    }
}
