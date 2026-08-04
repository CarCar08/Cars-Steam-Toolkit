using SteamToolkit.Shared.Vdf;
using SteamToolkit.Tests.Framework;

namespace SteamToolkit.Tests.Suites;

[TestFixture(Name = "VDF writer (surgical splice)")]
public sealed class VdfWriterTests
{
    private const string LocalConfig = """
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
        						"LastPlayed"		"1754160000"
        						"LaunchOptions"		"-novid"
        					}
        					"570"
        					{
        						"LastPlayed"		"1754000000"
        					}
        				}
        			}
        		}
        	}
        }
        """;

    private static readonly string[] ApexLaunchOptions =
        ["UserLocalConfigStore", "Software", "Valve", "Steam", "apps", "1172470", "LaunchOptions"];

    private static readonly string[] DotaLaunchOptions =
        ["UserLocalConfigStore", "Software", "Valve", "Steam", "apps", "570", "LaunchOptions"];

    [Test]
    public void Splice_changes_only_the_target_value()
    {
        var doc = VdfParser.Parse(LocalConfig);
        var leaf = Assert.NotNull(doc.Find(ApexLaunchOptions));

        var updated = VdfWriter.SpliceValue(doc, leaf, "-novid -high -console");

        Assert.Contains(updated, "\"LaunchOptions\"\t\t\"-novid -high -console\"");

        // Everything outside the replaced span must be byte-identical.
        var expected = LocalConfig.Replace("\"-novid\"", "\"-novid -high -console\"", StringComparison.Ordinal);
        Assert.Equal(expected, updated);
    }

    [Test]
    public void Splice_result_reparses_with_the_same_structure()
    {
        var doc = VdfParser.Parse(LocalConfig);
        var before = CountNodes(doc);

        var updated = VdfWriter.SpliceValue(doc, doc.Find(ApexLaunchOptions)!, "-vulkan");
        var reparsed = VdfParser.Parse(updated);

        Assert.Equal(before, CountNodes(reparsed), "splicing must not add or remove any node");
        Assert.Equal("-vulkan", reparsed.Find(ApexLaunchOptions)!.Value);
        Assert.Equal("1754160000", reparsed.Find("UserLocalConfigStore", "Software", "Valve", "Steam", "apps", "1172470", "LastPlayed")!.Value);
    }

    [Test]
    public void Splice_escapes_special_characters()
    {
        var doc = VdfParser.Parse(LocalConfig);

        var updated = VdfWriter.SpliceValue(doc, doc.Find(ApexLaunchOptions)!, @"-path ""C:\Games\x""");
        var reparsed = VdfParser.Parse(updated);

        Assert.Equal(@"-path ""C:\Games\x""", reparsed.Find(ApexLaunchOptions)!.Value,
            "a value containing quotes and backslashes must survive a write/read round trip");
    }

    [Test]
    public void SetValue_inserts_when_the_key_is_absent()
    {
        var doc = VdfParser.Parse(LocalConfig);
        Assert.Null(doc.Find(DotaLaunchOptions), "fixture should not already have this key");

        var result = VdfWriter.SetValue(doc, DotaLaunchOptions, "-nod3d9ex");

        Assert.True(result.Ok, result.Message);
        var reparsed = VdfParser.Parse(result.Value!);
        Assert.Equal("-nod3d9ex", reparsed.Find(DotaLaunchOptions)!.Value);
        Assert.Equal("1754000000", reparsed.Find("UserLocalConfigStore", "Software", "Valve", "Steam", "apps", "570", "LastPlayed")!.Value);
    }

    [Test]
    public static void SetValue_inserted_entry_matches_sibling_indentation()
    {
        var doc = VdfParser.Parse(LocalConfig);
        var result = VdfWriter.SetValue(doc, DotaLaunchOptions, "-nod3d9ex");

        var line = result.Value!
            .Split('\n')
            .First(l => l.Contains("-nod3d9ex", StringComparison.Ordinal));

        var siblingIndent = LocalConfig
            .Split('\n')
            .First(l => l.Contains("\"1754000000\"", StringComparison.Ordinal))
            .TakeWhile(c => c is '\t' or ' ')
            .Count();

        Assert.Equal(siblingIndent, line.TakeWhile(c => c is '\t' or ' ').Count(),
            "an inserted entry should line up with its siblings");
    }

    [Test]
    public void SetValue_splices_when_the_key_exists()
    {
        var doc = VdfParser.Parse(LocalConfig);
        var result = VdfWriter.SetValue(doc, ApexLaunchOptions, "-replaced");

        Assert.True(result.Ok, result.Message);
        Assert.Equal(LocalConfig.Length - "-novid".Length + "-replaced".Length, result.Value!.Length,
            "an existing key should be replaced in place, not duplicated");
    }

    [Test]
    public void SetValue_inserts_into_an_empty_block()
    {
        var doc = VdfParser.Parse("\"Root\"\n{\n\t\"Child\"\n\t{\n\t}\n}");
        var result = VdfWriter.SetValue(doc, ["Root", "Child", "key"], "value");

        Assert.True(result.Ok, result.Message);
        Assert.Equal("value", VdfParser.Parse(result.Value!).Find("Root", "Child", "key")!.Value);
    }

    [Test]
    public void SetValue_refuses_to_create_missing_parent_blocks()
    {
        var doc = VdfParser.Parse(LocalConfig);
        var result = VdfWriter.SetValue(doc, ["UserLocalConfigStore", "Nope", "Missing", "key"], "value");

        Assert.False(result.Ok, "creating intermediate blocks in a file Steam owns is not safe to guess at");
        Assert.Contains(result.Message, "was not found");
    }

    [Test]
    public void SetValue_refuses_to_overwrite_a_block_with_a_value()
    {
        var doc = VdfParser.Parse(LocalConfig);
        var result = VdfWriter.SetValue(doc, ["UserLocalConfigStore", "Software", "Valve", "Steam", "apps", "1172470"], "oops");

        Assert.False(result.Ok);
        Assert.Contains(result.Message, "is a block");
    }

    [Test]
    public void Splice_preserves_crlf_line_endings()
    {
        var crlf = LocalConfig.Replace("\n", "\r\n", StringComparison.Ordinal);
        var doc = VdfParser.Parse(crlf);

        var updated = VdfWriter.SpliceValue(doc, doc.Find(ApexLaunchOptions)!, "-x");

        Assert.Equal(crlf.Split("\r\n").Length, updated.Split("\r\n").Length);
        Assert.DoesNotContain(updated.Replace("\r\n", string.Empty, StringComparison.Ordinal), "\n");
    }

    [Test]
    public void Insert_uses_the_documents_existing_line_ending()
    {
        var crlf = LocalConfig.Replace("\n", "\r\n", StringComparison.Ordinal);
        var doc = VdfParser.Parse(crlf);

        var result = VdfWriter.SetValue(doc, DotaLaunchOptions, "-nod3d9ex");

        Assert.True(result.Ok, result.Message);
        Assert.DoesNotContain(result.Value!.Replace("\r\n", string.Empty, StringComparison.Ordinal), "\n");
    }

    private static int CountNodes(VdfDocument doc)
    {
        var count = 0;
        void Walk(VdfNode node)
        {
            count++;
            foreach (var child in node.Children) Walk(child);
        }

        foreach (var root in doc.Roots) Walk(root);
        return count;
    }
}
