using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using Microsoft.Win32;
using SteamToolkit.Shared.Diagnostics;

namespace SteamToolkit.Steam;

/// <summary>
/// Launches <c>steam://</c> URIs and opens folders in Explorer.
/// <para>
/// Every method in V1 returned <c>void</c> and swallowed its exceptions, while the calling view
/// model logged an unconditional green "Opened Steam Store." That meant a missing protocol
/// handler, or a folder that did not exist, produced a success message for an action that did
/// nothing at all. Everything here reports what actually happened.
/// </para>
/// </summary>
public sealed class SteamUriService
{
    private readonly IRegistryStore _registry;

    public SteamUriService(IRegistryStore registry)
    {
        _registry = registry;
    }

    /// <summary>True when Windows has a handler registered for <c>steam://</c>.</summary>
    public bool IsProtocolRegistered => _registry.KeyExists(RegistryHive.ClassesRoot, "steam");

    public OpResult OpenStore() => Open("steam://store", "the Steam store");

    public OpResult OpenLibrary() => Open("steam://open/games", "your Steam library");

    public OpResult OpenFriends() => Open("steam://open/friends", "your friends list");

    public OpResult OpenScreenshots() => Open("steam://open/screenshots", "the screenshot manager");

    public OpResult OpenDownloads() => Open("steam://open/downloads", "the downloads page");

    public OpResult OpenSettings() => Open("steam://open/settings", "Steam settings");

    public OpResult RunGame(string appId, string gameName) =>
        Open($"steam://run/{appId}", $"'{gameName}'");

    public OpResult ValidateGame(string appId, string gameName) =>
        Open($"steam://validate/{appId}", $"verification for '{gameName}'");

    public OpResult UninstallGame(string appId, string gameName) =>
        Open($"steam://uninstall/{appId}", $"Steam's uninstall prompt for '{gameName}'");

    public OpResult OpenStorePage(string appId, string gameName) =>
        Open($"steam://store/{appId}", $"the store page for '{gameName}'");

    /// <summary>Opens a folder in Explorer, reporting clearly when the folder is not there.</summary>
    public OpResult OpenFolder(string? folderPath, string description)
    {
        if (string.IsNullOrWhiteSpace(folderPath))
        {
            return OpResult.Failure($"Could not open {description}: no path is known for it.");
        }

        try
        {
            if (!Directory.Exists(folderPath))
            {
                return OpResult.Failure($"Could not open {description}: '{folderPath}' does not exist.");
            }

            using var started = Process.Start(new ProcessStartInfo("explorer.exe", $"\"{folderPath}\"")
            {
                UseShellExecute = true
            });

            return OpResult.Success($"Opened {description}.");
        }
        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException or IOException or UnauthorizedAccessException)
        {
            return OpResult.FromException(ex, $"Could not open {description}");
        }
    }

    /// <summary>Selects a specific file in Explorer rather than just opening its folder.</summary>
    public OpResult RevealFile(string? filePath, string description)
    {
        if (string.IsNullOrWhiteSpace(filePath) || !File.Exists(filePath))
        {
            return OpResult.Failure($"Could not show {description}: the file was not found.");
        }

        try
        {
            using var started = Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{filePath}\"")
            {
                UseShellExecute = true
            });

            return OpResult.Success($"Showed {description} in Explorer.");
        }
        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException)
        {
            return OpResult.FromException(ex, $"Could not show {description}");
        }
    }

    private OpResult Open(string uri, string description)
    {
        if (!IsProtocolRegistered)
        {
            return OpResult.Failure(
                $"Could not open {description}: Windows has no handler registered for steam:// links. Is Steam installed correctly?");
        }

        try
        {
            using var started = Process.Start(new ProcessStartInfo(uri) { UseShellExecute = true });
            return OpResult.Success($"Opened {description}.");
        }
        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException or FileNotFoundException)
        {
            return OpResult.FromException(ex, $"Could not open {description}");
        }
    }
}
