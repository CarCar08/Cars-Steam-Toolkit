using System.ComponentModel;
using System.Diagnostics;
using SteamToolkit.Models;

namespace SteamToolkit.Services;

/// <summary>
/// Controls the local Steam client process tree: start/stop/restart, targeted webhelper kill,
/// admin relaunch, and status polling. Every blocking Win32/process call is wrapped in Task.Run
/// so callers can await from the UI thread without freezing it.
/// </summary>
public sealed class SteamProcessService
{
    public static readonly string[] KillProcessNames =
    {
        "steam",
        "steamwebhelper",
        "steamservice",
        "steamerrorreporter",
        "steamerrorreporter64",
        "GameOverlayUI"
    };

    private readonly SteamPathService _pathService;

    /// <summary>Raised for warnings that shouldn't abort a broader operation (e.g. one locked process).</summary>
    public event Action<string>? Warning;

    public SteamProcessService(SteamPathService pathService)
    {
        _pathService = pathService;
    }

    public SteamProcessInfo GetStatus()
    {
        try
        {
            var procs = Process.GetProcessesByName("steam");
            if (procs.Length == 0) return new SteamProcessInfo(false, null);
            return new SteamProcessInfo(true, procs[0].Id);
        }
        catch
        {
            return new SteamProcessInfo(false, null);
        }
    }

    public Task StartIfNotRunningAsync() => Task.Run(() =>
    {
        if (GetStatus().IsRunning) return;
        LaunchSteam(null);
    });

    public Task StopAsync() => Task.Run(KillAllSteamProcesses);

    public Task RestartAsync() => Task.Run(() =>
    {
        KillAllSteamProcesses();
        WaitBriefly();
        LaunchSteam(null);
    });

    public Task RestartWithFlagsAsync(string flags) => Task.Run(() =>
    {
        KillAllSteamProcesses();
        WaitBriefly();
        LaunchSteam(flags);
    });

    public Task KillWebHelperOnlyAsync() => Task.Run(() =>
    {
        foreach (var proc in SafeGetProcesses("steamwebhelper"))
        {
            SafeKill(proc);
        }
    });

    public void RestartAsAdmin(string extraArgs)
    {
        KillAllSteamProcesses();
        WaitBriefly();

        var exe = _pathService.GetSteamExePath();
        if (exe is null)
        {
            Warning?.Invoke("Cannot restart as admin: Steam executable was not found.");
            return;
        }

        try
        {
            var psi = new ProcessStartInfo(exe)
            {
                Arguments = extraArgs ?? string.Empty,
                UseShellExecute = true,
                Verb = "runas"
            };
            Process.Start(psi);
        }
        catch (Win32Exception ex) when (ex.NativeErrorCode == 1223)
        {
            // ERROR_CANCELLED - user declined the UAC prompt.
            Warning?.Invoke("Admin restart cancelled: the UAC prompt was declined.");
        }
        catch (Exception ex)
        {
            Warning?.Invoke($"Admin restart failed: {ex.Message}");
        }
    }

    private void LaunchSteam(string? flags)
    {
        var exe = _pathService.GetSteamExePath();
        if (exe is null)
        {
            Warning?.Invoke("Cannot start Steam: executable was not found.");
            return;
        }

        try
        {
            var psi = new ProcessStartInfo(exe)
            {
                Arguments = flags ?? string.Empty,
                UseShellExecute = true
            };
            Process.Start(psi);
        }
        catch (Exception ex)
        {
            Warning?.Invoke($"Failed to launch Steam: {ex.Message}");
        }
    }

    private void KillAllSteamProcesses()
    {
        foreach (var name in KillProcessNames)
        {
            foreach (var proc in SafeGetProcesses(name))
            {
                SafeKill(proc);
            }
        }
    }

    private IEnumerable<Process> SafeGetProcesses(string name)
    {
        try
        {
            return Process.GetProcessesByName(name);
        }
        catch (Exception ex)
        {
            Warning?.Invoke($"Could not enumerate '{name}' processes: {ex.Message}");
            return Array.Empty<Process>();
        }
    }

    private void SafeKill(Process proc)
    {
        try
        {
            proc.Kill();
            proc.WaitForExit(3000);
        }
        catch (Exception ex)
        {
            Warning?.Invoke($"Could not stop process '{SafeProcessName(proc)}' (PID {SafeProcessId(proc)}): {ex.Message}");
        }
        finally
        {
            proc.Dispose();
        }
    }

    private static string SafeProcessName(Process proc)
    {
        try { return proc.ProcessName; } catch { return "unknown"; }
    }

    private static string SafeProcessId(Process proc)
    {
        try { return proc.Id.ToString(); } catch { return "?"; }
    }

    private static void WaitBriefly() => Thread.Sleep(800);
}
