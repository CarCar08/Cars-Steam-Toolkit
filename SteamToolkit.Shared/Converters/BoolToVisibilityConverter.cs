using System.Globalization;
using System.Windows;
using System.Windows.Data;

namespace SteamToolkit.Shared.Converters;

/// <summary>
/// Converts a bool to Visibility. Pass "Invert" as ConverterParameter to flip the mapping,
/// and/or use "Collapse" (default) vs "Hidden" behavior is fixed to Collapsed for false.
/// </summary>
public sealed class BoolToVisibilityConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        bool flag = value is bool b && b;
        if (parameter is string s && s.Equals("Invert", StringComparison.OrdinalIgnoreCase))
        {
            flag = !flag;
        }
        return flag ? Visibility.Visible : Visibility.Collapsed;
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        bool isVisible = value is Visibility v && v == Visibility.Visible;
        if (parameter is string s && s.Equals("Invert", StringComparison.OrdinalIgnoreCase))
        {
            isVisible = !isVisible;
        }
        return isVisible;
    }
}
