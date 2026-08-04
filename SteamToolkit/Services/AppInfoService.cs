using System.Diagnostics;
using System.IO;

namespace SteamToolkit.Services;

/// <summary>
/// Static version/build info for the About card. Single-file publish makes
/// Assembly.Location empty, so every lookup resolves off Environment.ProcessPath instead.
/// </summary>
public sealed class AppInfoService
{
    public string GetVersion()
    {
        try
        {
            var path = Environment.ProcessPath;
            if (string.IsNullOrEmpty(path)) return "Unknown";

            var info = FileVersionInfo.GetVersionInfo(path);
            return info.ProductVersion ?? info.FileVersion ?? "Unknown";
        }
        catch
        {
            return "Unknown";
        }
    }

    public string GetInstallPath()
    {
        try
        {
            var path = Environment.ProcessPath;
            return string.IsNullOrEmpty(path) ? "Unknown" : (Path.GetDirectoryName(path) ?? "Unknown");
        }
        catch
        {
            return "Unknown";
        }
    }

    public DateTime? GetBuildDate()
    {
        try
        {
            var path = Environment.ProcessPath;
            if (string.IsNullOrEmpty(path) || !File.Exists(path)) return null;
            return File.GetLastWriteTime(path);
        }
        catch
        {
            return null;
        }
    }
}
