using System.Diagnostics;
using System.IO;
using SteamToolkit.Steam;
using SteamToolkit.Tests.Framework;

namespace SteamToolkit.Tests.Suites;

/// <summary>
/// Cache cleaning around folder links.
///
/// <para>Up to 2.6.0 the walk followed junctions and symbolic links, so a linked folder inside a
/// cache had its <em>target's</em> files deleted, and a link back to a parent made the walk
/// endless. Junctions are made with <c>mklink /J</c>, which needs no administrator rights.</para>
/// </summary>
[TestFixture(Name = "Cache cleaning and links")]
public sealed class DiskReclamationTests : IDisposable
{
    private readonly TempDirectory _temp = new("disk");
    private readonly List<string> _links = new();

    public void Dispose()
    {
        // Links first: TempDirectory's own clean-up walks into them otherwise.
        foreach (var link in _links)
        {
            try { Directory.Delete(link); } catch { }
        }

        _temp.Dispose();
    }

    private DiskReclamationService NewService()
    {
        var paths = new FakeSteamPaths(_temp.Combine("steam"));
        return new DiskReclamationService(paths, new GamesLibraryService(paths));
    }

    private CacheTarget Target(string relative) =>
        new("test", "Test cache", string.Empty, _temp.CreateDir(relative), RiskTier.Safe);

    [Test]
    public void Cleaning_leaves_a_linked_folder_and_its_target_alone()
    {
        var target = Target(@"steam\cache");
        _temp.WriteBytes(@"steam\cache\stale.bin", 100);
        var precious = _temp.WriteBytes(@"elsewhere\precious.bin", 100);
        var link = Junction(@"steam\cache\linked", "elsewhere");

        var result = NewService().CleanAsync([target]).GetAwaiter().GetResult();

        Assert.False(File.Exists(_temp.Combine(@"steam\cache\stale.bin")), "the cache itself is cleared");
        Assert.True(File.Exists(precious), "a file behind a link must never be deleted");
        Assert.True(Directory.Exists(link), "the link itself is left in place");
        Assert.Equal(1, result.FilesDeleted);
        Assert.True(result.Problems.Any(p => p.Contains("linked", StringComparison.Ordinal)), "the skipped link is reported");
    }

    [Test]
    public void Measuring_counts_nothing_behind_a_link()
    {
        var target = Target(@"steam\cache");
        _temp.WriteBytes(@"steam\cache\own.bin", 100);
        _temp.WriteBytes(@"elsewhere\big.bin", 5000);
        Junction(@"steam\cache\linked", "elsewhere");

        var size = NewService().MeasureAsync(target).GetAwaiter().GetResult();

        Assert.Equal(100L, size.Bytes);
        Assert.Equal(1, size.FileCount);
    }

    [Test]
    public void A_link_back_to_a_parent_does_not_loop()
    {
        var target = Target(@"steam\cache");
        _temp.WriteBytes(@"steam\cache\own.bin", 10);
        Junction(@"steam\cache\loop", @"steam\cache");

        var size = NewService().MeasureAsync(target).GetAwaiter().GetResult();

        Assert.Equal(1, size.FileCount);
    }

    [Test]
    public void Empty_folder_removal_stays_out_of_linked_folders()
    {
        var target = Target(@"steam\cache");
        var emptyBehindLink = _temp.CreateDir(@"elsewhere\empty");
        Junction(@"steam\cache\linked", "elsewhere");

        NewService().CleanAsync([target]).GetAwaiter().GetResult();

        Assert.True(Directory.Exists(emptyBehindLink), "folders behind a link belong to whatever the link points at");
    }

    private string Junction(string relativeLink, string relativeTarget)
    {
        var link = _temp.Combine(relativeLink);
        var target = _temp.Combine(relativeTarget);
        Directory.CreateDirectory(target);

        var info = new ProcessStartInfo("cmd.exe", $"/c mklink /J \"{link}\" \"{target}\"")
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        };

        using (var process = Process.Start(info)!)
        {
            process.WaitForExit(10_000);
        }

        if (!Directory.Exists(link)) throw new InvalidOperationException($"Could not create the junction {link}.");

        _links.Add(link);
        return link;
    }
}
