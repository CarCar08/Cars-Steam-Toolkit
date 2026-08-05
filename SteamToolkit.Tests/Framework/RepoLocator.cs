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

    /// <summary>
    /// XAML that is actually compiled into the app.
    /// <para>
    /// Superseded V1 views are kept on disk for reference but removed from the build via
    /// <c>&lt;Page Remove&gt;</c> in the csproj. Those files still reference the old resource
    /// keys, so scanning them would produce failures for code that no longer ships - the
    /// exclusion list is read from the csproj so this stays correct as the rewrite settles.
    /// </para>
    /// </summary>
    public static IReadOnlyList<string> AppXamlFiles()
    {
        var appDir = Path.Combine(Root, "SteamToolkit");
        if (!Directory.Exists(appDir)) return Array.Empty<string>();

        var excluded = ExcludedPages(appDir);

        return Directory.GetFiles(appDir, "*.xaml", SearchOption.AllDirectories)
            .Where(f => !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.OrdinalIgnoreCase))
            .Where(f => !f.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}", StringComparison.OrdinalIgnoreCase))
            .Where(f => !excluded.Contains(Path.GetFileName(f)))
            .OrderBy(f => f, StringComparer.Ordinal)
            .ToList();
    }

    /// <summary>File names removed from the build by a <c>&lt;Page Remove&gt;</c> item.</summary>
    private static HashSet<string> ExcludedPages(string appDir)
    {
        var excluded = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var csproj = Path.Combine(appDir, "SteamToolkit.csproj");

        if (!File.Exists(csproj)) return excluded;

        foreach (var element in System.Xml.Linq.XDocument.Load(csproj).Descendants("Page"))
        {
            var remove = element.Attribute("Remove")?.Value;
            if (remove is not null) excluded.Add(Path.GetFileName(remove));
        }

        return excluded;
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
