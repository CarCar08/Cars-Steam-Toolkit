using SteamToolkit.Shared.Vdf;
using SteamToolkit.Steam;
using SteamToolkit.Tests.Framework;

namespace SteamToolkit.Tests.Suites;

/// <summary>
/// The <c>loginusers.vdf</c> edit behind an account switch: exactly one account may carry
/// <c>MostRecent "1"</c>, or Steam's own UI names a different account from the one it signs in as.
/// </summary>
[TestFixture(Name = "Account switching")]
public sealed class AccountSwitchTests
{
    private const string First = "76561198000000001";
    private const string Second = "76561198000000002";

    private const string Fixture =
        "\"users\"\r\n" +
        "{\r\n" +
        "\t\"" + First + "\"\r\n" +
        "\t{\r\n" +
        "\t\t\"AccountName\"\t\t\"first\"\r\n" +
        "\t\t\"PersonaName\"\t\t\"First\"\r\n" +
        "\t\t\"MostRecent\"\t\t\"1\"\r\n" +
        "\t}\r\n" +
        "\t\"" + Second + "\"\r\n" +
        "\t{\r\n" +
        "\t\t\"AccountName\"\t\t\"second\"\r\n" +
        "\t\t\"PersonaName\"\t\t\"Second\"\r\n" +
        "\t\t\"MostRecent\"\t\t\"0\"\r\n" +
        "\t}\r\n" +
        "}\r\n";

    [Test]
    public void Moves_MostRecent_to_the_target_and_changes_nothing_else()
    {
        var result = SteamAccountService.SetMostRecentInText(Fixture, Second);

        Assert.True(result.Ok, result.Message);
        Assert.Equal(Fixture.Replace("\"MostRecent\"\t\t\"1\"", "\"MostRecent\"\t\t\"X\"")
                            .Replace("\"MostRecent\"\t\t\"0\"", "\"MostRecent\"\t\t\"1\"")
                            .Replace("\"MostRecent\"\t\t\"X\"", "\"MostRecent\"\t\t\"0\""),
            result.Value);
    }

    [Test]
    public void Adds_MostRecent_when_the_target_has_none()
    {
        var withoutFlag = Fixture.Replace("\t\t\"MostRecent\"\t\t\"0\"\r\n", string.Empty);

        var result = SteamAccountService.SetMostRecentInText(withoutFlag, Second);

        Assert.True(result.Ok, result.Message);
        var document = VdfParser.Parse(result.Value!);
        Assert.Equal("1", document.Find("users", Second, "MostRecent")?.Value);
        Assert.Equal("0", document.Find("users", First, "MostRecent")?.Value);
    }

    [Test]
    public void Refuses_an_account_that_is_not_in_the_file()
    {
        var result = SteamAccountService.SetMostRecentInText(Fixture, "76561198000000099");

        Assert.False(result.Ok);
        Assert.Contains(result.Message, "no longer in Steam's saved-account file");
    }
}
