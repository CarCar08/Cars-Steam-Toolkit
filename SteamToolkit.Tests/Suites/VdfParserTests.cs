using System.Diagnostics;
using System.Text;
using SteamToolkit.Shared.Vdf;
using SteamToolkit.Tests.Framework;

namespace SteamToolkit.Tests.Suites;

[TestFixture(Name = "VDF parser")]
public sealed class VdfParserTests
{
    [Test]
    public void Parses_a_simple_quoted_document()
    {
        var doc = VdfParser.Parse("""
            "AppState"
            {
                "appid"     "1172470"
                "name"      "Apex Legends"
                "SizeOnDisk"    "77309411328"
            }
            """);

        var root = Assert.NotNull(doc.Root);
        Assert.Equal("AppState", root.Key);
        Assert.Equal("1172470", root.GetString("appid"));
        Assert.Equal("Apex Legends", root.GetString("name"));
        Assert.Equal(77309411328L, root.GetInt64("SizeOnDisk"));
    }

    [Test]
    public void Key_lookup_is_case_insensitive()
    {
        var doc = VdfParser.Parse("\"AppState\" { \"AppID\" \"440\" }");
        Assert.Equal("440", doc.Root!.GetString("appid"));
        Assert.Equal("440", doc.Root!.GetString("APPID"));
    }

    [Test]
    public void Parses_unquoted_tokens()
    {
        // Valve's format permits bare keys and values. The V1 parser threw on these.
        var doc = VdfParser.Parse("""
            AppState
            {
                appid 440
                "name" "Team Fortress 2"
            }
            """);

        var root = Assert.NotNull(doc.Root);
        Assert.Equal("AppState", root.Key);
        Assert.Equal("440", root.GetString("appid"));
        Assert.Equal("Team Fortress 2", root.GetString("name"));
    }

    [Test]
    public void Handles_base_directive()
    {
        var doc = VdfParser.Parse("""
            #base "included.vdf"
            "Root"
            {
                "key" "value"
            }
            """);

        Assert.Equal(2, doc.Roots.Count);
        Assert.Equal("#base", doc.Roots[0].Key);
        Assert.Equal("included.vdf", doc.Roots[0].Value);
        Assert.Equal("value", doc.Find("Root", "key")!.Value);
    }

    [Test]
    public void Unescapes_string_escapes()
    {
        var doc = VdfParser.Parse("""
            "Root"
            {
                "path"      "D:\\SteamLibrary\\steamapps"
                "quoted"    "say \"hello\""
                "newline"   "a\nb"
                "tab"       "a\tb"
            }
            """);

        var root = Assert.NotNull(doc.Root);
        Assert.Equal(@"D:\SteamLibrary\steamapps", root.GetString("path"));
        Assert.Equal("say \"hello\"", root.GetString("quoted"));
        Assert.Equal("a\nb", root.GetString("newline"), "\\n must become a real newline, not a literal 'n'");
        Assert.Equal("a\tb", root.GetString("tab"));
    }

    [Test]
    public void Preserves_backslash_for_unknown_escapes()
    {
        var doc = VdfParser.Parse("\"Root\" { \"weird\" \"a\\qb\" }");
        Assert.Equal(@"a\qb", doc.Root!.GetString("weird"));
    }

    [Test]
    public void Skips_line_comments_but_not_slashes_inside_strings()
    {
        var doc = VdfParser.Parse("""
            // leading comment
            "Root"
            {
                "url"   "https://store.steampowered.com"  // trailing comment
                // "commented" "out"
                "keep"  "yes"
            }
            """);

        var root = Assert.NotNull(doc.Root);
        Assert.Equal("https://store.steampowered.com", root.GetString("url"),
            "a // inside a quoted string is data, not a comment");
        Assert.Equal("yes", root.GetString("keep"));
        Assert.Null(root.Get("commented"));
        Assert.Equal(2, root.Children.Count);
    }

    [Test]
    public void Parses_platform_conditionals()
    {
        var doc = VdfParser.Parse("""
            "Root"
            {
                "win"   "1"     [$WINDOWS]
                "osx"   "1"     [!$OSX]
                "plain" "1"
            }
            """);

        var root = Assert.NotNull(doc.Root);
        Assert.Equal("$WINDOWS", root.Get("win")!.Condition);
        Assert.Equal("!$OSX", root.Get("osx")!.Condition);
        Assert.Null(root.Get("plain")!.Condition);
        Assert.Equal("1", root.GetString("win"));
    }

