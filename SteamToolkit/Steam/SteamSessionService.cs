using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using SteamToolkit.Shared.Diagnostics;

namespace SteamToolkit.Steam;

/// <summary>Whether Steam is running, and under which process id.</summary>
public sealed record SteamStatus(bool IsRunning, int? ProcessId)
{
    public string DisplayText => IsRunning ? $"Steam: Running (PID {ProcessId})" : "Steam: Not running";

    public static SteamStatus NotRunning { get; } = new(false, null);
}

/// <summary>
/// Starting, stopping and restarting Steam.
/// <para>Fixes carried over from V1:</para>
/// <list type="bullet">
/// <item><b>Graceful shutdown.</b> V1 only ever called <c>Kill()</c>. Hard-killing Steam is
/// precisely what risks the config corruption the backup feature exists to mitigate. This
/// asks Steam to close via <c>steam.exe -shutdown</c> first and escalates only on timeout.</item>
/// <item><b>No handle leak.</b> V1 never disposed the <see cref="Process"/> objects returned by
/// <c>GetProcessesByName</c>, and polled every two seconds for the life of a tray app.</item>
/// <item><b>Real waits.</b> V1 slept a fixed 800 ms and hoped Steam had exited, which produced
/// "Steam is already running" errors on restart. This polls for actual exit.</item>
/// <item><b>Honest results.</b> Every method returns an <see cref="OpResult"/> instead of void,
/// so callers can no longer log success for something that failed.</item>
/// </list>
/// </summary>
public sealed class SteamSessionService
{
    /// <summary>Every process Steam leaves behind. Ordered children-first so the tree unwinds cleanly.</summary>
    private static readonly string[] SteamProcessNames =
    [
        "steamwebhelper",
        "GameOverlayUI",
        "steamerrorreporter",
        "steamerrorreporter64",
        "steamservice",
        "steam"
    ];

    private static readonly TimeSpan GracefulShutdownTimeout = TimeSpan.FromSeconds(12);
    private static readonly TimeSpan PostStopSettleDelay = TimeSpan.FromMilliseconds(400);

    private readonly ISteamPathProvider _paths;

    public SteamSessionService(ISteamPathProvider paths)
    {
        _paths = paths;
    }

    /// <summary>Non-fatal problems, e.g. a process that needs elevation to stop.</summary>
    public event Action<string>? Warning;

    /// <summary>Current status. Cheap enough to poll, and disposes every handle it opens.</summary>
    public SteamStatus GetStatus()
    {
        try
        {
            var processes = Process.GetProcessesByName("steam");
            try
            {
                if (processes.Length == 0) return SteamStatus.NotRunning;

                // Lowest pid is the parent client rather than a helper respawn.
                var main = processes.OrderBy(p => SafeStartTime(p)).First();
                return new SteamStatus(true, SafeId(main));
            }
            finally
            {
                foreach (var process in processes) process.Dispose();
            }
        }
        catch (Exception ex) when (ex is InvalidOperationException or Win32Exception)
        {
            Warning?.Invoke($"Could not read Steam's process status: {ex.Message}");
            return SteamStatus.NotRunning;
        }
    }

    public async Task<OpResult> StartAsync(string extraArguments = "")
    {
        if (GetStatus().IsRunning) return OpResult.NoOp("Steam is already running.");

        return await LaunchAsync(extraArguments).ConfigureAwait(false);
    }

    /// <summary>
    /// Asks Steam to shut down cleanly, escalating to a kill only if it does not exit in time.
    /// </summary>
    public async Task<OpResult> StopAsync()
    {
        if (!GetStatus().IsRunning && !AnySteamProcessAlive())
        {
            return OpResult.NoOp("Steam was not running.");
        }

        var exePath = _paths.Current.ExePath;
        var requestedGracefully = false;

        if (exePath is not null)
        {
            try
            {
                using var shutdown = Process.Start(new ProcessStartInfo(exePath, "-shutdown") { UseShellExecute = true });
                requestedGracefully = shutdown is not null;
            }
            catch (Exception ex) when (ex is Win32Exception or InvalidOperationException or FileNotFoundException)
            {
                Warning?.Invoke($"Could not ask Steam to close cleanly ({ex.Message}); falling back to ending the process.");
            }
        }

        if (requestedGracefully && await WaitForExitAsync(GracefulShutdownTimeout).ConfigureAwait(false))
        {
            await Task.Delay(PostStopSettleDelay).ConfigureAwait(false);
            return OpResult.Success("Steam closed cleanly.");
        }

        if (requestedGracefully)
        {
            Warning?.Invoke($"Steam did not close within {GracefulShutdownTimeout.TotalSeconds:F0}s; ending the remaining processes.");
        }

        var killed = await Task.Run(KillRemaining).ConfigureAwait(false);
        await Task.Delay(PostStopSettleDelay).ConfigureAwait(false);

        if (AnySteamProcessAlive())
        {
            return OpResult.Failure("Some Steam processes are still running and could not be ended. They may require administrator rights.");
        }

        return killed == 0
            ? OpResult.Success("Steam closed cleanly.")
            : OpResult.Success($"Steam stopped ({killed} process(es) ended).");
    }

    public async Task<OpResult> RestartAsync(string extraArguments = "")
    {
        var stop = await StopAsync().ConfigureAwait(false);
        if (!stop.Ok) return stop;

        var start = await LaunchAsync(extraArguments).ConfigureAwait(false);
        if (!start.Ok) return start;

        return OpResult.Success(string.IsNullOrWhiteSpace(extraArguments)
            ? "Steam restarted."
            : $"Steam restarted with '{extraArguments.Trim()}'.");
    }

