using System.Globalization;
using System.Windows.Data;

namespace SteamToolkit.Shared.Converters;

/// <summary>
/// Converts a 0..1 fraction into a pixel width against a total width supplied via
/// ConverterParameter (defaults to 200). Used to render simple two-segment usage bars
/// (a full-width track Border containing a narrower accent-colored Border) without pulling
/// in a charting dependency.
/// </summary>
public sealed class FractionToWidthConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        double fraction = value switch
        {
            double d => d,
            float f => f,
            _ => 0
        };

        double total = 200;
        if (parameter is string s && double.TryParse(s, NumberStyles.Any, CultureInfo.InvariantCulture, out var parsed))
        {
            total = parsed;
        }

        var width = fraction * total;
        if (double.IsNaN(width) || double.IsInfinity(width)) return 0d;
        return Math.Max(0, Math.Min(total, width));
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
        => throw new NotSupportedException();
}
