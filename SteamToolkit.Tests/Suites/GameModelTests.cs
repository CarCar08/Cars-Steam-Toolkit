using SteamToolkit.Models;
using SteamToolkit.Tests.Framework;

namespace SteamToolkit.Tests.Suites;

[TestFixture(Name = "Installed game state")]
public sealed class GameModelTests
{
    private const long StateFullyInstalled = 4;

    private static InstalledGame Game(long stateFlags, long downloaded, long toDownload, string library = @"C:\Steam") =>
        new("440", "Team Fortress 2", "Team Fortress 2", 20_000_000_000, library, null, stateFlags, downloaded, toDownload);

    [Test]
    public static void Installed_game_with_a_recorded_past_download_is_complete()
    {
        // The shape that actually appears in real appmanifest files: Steam leaves
        // BytesToDownload holding the last download's size, with BytesDownloaded matching it.
        // Requiring BytesToDownload == 0 marked nearly every installed game "Incomplete".
        var game = Game(StateFullyInstalled, downloaded: 68_000_000_000, toDownload: 68_000_000_000);

        Assert.True(game.IsFullyInstalled, "a fully downloaded game must read as installed");
        Assert.False(game.IsDownloading);
        Assert.Equal("Installed", game.StatusDisplay);
    }

    [Test]
    public static void Installed_game_with_zeroed_counters_is_complete()
    {
        var game = Game(StateFullyInstalled, downloaded: 0, toDownload: 0);

        Assert.True(game.IsFullyInstalled);
        Assert.Equal("Installed", game.StatusDisplay);
    }

    [Test]
    public static void Partially_downloaded_game_reports_progress()
    {
        var game = Game(StateFullyInstalled, downloaded: 25_000_000_000, toDownload: 100_000_000_000);

        Assert.True(game.IsDownloading);
        Assert.False(game.IsFullyInstalled);
        Assert.Equal(0.25, game.DownloadProgress);
        Assert.Contains(game.StatusDisplay, "Downloading");
    }

    [Test]
    public static void Game_without_the_installed_flag_is_not_complete()
    {
        var game = Game(stateFlags: 2, downloaded: 0, toDownload: 0);

        Assert.False(game.IsFullyInstalled);
        Assert.Equal("Incomplete", game.StatusDisplay);
    }

    [Test]
    public static void Never_played_reads_as_never()
    {
        Assert.Equal("Never", Game(StateFullyInstalled, 0, 0).LastPlayedDisplay);
    }

    [Test]
    public static void Drive_label_is_upper_cased_regardless_of_source_casing()
    {
        // libraryfolders.vdf and the registry report paths in whatever casing they were written
        // with, so without normalising, one library shows "c:" and another "D:".
        Assert.Equal("C:", Game(StateFullyInstalled, 0, 0, @"c:\program files (x86)\steam").DriveLabel);
        Assert.Equal("D:", Game(StateFullyInstalled, 0, 0, @"D:\SteamLibrary").DriveLabel);
    }

    [Test]
    public static void Drive_usage_fractions_never_exceed_one()
    {
        var drive = new DriveUsageInfo("C:", SteamUsedBytes: 600, DriveTotalBytes: 1000, DriveFreeBytes: 300);

        Assert.Equal(0.6, drive.SteamUsedFraction);
        Assert.Equal(0.1, Math.Round(drive.OtherUsedFraction, 4));
        Assert.Equal(0.3, drive.FreeFraction);
    }

    [Test]
    public static void Drive_usage_handles_an_unreadable_drive()
    {
        var drive = new DriveUsageInfo("E:", SteamUsedBytes: 500, DriveTotalBytes: 0, DriveFreeBytes: 0);

        Assert.Equal(0d, drive.SteamUsedFraction);
        Assert.Equal(0d, drive.OtherUsedFraction);
        Assert.Equal(0d, drive.FreeFraction);
    }
}
