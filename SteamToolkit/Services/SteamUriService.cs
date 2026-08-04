using System.Diagnostics;
using System.IO;

namespace SteamToolkit.Services;

/// <summary>
/// Thin wrapper around steam:// protocol launches and Explorer folder opens.
/// </summary>
public sealed class SteamUriService
{
    public void OpenStore() => OpenUri("steam://store");
    public void OpenLibrary() => OpenUri("steam://open/games");
    public void OpenFriends() => OpenUri("steam://open/friends");
    public void OpenScreenshots() => OpenUri("steam://open/screenshots");

    public void RunGame(string appId) => OpenUri($"steam://run/{appId}");
    public void ValidateGame(string appId) => OpenUri($"steam://validate/{appId}");
    public void UninstallGame(string appId) => OpenUri($"steam://uninstall/{appId}");

    public void OpenFolder(string folderPath)
    {
        if (string.IsNullOrWhiteSpace(folderPath) || !Directory.Exists(folderPath)) return;

        try
        {
            Process.Start(new ProcessStartInfo("explorer.exe", $"\"{folderPath}\"")
            {
                UseShellExecute = true
            });
        }
        catch
        {
            // Best-effort - opening Explorer should never crash the app.
        }
    }

    private static void OpenUri(string uri)
    {
        try
        {
            Process.Start(new ProcessStartInfo(uri) { UseShellExecute = true });
        }
        catch
        {
            // Best-effort - a missing steam:// handler should never crash the app.
        }
    }
}
