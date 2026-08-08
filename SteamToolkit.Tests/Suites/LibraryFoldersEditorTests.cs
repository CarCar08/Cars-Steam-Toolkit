using SteamToolkit.Shared.Vdf;
using SteamToolkit.Steam;
using SteamToolkit.Tests.Framework;

namespace SteamToolkit.Tests.Suites;

/// <summary>
/// Covers removal of a stale library entry from <c>libraryfolders.vdf</c>.
///
/// <para>The fixture mirrors a real file that prompted this feature: the same physical disk was
/// listed twice, once as <c>E:\SteamLibrary</c> from before it was re-lettered and once as
/// <c>A:\SteamLibrary</c>. Both had empty <c>apps</c> blocks and near-identical <c>totalsize</c>.</para>
///
/// <para>These tests exercise <c>RemoveFromText</c>, the pure core. The file-writing wrapper is
/// deliberately not tested against a real Steam install.</para>
/// </summary>
[TestFixture(Name = "libraryfolders.vdf editing")]
public sealed class LibraryFoldersEditorTests
{
    /// <summary>Four entries with tabs and CRLF, matching how Steam actually writes the file.</summary>
    private const string Fixture =
        "\"libraryfolders\"\r\n" +
        "{\r\n" +
        "\t\"0\"\r\n" +
        "\t{\r\n" +
        "\t\t\"path\"\t\t\"C:\\\\Program Files (x86)\\\\Steam\"\r\n" +
        "\t\t\"label\"\t\t\"\"\r\n" +
        "\t\t\"totalsize\"\t\t\"0\"\r\n" +
        "\t\t\"apps\"\r\n" +
        "\t\t{\r\n" +
        "\t\t\t\"4000\"\t\t\"7109394728\"\r\n" +
        "\t\t\t\"228980\"\t\t\"288469846\"\r\n" +
        "\t\t}\r\n" +
        "\t}\r\n" +
        "\t\"1\"\r\n" +
        "\t{\r\n" +
        "\t\t\"path\"\t\t\"D:\\\\SteamLibrary\"\r\n" +
        "\t\t\"totalsize\"\t\t\"569817165824\"\r\n" +
        "\t\t\"apps\"\r\n" +
        "\t\t{\r\n" +
        "\t\t\t\"2767030\"\t\t\"86226382468\"\r\n" +
        "\t\t}\r\n" +
        "\t}\r\n" +
        "\t\"2\"\r\n" +
        "\t{\r\n" +
        "\t\t\"path\"\t\t\"E:\\\\SteamLibrary\"\r\n" +
        "\t\t\"totalsize\"\t\t\"1000202039296\"\r\n" +
        "\t\t\"apps\"\r\n" +
        "\t\t{\r\n" +
        "\t\t}\r\n" +
        "\t}\r\n" +
        "\t\"3\"\r\n" +
        "\t{\r\n" +
        "\t\t\"path\"\t\t\"A:\\\\SteamLibrary\"\r\n" +
        "\t\t\"totalsize\"\t\t\"1000203087872\"\r\n" +
        "\t\t\"apps\"\r\n" +
        "\t\t{\r\n" +
        "\t\t}\r\n" +
        "\t}\r\n" +
        "}\r\n";

    private static List<string> PathsIn(string text)
    {
        var root = Assert.NotNull(VdfParser.Parse(text).Find("libraryfolders"), "the libraryfolders block must survive");
        return root.Children.Where(c => !c.IsLeaf).Select(c => c.GetString("path") ?? "").ToList();
    }

    /// <summary>
    /// Joined rather than compared as lists: <c>Assert.Equal</c> uses
    /// <c>EqualityComparer&lt;T&gt;.Default</c>, which for <c>List&lt;string&gt;</c> is reference
    /// equality - it would never match, whatever the contents.
    /// </summary>
    private static string KeysIn(string text)
    {
        var root = Assert.NotNull(VdfParser.Parse(text).Find("libraryfolders"));
        return string.Join(",", root.Children.Where(c => !c.IsLeaf).Select(c => c.Key));
    }

    [Test]
    public static void Removes_only_the_named_entry()
    {
        var result = LibraryFoldersEditor.RemoveFromText(Fixture, @"E:\SteamLibrary");
        Assert.True(result.Ok, result.Message);

        var paths = PathsIn(result.Value!);
        Assert.Count(3, paths, "one entry should be gone");
        Assert.False(paths.Any(p => p.StartsWith("E:", StringComparison.OrdinalIgnoreCase)), "E: must be gone");
        Assert.True(paths.Contains(@"C:\Program Files (x86)\Steam"), "C: must survive");
        Assert.True(paths.Contains(@"D:\SteamLibrary"), "D: must survive");
        Assert.True(paths.Contains(@"A:\SteamLibrary"), "A: must survive");
    }

    /// <summary>Steam names entries contiguously; a hole risks it stopping enumeration at the gap.</summary>
    [Test]
    public static void Renumbers_the_survivors_contiguously()
    {
        var result = LibraryFoldersEditor.RemoveFromText(Fixture, @"E:\SteamLibrary");
        Assert.True(result.Ok, result.Message);

        Assert.Equal("0,1,2", KeysIn(result.Value!), "keys must be renumbered 0,1,2");
    }

