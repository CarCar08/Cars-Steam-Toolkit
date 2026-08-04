namespace SteamToolkit.Models;

/// <summary>
/// Aggregate Steam-tracked usage vs. total capacity for a single physical drive letter,
/// used to render the per-drive disk-usage bars on the Games Library page.
/// </summary>
public sealed record DriveUsageInfo(
    string DriveLabel,
    long SteamUsedBytes,
    long DriveTotalBytes,
    long DriveFreeBytes)
{
    public double SteamUsedFraction => DriveTotalBytes > 0 ? (double)SteamUsedBytes / DriveTotalBytes : 0;

    public double OtherUsedFraction
    {
        get
        {
            if (DriveTotalBytes <= 0) return 0;
            var otherUsed = DriveTotalBytes - DriveFreeBytes - SteamUsedBytes;
            return Math.Max(0, (double)otherUsed / DriveTotalBytes);
        }
    }
}
