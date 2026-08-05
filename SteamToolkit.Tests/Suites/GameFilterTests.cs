using SteamToolkit.Models;
using SteamToolkit.Tests.Framework;

namespace SteamToolkit.Tests.Suites;

/// <summary>
/// The filter matrix, exercised directly against the pure record - no Dispatcher, no
/// ICollectionView, no window. "Now" is injected so the played-activity bands are deterministic.
/// </summary>
[TestFixture(Name = "Games Library filters")]
public sealed class GameFilterTests
{
    private static readonly DateTime Now = new(2026, 8, 5, 12, 0, 0, DateTimeKind.Local);
    private const long Gb = 1024L * 1024 * 1024;

    private static InstalledGame Game(
        string name = "Apex Legends",
        long sizeBytes = 20 * Gb,
        string library = @"C:\Program Files (x86)\Steam",
        DateTime? lastPlayed = null,
        long stateFlags = 4,
        long downloaded = 0,
        long toDownload = 0) =>
        new("1172470", name, name, sizeBytes, library, lastPlayed, stateFlags, downloaded, toDownload);

    // ===================== search =====================

    [Test]
    public static void Search_is_case_insensitive_and_partial()
    {
        var filter = new GameFilterCriteria { SearchText = "apex" };

        Assert.True(filter.Matches(Game("Apex Legends"), Now));
        Assert.False(filter.Matches(Game("Team Fortress 2"), Now));
    }

    [Test]
    public static void Blank_search_matches_everything()
    {
        Assert.True(new GameFilterCriteria { SearchText = "   " }.Matches(Game(), Now));
        Assert.True(GameFilterCriteria.None.Matches(Game(), Now));
    }

    // ===================== library and drive =====================

    [Test]
    public static void Library_filter_matches_the_exact_root()
    {
        var filter = new GameFilterCriteria { LibraryPath = @"D:\SteamLibrary" };

        Assert.True(filter.Matches(Game(library: @"D:\SteamLibrary"), Now));
        Assert.True(filter.Matches(Game(library: @"d:\steamlibrary"), Now), "library comparison is case-insensitive");
        Assert.False(filter.Matches(Game(library: @"C:\Program Files (x86)\Steam"), Now));
    }

    [Test]
    public static void Drive_filter_matches_the_drive_label()
    {
        var filter = new GameFilterCriteria { DriveLabel = "D:" };

        Assert.True(filter.Matches(Game(library: @"D:\SteamLibrary"), Now));
        Assert.False(filter.Matches(Game(library: @"C:\Steam"), Now));
    }

    // ===================== status =====================

    [Test]
    public static void Status_filter_separates_installed_downloading_and_incomplete()
    {
        var installed = Game(stateFlags: 4, downloaded: 100, toDownload: 100);
        var downloading = Game(stateFlags: 4, downloaded: 25, toDownload: 100);
        var incomplete = Game(stateFlags: 2, downloaded: 0, toDownload: 0);

        var installedOnly = new GameFilterCriteria { Status = GameStatusFilter.Installed };
        Assert.True(installedOnly.Matches(installed, Now));
        Assert.False(installedOnly.Matches(downloading, Now));
        Assert.False(installedOnly.Matches(incomplete, Now));

        var downloadingOnly = new GameFilterCriteria { Status = GameStatusFilter.Downloading };
        Assert.True(downloadingOnly.Matches(downloading, Now));
        Assert.False(downloadingOnly.Matches(installed, Now));

        var incompleteOnly = new GameFilterCriteria { Status = GameStatusFilter.Incomplete };
        Assert.True(incompleteOnly.Matches(incomplete, Now));
        Assert.False(incompleteOnly.Matches(installed, Now));
        Assert.False(incompleteOnly.Matches(downloading, Now),
            "a downloading game is not also 'incomplete' - the bands must not overlap");
    }

    // ===================== played activity =====================

    [Test]
    public static void Never_played_band_only_matches_games_with_no_timestamp()
    {
        var filter = new GameFilterCriteria { Played = GamePlayedFilter.Never };

        Assert.True(filter.Matches(Game(lastPlayed: null), Now));
        Assert.False(filter.Matches(Game(lastPlayed: Now.AddDays(-2)), Now));
    }

    [Test]
    public static void A_never_played_game_is_excluded_from_every_dated_band()
    {
        var never = Game(lastPlayed: null);

        foreach (var band in new[]
        {
            GamePlayedFilter.Last7Days,
            GamePlayedFilter.Last30Days,
            GamePlayedFilter.LastYear,
            GamePlayedFilter.OverAYearAgo
        })
        {
            Assert.False(new GameFilterCriteria { Played = band }.Matches(never, Now),
                $"never-played must not appear under {band}");
        }
    }