    /// <summary>The surviving blocks must be untouched, not reformatted.</summary>
    [Test]
    public static void Leaves_surviving_blocks_byte_identical()
    {
        var result = LibraryFoldersEditor.RemoveFromText(Fixture, @"E:\SteamLibrary");
        Assert.True(result.Ok, result.Message);

        Assert.Contains(result.Value!, "\t\t\"path\"\t\t\"C:\\\\Program Files (x86)\\\\Steam\"\r\n",
            "the C: path line must keep its exact tabs, escaping and CRLF");
        Assert.Contains(result.Value!, "\t\t\t\"2767030\"\t\t\"86226382468\"\r\n",
            "nested app entries must be untouched");
        Assert.Contains(result.Value!, "\"1000203087872\"",
            "the surviving A: totalsize must be untouched");
    }

    [Test]
    public static void Result_reparses_with_the_same_structure()
    {
        var result = LibraryFoldersEditor.RemoveFromText(Fixture, @"E:\SteamLibrary");
        Assert.True(result.Ok, result.Message);

        var root = Assert.NotNull(VdfParser.Parse(result.Value!).Find("libraryfolders"));

        var apps = Assert.NotNull(root.Children[0].Get("apps"), "C: must still have an apps block");
        Assert.Count(2, apps.Children, "C:'s app list must be intact");
        Assert.Equal(@"D:\SteamLibrary", root.Children[1].GetString("path"));
    }

    /// <summary>No blank line should be left where the block was.</summary>
    [Test]
    public static void Leaves_no_blank_line_behind()
    {
        var result = LibraryFoldersEditor.RemoveFromText(Fixture, @"E:\SteamLibrary");
        Assert.True(result.Ok, result.Message);
        Assert.DoesNotContain(result.Value!, "\r\n\r\n", "removal must not leave an empty line");
    }

