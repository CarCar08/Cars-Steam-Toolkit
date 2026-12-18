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
/// The part of <see cref="SteamSessionService"/> that backups and config edits depend on, so the
/// test suite can stand in for a real Steam.
/// </summary>
public interface ISteamSession
{
    SteamStatus GetStatus();

    Task<OpResult> StopAsync();

    Task<OpResult> StartAsync(string extraArguments = "");
}

/// <summary>
/// Starting, stopping and restarting Steam.
///
/// <para><b>Stop and Restart always force-kill, by design.</b> Asking Steam to close politely
/// (<c>steam.exe -shutdown</c>) makes it show its own "closing game" dialog and take several
/// seconds, which defeats the point of a restart tool. Every stop here ends the process tree
/// immediately.</para>
///
/// <para>The trade-off is real and is mitigated elsewhere rather than ignored: hard-killing
/// Steam is what can leave <c>config.vdf</c> / <c>loginusers.vdf</c> inconsistent, so
/// "Back up before risky actions" defaults to on and the Backups page keeps verified restore
/// points.</para>
///
/// <para>Other properties retained from V2: process handles are always disposed (V1 leaked one
/// per poll, forever); waits poll for real exit rather than sleeping a fixed 800 ms and hoping,
/// which is what produced "Steam is already running" on restart; and every method returns an
/// <see cref="OpResult"/> so a caller can never log success for something that failed.</para>
/// </summary>
public sealed class SteamSessionService : ISteamSession
{
    /// <summary>
    /// Every process Steam leaves behind, ordered children-first so nothing respawns a parent
    /// mid-teardown.
    /// </summary>
    private static readonly string[] SteamProcessNames =
    [
        "steamwebhelper",
        "GameOverlayUI",
        "steamerrorreporter",
        "steamerrorreporter64",
        "steamservice",
        "steam"
    ];

    /// <summary>
    /// How long Restart will wait for the killed tree to actually disappear before relaunching.
    /// <c>Kill()</c> returns before Windows has released the process's file handles, and
    /// relaunching too early is exactly what makes Steam complain it is already running. In
    /// practice this resolves in 100-300 ms, so the restart still reads as instant.
    /// </summary>
    private static readonly TimeSpan ExitPollTimeout = TimeSpan.FromSeconds(5);

    private static readonly TimeSpan ExitPollInterval = TimeSpan.FromMilliseconds(50);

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
    /// Ends Steam immediately.
    /// <para>
    /// No <c>-shutdown</c> request and no timeout ladder: asking politely is what makes Steam
    /// show its "closing game" dialog and stall for seconds. This kills the process tree
    /// children-first and returns as soon as it is gone.
    /// </para>
    /// </summary>
    public async Task<OpResult> StopAsync()
    {
        if (!AnySteamProcessAlive())
        {
            return OpResult.NoOp("Steam was not running.");
        }

        var killed = await Task.Run(KillRemaining).ConfigureAwait(false);

        // Confirm rather than assume: a process needing elevation can survive Kill().
        await WaitForExitAsync(ExitPollTimeout).ConfigureAwait(false);

        if (AnySteamProcessAlive())
        {
            return OpResult.Failure(
                "Some Steam processes are still running and could not be ended. They may require administrator rights.");
        }

        return killed == 0
            ? OpResult.NoOp("Steam was not running.")
            : OpResult.Success($"Steam stopped ({killed} process(es) ended).");
    }

    /// <summary>
    /// Kills Steam and starts it again immediately.
    /// <para>
    /// The only wait is polling for the killed tree to actually disappear - typically 100-300 ms.
    /// Skipping that is what produces Steam's "already running" error, because <c>Kill()</c>
    /// returns before Windows has released the process's file handles.
    /// </para>
    /// </summary>
    public async Task<OpResult> RestartAsync(string extraArguments = "")
    {
        var wasRunning = AnySteamProcessAlive();

        if (wasRunning)
        {
            await Task.Run(KillRemaining).ConfigureAwait(false);

            if (!await WaitForExitAsync(ExitPollTimeout).ConfigureAwait(false))
            {
                return OpResult.Failure(
                    "Steam did not fully close, so it was not restarted. Some processes may require administrator rights.");
            }
        }

        var start = await LaunchAsync(extraArguments).ConfigureAwait(false);
        if (!start.Ok) return start;

        var suffix = string.IsNullOrWhiteSpace(extraArguments) ? string.Empty : $" with '{extraArguments.Trim()}'";

        return OpResult.Success(wasRunning ? $"Steam restarted{suffix}." : $"Steam started{suffix}.");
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

    /// <summary>
    /// Runs Steam's own client-file verification. Steam starts itself as part of this, so
    /// <paramref name="extraArguments"/> (the user's usual launch arguments) go on the same launch.
    /// </summary>
    public async Task<OpResult> VerifyClientFilesAsync(string extraArguments = "")
    {
        var exePath = _paths.Current.ExePath;
        if (exePath is null) return OpResult.Failure("Steam was not found, so its files cannot be verified.");

        var arguments = $"-verify {extraArguments}".Trim();

        try
        {
            using var started = await Task.Run(
                () => Process.Start(new ProcessStartInfo(exePath, arguments) { UseShellExecute = true })).ConfigureAwait(false);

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

    /// <summary>
    /// Polls until every Steam process has exited, or the timeout elapses.
    /// The interval is deliberately short so a restart feels instant rather than stepped.
    /// </summary>
    private async Task<bool> WaitForExitAsync(TimeSpan timeout)
    {
        var deadline = DateTime.UtcNow + timeout;

        while (DateTime.UtcNow < deadline)
        {
            if (!AnySteamProcessAlive()) return true;
            await Task.Delay(ExitPollInterval).ConfigureAwait(false);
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
