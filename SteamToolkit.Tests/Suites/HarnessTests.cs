using System.IO;
using SteamToolkit.Tests.Framework;

namespace SteamToolkit.Tests.Suites;

/// <summary>
/// Proves the hand-rolled harness itself works. If these ever fail, no other result in the
/// suite can be trusted.
/// </summary>
[TestFixture(Name = "Test harness self-check")]
public sealed class HarnessTests
{
    [Test]
    public void Passing_assertions_do_not_throw()
    {
        Assert.True(1 + 1 == 2);
        Assert.False(1 + 1 == 3);
        Assert.Equal(42, 40 + 2);
        Assert.NotEqual(42, 41);
        Assert.Null(null);
        Assert.NotNull("value");
        Assert.Contains("hello world", "lo wo");
        Assert.DoesNotContain("hello world", "xyz");
        Assert.Empty(Array.Empty<int>());
        Assert.Count(3, new[] { 1, 2, 3 });
    }

    [Test]
    public void Failing_assertion_throws_AssertionException()
    {
        Assert.Throws<AssertionException>(() => Assert.True(false));
        Assert.Throws<AssertionException>(() => Assert.Equal(1, 2));
    }

    [Test]
    public void SetEqual_ignores_order_but_catches_differences()
    {
        Assert.SetEqual(new[] { "a", "b", "c" }, new[] { "c", "a", "b" });

        var ex = Assert.Throws<AssertionException>(
            () => Assert.SetEqual(new[] { "a", "b" }, new[] { "a", "z" }));

        Assert.Contains(ex.Message, "Missing");
        Assert.Contains(ex.Message, "\"b\"");
        Assert.Contains(ex.Message, "Unexpected");
        Assert.Contains(ex.Message, "\"z\"");
    }

    [Test]
    public void Throws_reports_the_wrong_exception_type()
    {
        var ex = Assert.Throws<AssertionException>(
            () => Assert.Throws<InvalidOperationException>(() => throw new FormatException("boom")));

        Assert.Contains(ex.Message, "Expected InvalidOperationException but got FormatException");
    }

    [Test]
    public void Switch_shaped_arguments_are_refused_rather_than_used_as_filters()
    {
        Assert.True(TestRunner.LooksLikeSwitch("-v"));
        Assert.True(TestRunner.LooksLikeSwitch("--no-build"));
        Assert.False(TestRunner.LooksLikeSwitch("Vdf"));
        Assert.False(TestRunner.LooksLikeSwitch("HarnessTests.Passing_assertions_do_not_throw"));
    }

    [Test]
    public void TempDirectory_creates_and_cleans_up()
    {
        string path;
        using (var temp = new TempDirectory("harness"))
        {
            path = temp.Path;
            Assert.True(Directory.Exists(path));

            temp.WriteFile(@"nested\deep\file.txt", "contents");
            Assert.True(File.Exists(temp.Combine(@"nested\deep\file.txt")));

            temp.WriteBytes(@"sized\blob.bin", 4096);
            Assert.Equal(4096L, new FileInfo(temp.Combine(@"sized\blob.bin")).Length);
        }

        Assert.False(Directory.Exists(path), "TempDirectory must delete itself on dispose");
    }
}