    /// <summary>
    /// Ends only <c>steamwebhelper</c>. Steam respawns it, which fixes a hung store, library or
    /// friends view without a full restart.
    /// </summary>
    public async Task<OpResult> RestartWebHelperAsync()
    {
        if (!GetStatus().IsRunning) return OpResult.Failure("Steam is not running, so there is no web helper to restart.");

        var ended = await Task.Run(() => KillByName("steamwebhelper")).ConfigureAwait(false);

        return ended == 0
            ? OpResult.NoOp("No steamwebhelper processes were running.")
            : OpResult.Success($"Ended {ended} steamwebhelper process(es). Steam will restart them automatically.");
    }

    /// <summary>Relaunches Steam elevated. Declining the UAC prompt is reported, not thrown.</summary>
    public async Task<OpResult> RestartAsAdminAsync(string extraArguments = "")
    {
        var stop = await StopAsync().ConfigureAwait(false);
        if (!stop.Ok) return stop;

        var exePath = _paths.Current.ExePath;
        if (exePath is null) return OpResult.Failure("Steam was not found, so it cannot be restarted.");

        try
        {
            var info = new ProcessStartInfo(exePath)
            {
                UseShellExecute = true,
                Verb = "runas",
                Arguments = extraArguments.Trim()
            };

            using var started = await Task.Run(() => Process.Start(info)).ConfigureAwait(false);
            return started is null
                ? OpResult.Failure("Windows did not start Steam as administrator.")
                : OpResult.Success("Steam restarted as administrator.");
        }
        catch (Win32Exception ex) when (ex.NativeErrorCode == 1223)
        {
            // ERROR_CANCELLED - the user dismissed the UAC prompt. Not a failure of ours.
            return OpResult.NoOp("Administrator restart cancelled at the Windows prompt. Steam is stopped.");
        }
        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException or FileNotFoundException)
        {
            return OpResult.FromException(ex, "Could not restart Steam as administrator");
        }
    }

    /// <summary>Runs Steam's own client-file verification. Steam starts itself as part of this.</summary>
    public async Task<OpResult> VerifyClientFilesAsync()
    {
        var exePath = _paths.Current.ExePath;
        if (exePath is null) return OpResult.Failure("Steam was not found, so its files cannot be verified.");

        try
        {
            using var started = await Task.Run(
                () => Process.Start(new ProcessStartInfo(exePath, "-verify") { UseShellExecute = true })).ConfigureAwait(false);

            return started is null
                ? OpResult.Failure("Windows did not start Steam's verification.")
                : OpResult.Success("Steam client verification started. Steam will show its own progress window.");
        }
        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException or FileNotFoundException)
        {
            return OpResult.FromException(ex, "Could not start Steam's verification");
        }
    }

    private async Task<OpResult> LaunchAsync(string extraArguments)
    {
        var exePath = _paths.Current.ExePath;
        if (exePath is null) return OpResult.Failure("Steam was not found on this computer.");

        var arguments = extraArguments.Trim();

        try
        {
            using var started = await Task.Run(
                () => Process.Start(new ProcessStartInfo(exePath, arguments) { UseShellExecute = true })).ConfigureAwait(false);

            if (started is null) return OpResult.Failure("Windows did not start Steam.");

            return OpResult.Success(arguments.Length == 0
                ? "Steam started."
                : $"Steam started with '{arguments}'.");
        }
        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException or FileNotFoundException)
        {
            return OpResult.FromException(ex, "Could not start Steam");
        }
    }

    /// <summary>Polls until every Steam process has exited, or the timeout elapses.</summary>
    private async Task<bool> WaitForExitAsync(TimeSpan timeout)
    {
        var deadline = DateTime.UtcNow + timeout;

        while (DateTime.UtcNow < deadline)
        {
            if (!AnySteamProcessAlive()) return true;
            await Task.Delay(250).ConfigureAwait(false);
        }

        return !AnySteamProcessAlive();
    }

    private static bool AnySteamProcessAlive()
    {
        foreach (var name in SteamProcessNames)
        {
            var processes = Process.GetProcessesByName(name);
            try
            {
                if (processes.Length > 0) return true;
            }
            finally
            {
                foreach (var process in processes) process.Dispose();
            }
        }

        return false;
    }

    private int KillRemaining()
    {
        var total = 0;
        foreach (var name in SteamProcessNames)
        {
            total += KillByName(name);
        }

        return total;
    }

    private int KillByName(string processName)
    {
        var ended = 0;
        var processes = Process.GetProcessesByName(processName);

        try
        {
            foreach (var process in processes)
            {
                try
                {
                    process.Kill(entireProcessTree: false);
                    process.WaitForExit(3000);
                    ended++;
                }
                catch (Exception ex) when (ex is Win32Exception or InvalidOperationException or NotSupportedException)
                {
                    // steamservice.exe typically needs elevation. Warn and keep going rather
                    // than aborting the rest of the shutdown sequence, as V1 could.
                    Warning?.Invoke($"Could not end {processName}.exe: {ex.Message}");
                }
            }
        }
        finally
        {
            foreach (var process in processes) process.Dispose();
        }

        return ended;
    }

    private static DateTime SafeStartTime(Process process)
    {
        try { return process.StartTime; }
        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException or NotSupportedException) { return DateTime.MaxValue; }
    }

    private static int? SafeId(Process process)
    {
        try { return process.Id; }
        catch (Exception ex) when (ex is InvalidOperationException or NotSupportedException) { return null; }
    }
}