    [Test]
    public static void Played_bands_use_the_injected_clock()
    {
        var threeDaysAgo = Game(lastPlayed: Now.AddDays(-3));
        var twentyDaysAgo = Game(lastPlayed: Now.AddDays(-20));
        var twoYearsAgo = Game(lastPlayed: Now.AddDays(-730));

        Assert.True(new GameFilterCriteria { Played = GamePlayedFilter.Last7Days }.Matches(threeDaysAgo, Now));
        Assert.False(new GameFilterCriteria { Played = GamePlayedFilter.Last7Days }.Matches(twentyDaysAgo, Now));

        Assert.True(new GameFilterCriteria { Played = GamePlayedFilter.Last30Days }.Matches(twentyDaysAgo, Now));
        Assert.True(new GameFilterCriteria { Played = GamePlayedFilter.Last30Days }.Matches(threeDaysAgo, Now),
            "the 30-day band includes anything inside 7 days");

        Assert.True(new GameFilterCriteria { Played = GamePlayedFilter.OverAYearAgo }.Matches(twoYearsAgo, Now));
        Assert.False(new GameFilterCriteria { Played = GamePlayedFilter.OverAYearAgo }.Matches(twentyDaysAgo, Now));
    }

    // ===================== size bands =====================

    [Test]
    public static void Size_bands_meet_exactly_at_their_boundaries()
    {
        var over = new GameFilterCriteria { Size = GameSizeFilter.Over50Gb };
        var mid = new GameFilterCriteria { Size = GameSizeFilter.Between10And50Gb };
        var under = new GameFilterCriteria { Size = GameSizeFilter.Under10Gb };

        // Exactly 10 GB and exactly 50 GB both belong to the middle band, so no game can fall
        // through a gap between bands.
        Assert.True(mid.Matches(Game(sizeBytes: 10 * Gb), Now));
        Assert.True(mid.Matches(Game(sizeBytes: 50 * Gb), Now));

        Assert.False(under.Matches(Game(sizeBytes: 10 * Gb), Now));
        Assert.False(over.Matches(Game(sizeBytes: 50 * Gb), Now));

        Assert.True(under.Matches(Game(sizeBytes: (10 * Gb) - 1), Now));
        Assert.True(over.Matches(Game(sizeBytes: (50 * Gb) + 1), Now));
    }

    [Test]
    public static void Every_game_falls_into_exactly_one_size_band()
    {
        foreach (var size in new[] { 0L, 1L, 5 * Gb, 10 * Gb, 30 * Gb, 50 * Gb, 120 * Gb })
        {
            var game = Game(sizeBytes: size);

            var matches = new[] { GameSizeFilter.Over50Gb, GameSizeFilter.Between10And50Gb, GameSizeFilter.Under10Gb }
                .Count(band => new GameFilterCriteria { Size = band }.Matches(game, Now));

            Assert.Equal(1, matches, $"a {size} byte game matched {matches} bands");
        }
    }

    // ===================== composition =====================

    [Test]
    public static void Filters_compose_with_and_semantics()
    {
        var filter = new GameFilterCriteria
        {
            DriveLabel = "C:",
            Status = GameStatusFilter.Installed,
            Size = GameSizeFilter.Over50Gb
        };

        var match = Game(library: @"C:\Steam", sizeBytes: 80 * Gb, stateFlags: 4);
        Assert.True(filter.Matches(match, Now));

        // Each single mismatch must reject on its own.
        Assert.False(filter.Matches(Game(library: @"D:\SteamLibrary", sizeBytes: 80 * Gb), Now));
        Assert.False(filter.Matches(Game(library: @"C:\Steam", sizeBytes: 20 * Gb), Now));
        Assert.False(filter.Matches(Game(library: @"C:\Steam", sizeBytes: 80 * Gb, stateFlags: 2), Now));
    }

    // ===================== active count =====================

    [Test]
    public static void Active_count_reflects_only_narrowing_dimensions()
    {
        Assert.Equal(0, GameFilterCriteria.None.ActiveCount);
        Assert.False(GameFilterCriteria.None.IsActive);

        Assert.Equal(0, new GameFilterCriteria { SearchText = "  " }.ActiveCount, "blank search is not a filter");

        var three = new GameFilterCriteria
        {
            SearchText = "apex",
            DriveLabel = "C:",
            Status = GameStatusFilter.Installed
        };

        Assert.Equal(3, three.ActiveCount);
        Assert.True(three.IsActive);
    }

    [Test]
    public static void Option_labels_are_human_readable()
    {
        Assert.Equal("Any status", GameFilterCriteria.LabelFor(GameStatusFilter.All));
        Assert.Equal("Never played", GameFilterCriteria.LabelFor(GamePlayedFilter.Never));
        Assert.Equal("Over 50 GB", GameFilterCriteria.LabelFor(GameSizeFilter.Over50Gb));
    }

    // ===================== sort keys =====================

    [Test]
    public static void Sort_keys_avoid_sorting_formatted_strings()
    {
        var never = Game(lastPlayed: null);
        var recent = Game(lastPlayed: Now.AddDays(-1));

        Assert.Equal(DateTime.MinValue, never.LastPlayedSortKey, "never-played sorts last, not as text");
        Assert.True(recent.LastPlayedSortKey > never.LastPlayedSortKey);

        var downloading = Game(stateFlags: 4, downloaded: 1, toDownload: 100);
        var incomplete = Game(stateFlags: 2);
        var installed = Game(stateFlags: 4);

        Assert.True(downloading.StatusRank < incomplete.StatusRank);
        Assert.True(incomplete.StatusRank < installed.StatusRank);
    }
}
