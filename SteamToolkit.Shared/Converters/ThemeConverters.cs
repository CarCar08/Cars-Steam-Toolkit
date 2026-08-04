using System.Globalization;
using System.Windows;
using System.Windows.Data;
using System.Windows.Media;

namespace SteamToolkit.Shared.Converters;

/// <summary>
/// Resolves a palette brush by key at conversion time.
/// <para>
/// A converter that returned a hardcoded <see cref="Brush"/> would freeze whatever colour was
/// current when it ran and never repaint on a theme change. Looking the key up against
/// <see cref="Application.Current"/> each time keeps converter-driven colours theme-aware.
/// </para>
/// </summary>
public static class PaletteLookup
{
    public static Brush Resolve(string key, Brush? fallback = null)
    {
        if (Application.Current?.TryFindResource(key) is Brush brush) return brush;
        return fallback ?? Brushes.Gray;
    }
}

/// <summary>Maps a boolean health state onto the success or danger brush.</summary>
public sealed class BoolToStatusBrushConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        PaletteLookup.Resolve(value is true ? "SuccessBrush" : "DangerBrush");

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}

/// <summary>Maps a boolean onto accent (true) or a muted text colour (false).</summary>
public sealed class BoolToAccentBrushConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        PaletteLookup.Resolve(value is true ? "AccentBrush" : "TextTertiaryBrush");

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}

/// <summary>
/// Inverts a boolean. Used with <see cref="BoolToVisibilityConverter"/> where a view needs the
/// opposite sense without a second property on the view model.
/// </summary>
public sealed class InverseBoolConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) => value is not true;

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) => value is not true;
}

/// <summary>Collapses an element when the bound string is null or blank.</summary>
public sealed class StringToVisibilityConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        string.IsNullOrWhiteSpace(value as string) ? Visibility.Collapsed : Visibility.Visible;

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}

/// <summary>Collapses an element when the bound collection is empty or null.</summary>
public sealed class CountToVisibilityConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        var count = value switch
        {
            int i => i,
            System.Collections.ICollection c => c.Count,
            System.Collections.IEnumerable e => e.Cast<object?>().Count(),
            _ => 0
        };

        var invert = string.Equals(parameter as string, "Invert", StringComparison.OrdinalIgnoreCase);
        var visible = invert ? count == 0 : count > 0;
        return visible ? Visibility.Visible : Visibility.Collapsed;
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}
