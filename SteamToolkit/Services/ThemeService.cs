using System.Windows;

namespace SteamToolkit.Services;

public enum AppTheme
{
    Dark,
    Light,
    System
}

/// <summary>
/// Swaps which color ResourceDictionary (SteamDarkTheme.xaml / SteamLightTheme.xaml) is
/// merged into Application.Resources at index 0, and raises ThemeApplied so window chrome
/// (the DWM dark-titlebar flag) can follow along. "System" is resolved once per call from
/// the Personalize registry key - no live OS-theme-change listener in v1.
/// </summary>
public sealed class ThemeService
{
    private const string DarkThemeUri = "pack://application:,,,/SteamToolkit.Shared;component/Themes/SteamDarkTheme.xaml";
    private const string LightThemeUri = "pack://application:,,,/SteamToolkit.Shared;component/Themes/SteamLightTheme.xaml";

    public event Action<AppTheme>? ThemeApplied;

    public AppTheme CurrentResolvedTheme { get; private set; } = AppTheme.Dark;

    public AppTheme ApplyTheme(AppTheme theme)
    {
        var resolved = theme == AppTheme.System ? ResolveSystemTheme() : theme;
        CurrentResolvedTheme = resolved;

        var app = Application.Current;
        if (app is not null)
        {
            var dictUri = resolved == AppTheme.Light ? LightThemeUri : DarkThemeUri;
            var newDict = new ResourceDictionary { Source = new Uri(dictUri, UriKind.Absolute) };

            var merged = app.Resources.MergedDictionaries;
            if (merged.Count > 0)
            {
                merged[0] = newDict;
            }
            else
            {
                merged.Add(newDict);
            }
        }

        ThemeApplied?.Invoke(resolved);
        return resolved;
    }

    public static AppTheme ResolveSystemTheme()
    {
        try
        {
            using var key = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(
                @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
            if (key?.GetValue("AppsUseLightTheme") is int value)
            {
                return value == 0 ? AppTheme.Dark : AppTheme.Light;
            }
        }
        catch
        {
            // Fall through to the safe default.
        }

        return AppTheme.Dark;
    }
}
