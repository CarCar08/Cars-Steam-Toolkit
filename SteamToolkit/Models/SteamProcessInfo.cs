namespace SteamToolkit.Models;

public sealed record SteamProcessInfo(bool IsRunning, int? ProcessId)
{
    public string DisplayText => IsRunning ? $"Steam: Running (PID {ProcessId})" : "Steam: Not Running";
}
