using System.Windows;
using Microsoft.Win32;

namespace SteamToolkit.Shared.Theming;

/// <summary>
/// Swaps the active colour palette at runtime.
///
/// <para><b>Why V1's light mode did nothing.</b> <c>Controls.xaml</c> merged the dark palette
/// as its own nested dictionary, and <c>App.xaml</c> merged
/// <c>[0] = palette, [1] = Controls</c>. WPF resolves merged dictionaries in <b>reverse</b>
/// order, so every brush lookup found Controls.xaml's private dark copy first and index 0 was
/// never consulted. Replacing index 0 - which is exactly what the old service did - could not
/// possibly have had any effect.</para>
///
/// <para><b>The fix, in two parts.</b> No dictionary under <c>Themes/</c> merges a palette any
/// more (guard-tested), and this service finds the palette by its <c>Source</c> URI rather
/// than assuming a position. Reordering <c>App.xaml</c> can no longer silently break theming
/// or wipe out the control styles.</para>
/// </summary>
public sealed class ThemeService : IDisposable
{
    private const string DarkPaletteUri = "pack://application:,,,/SteamToolkit.Shared;component/Themes/Palette.Dark.xaml";
    private const string LightPaletteUri = "pack://application:,,,/SteamToolkit.Shared;component/Themes/Palette.Light.xaml";

    /// <summary>Marker that identifies a palette dictionary by its source path.</summary>
    private const string PaletteMarker = "Palette.";

    private const string PersonalizeKey = @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize";

    private bool _listeningForSystemChanges;
    private bool _disposed;

    /// <summary>Raised after a theme is applied, with the <em>resolved</em> theme (never <see cref="AppTheme.System"/>).</summary>
    public event Action<AppTheme>? ThemeApplied;

    /// <summary>What the user picked, which may be <see cref="AppTheme.System"/>.</summary>
    public AppTheme Preference { get; private set; } = AppTheme.Dark;

    /// <summary>What is actually on screen right now.</summary>
    public AppTheme ResolvedTheme { get; private set; } = AppTheme.Dark;

    /// <summary>Applies a theme preference and returns the theme that was actually resolved.</summary>
    public AppTheme ApplyTheme(AppTheme preference)
    {
        Preference = preference;
        var resolved = preference == AppTheme.System ? ResolveSystemTheme() : preference;
        ResolvedTheme = resolved;

        SwapPalette(resolved);
        UpdateSystemChangeSubscription(preference);

        ThemeApplied?.Invoke(resolved);
        return resolved;
    }

    /// <summary>Re-resolves the current preference. Called when Windows reports a theme change.</summary>
    public void Reapply() => ApplyTheme(Preference);

    private static void SwapPalette(AppTheme resolved)
    {
        var app = Application.Current;
        if (app is null) return;

        var uri = new Uri(resolved == AppTheme.Light ? LightPaletteUri : DarkPaletteUri, UriKind.Absolute);
        var merged = app.Resources.MergedDictionaries;

        // Already showing this palette? Swapping anyway would needlessly invalidate every
        // DynamicResource in the visual tree.
        var existingIndex = FindPaletteIndex(merged);
        if (existingIndex >= 0 && merged[existingIndex].Source == uri) return;

        var replacement = new ResourceDictionary { Source = uri };

        if (existingIndex >= 0)
        {
            merged[existingIndex] = replacement;
        }
        else
        {
            // No palette present (a host that forgot to merge one). Insert first so the
            // control dictionaries layered above can still override individual keys.
            merged.Insert(0, replacement);
        }
    }

    private static int FindPaletteIndex(IList<ResourceDictionary> merged)
    {
        for (var i = 0; i < merged.Count; i++)
        {
            var source = merged[i].Source?.OriginalString;
            if (source is not null && source.Contains(PaletteMarker, StringComparison.OrdinalIgnoreCase))
            {
                return i;
            }
        }

        return -1;
    }

    /// <summary>
    /// Reads the Windows apps-theme preference. Any failure resolves to dark, which matches
    /// the app's default rather than flashing an unexpected light UI.
    /// </summary>
    public static AppTheme ResolveSystemTheme()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(PersonalizeKey);
            if (key?.GetValue("AppsUseLightTheme") is int value)
            {
                return value == 0 ? AppTheme.Dark : AppTheme.Light;
            }
        }
        catch (Exception ex) when (ex is System.Security.SecurityException or UnauthorizedAccessException or System.IO.IOException)
        {
            // Fall through to the safe default.
        }

        return AppTheme.Dark;
    }

    /// <summary>
    /// Subscribes to Windows theme changes only while "Follow Windows" is selected.
    /// V1 read the registry once per apply and never again, so switching Windows to light
    /// mode at sunset did nothing until the app was restarted.
    /// </summary>
    private void UpdateSystemChangeSubscription(AppTheme preference)
    {
        var shouldListen = preference == AppTheme.System;
        if (shouldListen == _listeningForSystemChanges) return;

        if (shouldListen)
        {
            SystemEvents.UserPreferenceChanged += OnUserPreferenceChanged;
            _listeningForSystemChanges = true;
        }
        else
        {
            SystemEvents.UserPreferenceChanged -= OnUserPreferenceChanged;
            _listeningForSystemChanges = false;
        }
    }

    private void OnUserPreferenceChanged(object sender, UserPreferenceChangedEventArgs e)
    {
        if (e.Category != UserPreferenceCategory.General) return;
        if (Preference != AppTheme.System) return;

        var resolved = ResolveSystemTheme();
        if (resolved == ResolvedTheme) return;

        // SystemEvents raises on its own thread; palette swaps must happen on the UI thread.
        var dispatcher = Application.Current?.Dispatcher;
        if (dispatcher is null) return;

        dispatcher.BeginInvoke(new Action(Reapply));
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;

        if (_listeningForSystemChanges)
        {
            SystemEvents.UserPreferenceChanged -= OnUserPreferenceChanged;
            _listeningForSystemChanges = false;
        }
    }
}
