using System.Globalization;
using System.Windows.Data;

namespace SteamToolkit.Shared.Converters;

/// <summary>
/// Converts a byte count (long) into a human-readable string like "12.3 GB".
/// </summary>
public sealed class BytesToHumanReadableConverter : IValueConverter
{
    private static readonly string[] Units = { "B", "KB", "MB", "GB", "TB", "PB" };

    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        long bytes = value switch
        {
            long l => l,
            int i => i,
            double d => (long)d,
            ulong u => (long)u,
            _ => 0L
        };

        return FormatBytes(bytes);
    }

    public static string FormatBytes(long bytes)
    {
        if (bytes <= 0) return "0 B";

        double size = bytes;
        int unitIndex = 0;
        while (size >= 1024 && unitIndex < Units.Length - 1)
        {
            size /= 1024;
            unitIndex++;
        }

        return unitIndex == 0
            ? $"{size:0} {Units[unitIndex]}"
            : $"{size:0.#} {Units[unitIndex]}";
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
        => throw new NotSupportedException();
}