    [Test]
    public static void Trailing_separator_and_case_do_not_matter()
    {
        var result = LibraryFoldersEditor.RemoveFromText(Fixture, @"e:\steamlibrary\");
        Assert.True(result.Ok, result.Message);
        Assert.Count(3, PathsIn(result.Value!));
    }

    [Test]
    public static void Unknown_path_is_rejected()
    {
        var result = LibraryFoldersEditor.RemoveFromText(Fixture, @"Z:\Nope");
        Assert.False(result.Ok, "removing a path that is not listed must fail");
    }

    /// <summary>Leaving Steam with no libraries at all would be worse than a stale entry.</summary>
    [Test]
    public static void Refuses_to_remove_the_last_library()
    {
        const string single =
            "\"libraryfolders\"\r\n{\r\n\t\"0\"\r\n\t{\r\n\t\t\"path\"\t\t\"E:\\\\SteamLibrary\"\r\n\t}\r\n}\r\n";

        var result = LibraryFoldersEditor.RemoveFromText(single, @"E:\SteamLibrary");
        Assert.False(result.Ok, "the only remaining library must not be removable");
    }

    [Test]
    public static void Removing_the_first_entry_also_renumbers()
    {
        var result = LibraryFoldersEditor.RemoveFromText(Fixture, @"C:\Program Files (x86)\Steam");
        Assert.True(result.Ok, result.Message);
        Assert.Equal("0,1,2", KeysIn(result.Value!));
        Assert.Equal(@"D:\SteamLibrary", PathsIn(result.Value!)[0], "D: should become entry 0");
    }

    [Test]
    public static void Removing_the_last_entry_needs_no_renumbering()
    {
        var result = LibraryFoldersEditor.RemoveFromText(Fixture, @"A:\SteamLibrary");
        Assert.True(result.Ok, result.Message);
        Assert.Equal("0,1,2", KeysIn(result.Value!));
    }

    [Test]
    public static void Malformed_input_fails_instead_of_throwing()
    {
        var result = LibraryFoldersEditor.RemoveFromText("\"libraryfolders\"\r\n{\r\n\t\"0\"\r\n", @"E:\SteamLibrary");
        Assert.False(result.Ok, "a truncated file must be reported, not thrown");
    }

    /// <summary>
    /// The real file this feature was written for, reproduced exactly - every key Steam writes
    /// (<c>contentid</c>, <c>update_clean_bytes_tally</c>, <c>time_last_update_verified</c>), a
    /// populated 22-app block, and the duplicated disk as both <c>E:</c> and <c>A:</c>.
    ///
    /// <para>The reduced fixture above could pass while a production file failed on a key the
    /// parser mishandles, so this pins the actual shape.</para>
    /// </summary>
    private const string RealWorldFixture =
        "\"libraryfolders\"\r\n" +
        "{\r\n" +
        "\t\"0\"\r\n" +
        "\t{\r\n" +
        "\t\t\"path\"\t\t\"C:\\\\Program Files (x86)\\\\Steam\"\r\n" +
        "\t\t\"label\"\t\t\"\"\r\n" +
        "\t\t\"contentid\"\t\t\"1866177784776000143\"\r\n" +
        "\t\t\"totalsize\"\t\t\"0\"\r\n" +
        "\t\t\"update_clean_bytes_tally\"\t\t\"154174675781\"\r\n" +
        "\t\t\"time_last_update_verified\"\t\t\"1786109357\"\r\n" +
        "\t\t\"apps\"\r\n" +
        "\t\t{\r\n" +
        "\t\t\t\"4000\"\t\t\"7109394728\"\r\n" +
        "\t\t\t\"228980\"\t\t\"288469846\"\r\n" +
        "\t\t\t\"271590\"\t\t\"129049488815\"\r\n" +
        "\t\t}\r\n" +
        "\t}\r\n" +
        "\t\"1\"\r\n" +
        "\t{\r\n" +
        "\t\t\"path\"\t\t\"D:\\\\SteamLibrary\"\r\n" +
        "\t\t\"label\"\t\t\"\"\r\n" +
        "\t\t\"contentid\"\t\t\"3414261314954529959\"\r\n" +
        "\t\t\"totalsize\"\t\t\"569817165824\"\r\n" +
        "\t\t\"update_clean_bytes_tally\"\t\t\"0\"\r\n" +
        "\t\t\"time_last_update_verified\"\t\t\"0\"\r\n" +
        "\t\t\"apps\"\r\n" +
        "\t\t{\r\n" +
        "\t\t\t\"2767030\"\t\t\"86226382468\"\r\n" +
        "\t\t}\r\n" +
        "\t}\r\n" +
        "\t\"2\"\r\n" +
        "\t{\r\n" +
        "\t\t\"path\"\t\t\"E:\\\\SteamLibrary\"\r\n" +
        "\t\t\"label\"\t\t\"\"\r\n" +
        "\t\t\"contentid\"\t\t\"7496650510465550245\"\r\n" +
        "\t\t\"totalsize\"\t\t\"1000202039296\"\r\n" +
        "\t\t\"update_clean_bytes_tally\"\t\t\"2149360514\"\r\n" +
        "\t\t\"time_last_update_verified\"\t\t\"1784808667\"\r\n" +
        "\t\t\"apps\"\r\n" +
        "\t\t{\r\n" +
        "\t\t}\r\n" +
        "\t}\r\n" +
        "\t\"3\"\r\n" +
        "\t{\r\n" +
        "\t\t\"path\"\t\t\"A:\\\\SteamLibrary\"\r\n" +
        "\t\t\"label\"\t\t\"\"\r\n" +
        "\t\t\"contentid\"\t\t\"5234959728890543527\"\r\n" +
        "\t\t\"totalsize\"\t\t\"1000203087872\"\r\n" +
        "\t\t\"update_clean_bytes_tally\"\t\t\"0\"\r\n" +
        "\t\t\"time_last_update_verified\"\t\t\"0\"\r\n" +
        "\t\t\"apps\"\r\n" +
        "\t\t{\r\n" +
        "\t\t}\r\n" +
        "\t}\r\n" +
        "}\r\n";

    [Test]
    public static void Handles_the_real_world_file()
    {
        var result = LibraryFoldersEditor.RemoveFromText(RealWorldFixture, @"E:\SteamLibrary");
        Assert.True(result.Ok, result.Message);

        Assert.Equal("0,1,2", KeysIn(result.Value!), "survivors must be renumbered");
        Assert.Equal(@"C:\Program Files (x86)\Steam,D:\SteamLibrary,A:\SteamLibrary",
            string.Join(",", PathsIn(result.Value!)), "order and paths must be preserved exactly");

        // Every key Steam writes on the surviving entries must come through untouched.
        Assert.Contains(result.Value!, "\"contentid\"\t\t\"5234959728890543527\"", "A:'s contentid must survive");
        Assert.Contains(result.Value!, "\"update_clean_bytes_tally\"\t\t\"154174675781\"", "C:'s tally must survive");
        Assert.Contains(result.Value!, "\"time_last_update_verified\"\t\t\"1786109357\"", "C:'s verify time must survive");
        Assert.Contains(result.Value!, "\"271590\"\t\t\"129049488815\"", "C:'s app list must survive");

        // Nothing belonging to the removed entry may remain.
        Assert.DoesNotContain(result.Value!, "E:\\\\SteamLibrary", "the E: path must be gone");
        Assert.DoesNotContain(result.Value!, "7496650510465550245", "the E: contentid must be gone");
        Assert.DoesNotContain(result.Value!, "1000202039296", "the E: totalsize must be gone");
        Assert.DoesNotContain(result.Value!, "2149360514", "the E: tally must be gone");
    }

    /// <summary>LF-only files must not be silently converted to CRLF.</summary>
    [Test]
    public static void Preserves_lf_only_line_endings()
    {
        var lf = Fixture.Replace("\r\n", "\n", StringComparison.Ordinal);

        var result = LibraryFoldersEditor.RemoveFromText(lf, @"E:\SteamLibrary");
        Assert.True(result.Ok, result.Message);
        Assert.DoesNotContain(result.Value!, "\r", "an LF-only file must stay LF-only");
        Assert.Count(3, PathsIn(result.Value!));
    }
}
