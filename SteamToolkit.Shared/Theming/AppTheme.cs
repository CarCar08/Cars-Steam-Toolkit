namespace SteamToolkit.Shared.Theming;

/// <summary>
/// The theme the user has chosen. <see cref="System"/> is a preference, not a value - it is
/// resolved to <see cref="Dark"/> or <see cref="Light"/> at apply time.
/// </summary>
public enum AppTheme
{
    Dark,
    Light,
    System
}
