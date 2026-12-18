using SteamToolkit.Shared.Helpers;
using SteamToolkit.Tests.Framework;

namespace SteamToolkit.Tests.Suites;

[TestFixture(Name = "Path normalisation")]
public sealed class PathUtilTests
{
    [Test]
    public void Normalize_removes_trailing_separators()
    {
        Assert.Equal(@"C:\Program Files (x86)\Steam", PathUtil.Normalize(@"C:\Program Files (x86)\Steam\"));
        Assert.Equal(@"C:\Program Files (x86)\Steam", PathUtil.Normalize(@"C:\Program Files (x86)\Steam"));
    }

    [Test]
    public void Normalize_converts_forward_slashes()
    {
        Assert.Equal(@"C:\Program Files (x86)\Steam", PathUtil.Normalize("C:/Program Files (x86)/Steam"));
    }

    [Test]
    public void Normalize_keeps_the_separator_on_a_drive_root()
    {
        // Trimming this would change the meaning to "current directory on drive C".
        Assert.Equal(@"C:\", PathUtil.Normalize(@"C:\"));
    }

    [Test]
    public void Normalize_handles_null_and_blank()
    {
        Assert.Equal(string.Empty, PathUtil.Normalize(null));
        Assert.Equal(string.Empty, PathUtil.Normalize("   "));
    }

    [Test]
    public void AreSame_matches_the_real_registry_case()
    {
        // Verified on this machine: HKCU reports the lowercase forward-slash spelling and
        // HKLM the mixed-case backslash spelling for the same directory.
        Assert.True(PathUtil.AreSame("c:/program files (x86)/steam", @"C:\program files (x86)\steam"));
        Assert.True(PathUtil.AreSame(@"D:\SteamLibrary\", "d:/steamlibrary"));
        Assert.False(PathUtil.AreSame(@"C:\Steam", @"D:\Steam"));
    }

    [Test]
    public void WithDiskCasing_restores_the_spelling_folders_have_on_disk()
    {
        using var temp = new TempDirectory("casing");
        var real = temp.CreateDir(@"Program Files (x86)\Steam");

        // Steam's registry spelling: lower case with forward slashes.
        var asSteamWritesIt = real.ToLowerInvariant().Replace('\\', '/');
        var shown = PathUtil.WithDiskCasing(asSteamWritesIt);

        Assert.Equal(real, shown);
        Assert.True(PathUtil.AreSame(shown, asSteamWritesIt), "it still names the same place");
    }

    [Test]
    public void WithDiskCasing_keeps_parts_that_do_not_exist_and_capitalises_the_drive()
    {
        using var temp = new TempDirectory("casing");
        var missing = System.IO.Path.Combine(temp.Path, "NoSuchFolder", "Sub");

        Assert.Equal(missing, PathUtil.WithDiskCasing(missing));
        Assert.Equal(@"Q:\no-such-folder-9f3a", PathUtil.WithDiskCasing("q:/no-such-folder-9f3a"), "the drive letter is capitalised, an unknown folder keeps its spelling");
        Assert.Equal(string.Empty, PathUtil.WithDiskCasing(null));
    }

    [Test]
    public void Dedupe_collapses_spelling_variants_of_one_library()
    {
        var input = new[]
        {
            @"C:\Program Files (x86)\Steam",
            "c:/program files (x86)/steam",      // HKLM vs HKCU spelling
            @"C:\Program Files (x86)\Steam\",    // trailing separator
            @"D:\SteamLibrary",
            @"E:\Games\SteamLibrary",
            @"d:\steamlibrary"                   // differing case
        };

        var result = PathUtil.Dedupe(input);

        Assert.Count(3, result, "three physical libraries were spelled six different ways");
        Assert.Equal(@"C:\Program Files (x86)\Steam", result[0], "first-seen order and spelling is preserved");
    }

    [Test]
    public void Dedupe_skips_blanks()
    {
        Assert.Count(1, PathUtil.Dedupe(new[] { @"C:\Steam", null, "", "   " }));
    }

    [Test]
    public void IsUnder_detects_containment()
    {
        Assert.True(PathUtil.IsUnder(@"C:\Steam\steamapps\common", @"C:\Steam"));
        Assert.True(PathUtil.IsUnder(@"C:\Steam", @"C:\Steam"), "a directory contains itself");
        Assert.False(PathUtil.IsUnder(@"C:\Steam", @"C:\Steam\steamapps"));
    }

    [Test]
    public void IsUnder_does_not_match_sibling_prefixes()
    {
        // The zip-slip and safe-delete guards both depend on this not being a naive
        // StartsWith: "C:\Foo" must not appear to contain "C:\FooBar".
        Assert.False(PathUtil.IsUnder(@"C:\FooBar\file.txt", @"C:\Foo"));
        Assert.True(PathUtil.IsUnder(@"C:\Foo\file.txt", @"C:\Foo"));
    }

    [Test]
    public void IsUnder_rejects_traversal_escapes()
    {
        Assert.False(PathUtil.IsUnder(@"C:\Backups\..\Windows\System32", @"C:\Backups"));
    }

    [Test]
    public void Depth_counts_directory_levels_not_string_length()
    {
        // V1 sorted "deepest first" by string length, so this pair sorted the wrong way round
        // and empty-folder pruning was left incomplete.
        var shallowButLong = PathUtil.Depth(@"C:\a\bbbbbbbbbbbbbbbbbbbb");
        var deepButShort = PathUtil.Depth(@"C:\a\b\c");

        Assert.Equal(2, shallowButLong);
        Assert.Equal(3, deepButShort);
        Assert.True(deepButShort > shallowButLong, "depth must beat string length when ordering deletions");
    }
}
