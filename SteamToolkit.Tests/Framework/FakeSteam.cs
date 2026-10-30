using System.IO;
using SteamToolkit.Shared.Diagnostics;
using SteamToolkit.Steam;

namespace SteamToolkit.Tests.Framework;

/// <summary>
/// A pretend Steam for services that close and start it. It never touches a real process; it
/// only records what was asked, so a test can prove "closed once, started once".
/// </summary>
public sealed class FakeSteamSession : ISteamSession
{
    public FakeSteamSession(bool running) => IsRunning = running;

    public bool IsRunning { get; private set; }

    public int Stops { get; private set; }

    public int Starts { get; private set; }

    public string? LastStartArguments { get; private set; }

    public SteamStatus GetStatus() => IsRunning ? new SteamStatus(true, 4242) : SteamStatus.NotRunning;

    public Task<OpResult> StopAsync()
    {
        Stops++;
        IsRunning = false;
        return Task.FromResult(OpResult.Success("Steam stopped."));
    }

    public Task<OpResult> StartAsync(string extraArguments = "")
    {
        Starts++;
        LastStartArguments = extraArguments;
        IsRunning = true;
        return Task.FromResult(OpResult.Success("Steam started."));
    }
}

/// <summary>Points services at a Steam install laid out inside a temp folder.</summary>
public sealed class FakeSteamPaths : ISteamPathProvider
{
    public FakeSteamPaths(string installDir)
    {
        Current = new SteamPaths(installDir, Path.Combine(installDir, "steam.exe"), [installDir]);
    }

    public SteamPaths Current { get; }

    public SteamPaths Refresh() => Current;

    public IReadOnlyList<string> Diagnostics { get; } = Array.Empty<string>();
}
