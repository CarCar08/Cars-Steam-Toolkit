using System.Globalization;
using System.Windows.Data;
using System.Windows.Media;
using SteamToolkit.Models;
using SteamToolkit.Shared.Converters;

namespace SteamToolkit.Converters;

/// <summary>
/// Colours a log line by severity.
/// <para>
/// Brushes are looked up from the palette at conversion time rather than captured once, so log
/// colours repaint correctly when the theme is switched.
/// </para>
/// </summary>
public sealed class LogLevelToBrushConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        var key = value switch
        {
            LogLevel.Success => "SuccessBrush",
            LogLevel.Warning => "WarningBrush",
            LogLevel.Error => "DangerBrush",
            _ => "TextSecondaryBrush"
        };

        return PaletteLookup.Resolve(key);
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}