    [Test]
    public void Preserves_duplicate_keys()
    {
        // V1 stored children in a dictionary, so repeated keys silently overwrote each other.
        var doc = VdfParser.Parse("""
            "Root"
            {
                "tag"   "action"
                "tag"   "shooter"
                "tag"   "multiplayer"
            }
            """);

        var tags = doc.Root!.GetAll("tag").Select(n => n.Value).ToList();
        Assert.Count(3, tags);
        Assert.SetEqual(new[] { "action", "shooter", "multiplayer" }, tags!);
        Assert.Equal("action", doc.Root!.GetString("tag"), "Get returns the first match");
    }

    [Test]
    public void Parses_multiple_roots()
    {
        var doc = VdfParser.Parse("""
            "First"  { "a" "1" }
            "Second" { "b" "2" }
            """);

        Assert.Equal(2, doc.Roots.Count, "V1 parsed only the first root and dropped the rest");
        Assert.Equal("1", doc.Find("First", "a")!.Value);
        Assert.Equal("2", doc.Find("Second", "b")!.Value);
    }

    [Test]
    public void Parses_deeply_nested_blocks()
    {
        var doc = VdfParser.Parse("""
            "UserLocalConfigStore"
            {
                "Software"
                {
                    "Valve"
                    {
                        "Steam"
                        {
                            "apps"
                            {
                                "1172470"
                                {
                                    "LaunchOptions"  "-novid"
                                }
                            }
                        }
                    }
                }
            }
            """);

        var node = doc.Find("UserLocalConfigStore", "Software", "Valve", "Steam", "apps", "1172470", "LaunchOptions");
        Assert.Equal("-novid", Assert.NotNull(node).Value);
    }

    [Test]
    public void Reports_unterminated_block_with_position()
    {
        var ex = Assert.Throws<VdfParseException>(() => VdfParser.Parse("""
            "Root"
            {
                "a" "1"
            """));

        Assert.Contains(ex.Message, "Unterminated block");
        Assert.Contains(ex.Message, "line 1");
    }

    [Test]
    public void Reports_unterminated_string()
    {
        var ex = Assert.Throws<VdfParseException>(() => VdfParser.Parse("\"Root\" { \"a\" \"unclosed }"));
        Assert.Contains(ex.Message, "Unterminated quoted string");
    }

    [Test]
    public void Reports_key_without_value()
    {
        var ex = Assert.Throws<VdfParseException>(() => VdfParser.Parse("\"Root\""));
        Assert.Contains(ex.Message, "has no value");
    }

    [Test]
    public void TryParseFile_reports_error_instead_of_throwing()
    {
        using var temp = new TempDirectory("vdf");
        var path = temp.WriteFile("broken.acf", "\"Root\" { \"a\" ");

        var doc = VdfParser.TryParseFile(path, out var error);

        Assert.Null(doc);
        Assert.NotNull(error);
    }

    [Test]
    public void Empty_and_whitespace_documents_parse_to_no_roots()
    {
        Assert.Empty(VdfParser.Parse(string.Empty).Roots);
        Assert.Empty(VdfParser.Parse("   \r\n\t  ").Roots);
        Assert.Empty(VdfParser.Parse("// only a comment").Roots);
    }

    [Test]
    public void Parses_empty_block()
    {
        var doc = VdfParser.Parse("\"Root\" { }");
        Assert.Empty(doc.Root!.Children);
        Assert.False(doc.Root!.IsLeaf);
    }

    [Test]
    public static void Source_spans_locate_the_original_text()
    {
        const string text = """
            "Root"
            {
                "key"   "value"
            }
            """;

        var doc = VdfParser.Parse(text);
        var leaf = doc.Find("Root", "key")!;

        Assert.Equal("\"value\"", text.Substring(leaf.ValueSpan.Start, leaf.ValueSpan.Length));
    }

    [Test]
    public static void Parses_a_large_document_quickly()
    {
        // localconfig.vdf on a real account is multiple megabytes; parsing must not be the
        // bottleneck when the Games page opens.
        var sb = new StringBuilder("\"Root\"\n{\n");
        for (var i = 0; i < 100_000; i++)
        {
            sb.Append($"\t\"app_{i}\"\n\t{{\n\t\t\"LaunchOptions\"\t\t\"-novid -high\"\n\t}}\n");
        }
        sb.Append("}\n");
        var text = sb.ToString();

        Assert.True(text.Length > 5_000_000, $"fixture should exceed 5 MB, was {text.Length:N0} bytes");

        var sw = Stopwatch.StartNew();
        var doc = VdfParser.Parse(text);
        sw.Stop();

        Assert.Equal(100_000, doc.Root!.Children.Count);
        Assert.True(sw.ElapsedMilliseconds < 2000,
            $"parsing {text.Length / 1024 / 1024} MB took {sw.ElapsedMilliseconds} ms");
    }
}
