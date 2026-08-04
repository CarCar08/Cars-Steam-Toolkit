namespace SteamToolkit.Models;

public enum LogLevel
{
    Info,
    Success,
    Warning,
    Error
}

public sealed record LogEntry(DateTime Timestamp, string Message, LogLevel Level)
{
    public string DisplayText => $"[{Timestamp:HH:mm:ss}] {Message}";
}
