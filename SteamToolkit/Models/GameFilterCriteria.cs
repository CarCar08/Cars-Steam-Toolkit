namespace SteamToolkit.Models;

public enum GameStatusFilter
{
    All,
    Installed,
    Downloading,
    Incomplete
}

public enum GamePlayedFilter
{
    All,
    Never,
    Last7Days,
    Last30Days,
    LastYear,
    OverAYearAgo
}

public enum GameSizeFilter
{
    All,
    Over50Gb,
    Between10And50Gb,
    Under10Gb
}

/// <summary>
/// The Games Library filter state.
///
/// <para>Deliberately a plain record with no WPF dependency, so the whole filter matrix can be
/// unit-tested directly - no Dispatcher, no ICollectionView, no window. The view model holds one
/// of these and <c>FilterGame</c> is a single call to <see cref="Matches"/>.</para>
/// </summary>
public sealed record GameFilterCriteria
{
    private const long Gigabyte = 1024L * 1024 * 1024;

    public static GameFilterCriteria None { get; } = new();

    /// <summary>Free-text match against the game name. Null or blank matches everything.</summary>
    public string? SearchText { get; init; }

    /// <summary>Exact library root path. Null matches every library.</summary>
    public string? LibraryPath { get; init; }

    /// <summary>Drive label such as "C:". Null matches every drive.</summary>
    public string? DriveLabel { get; init; }

    public GameStatusFilter Status { get; init; } = GameStatusFilter.All;

    public GamePlayedFilter Played { get; init; } = GamePlayedFilter.All;

    public GameSizeFilter Size { get; init; } = GameSizeFilter.All;

    /// <summary>How many dimensions are narrowing the list. Drives the "Clear filters (N)" affordance.</summary>
    public int ActiveCount
    {
        get
        {
            var count = 0;
            if (!string.IsNullOrWhiteSpace(SearchText)) count++;
            if (LibraryPath is not null) count++;
            if (DriveLabel is not null) count++;
            if (Status != GameStatusFilter.All) count++;
            if (Played != GamePlayedFilter.All) count++;
            if (Size != GameSizeFilter.All) count++;
            return count;
        }
    }

    public bool IsActive => ActiveCount > 0;

    /// <summary>
    /// True when the game passes every active filter.
    /// <paramref name="now"/> is injected rather than read from the clock so the played-activity
    /// bands are deterministic under test.
    /// </summary>
    public bool Matches(InstalledGame game, DateTime now)
    {
        ArgumentNullException.ThrowIfNull(game);

        if (!string.IsNullOrWhiteSpace(SearchText)
            && !game.Name.Contains(SearchText.Trim(), StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        if (LibraryPath is not null
            && !string.Equals(game.LibraryPath, LibraryPath, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        if (DriveLabel is not null
            && !string.Equals(game.DriveLabel, DriveLabel, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        if (!MatchesStatus(game)) return false;
        if (!MatchesPlayed(game, now)) return false;
        if (!MatchesSize(game)) return false;

        return true;
    }

    public bool Matches(InstalledGame game) => Matches(game, DateTime.Now);

    private bool MatchesStatus(InstalledGame game) => Status switch
    {
        GameStatusFilter.Installed => game.IsFullyInstalled,
        GameStatusFilter.Downloading => game.IsDownloading,
        GameStatusFilter.Incomplete => !game.IsFullyInstalled && !game.IsDownloading,
        _ => true
    };

    private bool MatchesPlayed(InstalledGame game, DateTime now)
    {
        if (Played == GamePlayedFilter.All) return true;

        if (game.LastPlayed is not { } lastPlayed)
        {
            // A game that has never been played only belongs in the "Never" band.
            return Played == GamePlayedFilter.Never;
        }

        if (Played == GamePlayedFilter.Never) return false;

        var age = now - lastPlayed;

        return Played switch
        {
            GamePlayedFilter.Last7Days => age <= TimeSpan.FromDays(7),
            GamePlayedFilter.Last30Days => age <= TimeSpan.FromDays(30),
            GamePlayedFilter.LastYear => age <= TimeSpan.FromDays(365),
            GamePlayedFilter.OverAYearAgo => age > TimeSpan.FromDays(365),
            _ => true
        };
    }

    private bool MatchesSize(InstalledGame game) => Size switch
    {
        GameSizeFilter.Over50Gb => game.SizeOnDisk > 50 * Gigabyte,
        GameSizeFilter.Between10And50Gb => game.SizeOnDisk >= 10 * Gigabyte && game.SizeOnDisk <= 50 * Gigabyte,
        GameSizeFilter.Under10Gb => game.SizeOnDisk < 10 * Gigabyte,
        _ => true
    };

    /// <summary>Human-readable label for a filter option, used to build the dropdowns.</summary>
    public static string LabelFor(GameStatusFilter value) => value switch
    {
        GameStatusFilter.Installed => "Installed",
        GameStatusFilter.Downloading => "Downloading",
        GameStatusFilter.Incomplete => "Incomplete",
        _ => "Any status"
    };

    public static string LabelFor(GamePlayedFilter value) => value switch
    {
        GamePlayedFilter.Never => "Never played",
        GamePlayedFilter.Last7Days => "Played this week",
        GamePlayedFilter.Last30Days => "Played this month",
        GamePlayedFilter.LastYear => "Played this year",
        GamePlayedFilter.OverAYearAgo => "Not played in over a year",
        _ => "Any activity"
    };

    public static string LabelFor(GameSizeFilter value) => value switch
    {
        GameSizeFilter.Over50Gb => "Over 50 GB",
        GameSizeFilter.Between10And50Gb => "10 - 50 GB",
        GameSizeFilter.Under10Gb => "Under 10 GB",
        _ => "Any size"
    };
}
