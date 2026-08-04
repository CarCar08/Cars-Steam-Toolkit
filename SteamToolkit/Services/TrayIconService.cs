using System.Drawing;
using System.Windows.Forms;

namespace SteamToolkit.Services;

/// <summary>
/// Owns a System.Windows.Forms.NotifyIcon for the app's entire lifetime (created unconditionally
/// at startup, not just while the window is hidden). Exposes a live-status context menu mirroring
/// the Control page's process actions, plus ShowBalloon(...) for background-action notifications.
/// Runs on the WPF UI thread - NotifyIcon's Win32 message pump piggybacks on WPF's Dispatcher
/// message loop, so no separate System.Windows.Forms.Application.Run() is needed.
/// </summary>
public sealed class TrayIconService : IDisposable
{
    private readonly NotifyIcon _notifyIcon;
    private readonly ToolStripMenuItem _statusHeaderItem;
    private readonly SteamProcessService _processService;
    private bool _disposed;

    /// <summary>Raised on "Show Steam Toolkit" click or a tray icon double-click.</summary>
    public event Action? ShowRequested;

    /// <summary>Raised on "Exit Steam Toolkit" click.</summary>
    public event Action? ExitRequested;

    public TrayIconService(SteamProcessService processService)
    {
        _processService = processService;

        _notifyIcon = new NotifyIcon
        {
            Icon = LoadAppIcon(),
            Visible = true,
            Text = "Steam Toolkit"
        };

        var menu = new ContextMenuStrip();

        _statusHeaderItem = new ToolStripMenuItem("Steam: Not Running") { Enabled = false };
        menu.Items.Add(_statusHeaderItem);
        menu.Items.Add(new ToolStripSeparator());

        menu.Items.Add("Quick Restart Steam", null, async (_, _) => await SafeRunAsync(_processService.RestartAsync));
        menu.Items.Add("Start Steam", null, async (_, _) => await SafeRunAsync(_processService.StartIfNotRunningAsync));
        menu.Items.Add("Stop Steam", null, async (_, _) => await SafeRunAsync(_processService.StopAsync));
        menu.Items.Add("Kill WebHelper Only", null, async (_, _) => await SafeRunAsync(_processService.KillWebHelperOnlyAsync));
        menu.Items.Add(new ToolStripSeparator());

        var showItem = new ToolStripMenuItem("Show Steam Toolkit", null, (_, _) => ShowRequested?.Invoke())
        {
            Font = new Font(menu.Font, FontStyle.Bold)
        };
        menu.Items.Add(showItem);
        menu.Items.Add(new ToolStripSeparator());

        menu.Items.Add("Exit Steam Toolkit", null, (_, _) => ExitRequested?.Invoke());

        _notifyIcon.ContextMenuStrip = menu;
        _notifyIcon.DoubleClick += (_, _) => ShowRequested?.Invoke();
    }

    public void UpdateStatus(bool isRunning, int? pid)
    {
        var statusText = isRunning ? $"Steam: Running (PID {pid})" : "Steam: Not Running";
        _statusHeaderItem.Text = statusText;

        var tooltip = $"Steam Toolkit — {statusText}";
        // NotifyIcon.Text is capped at 63 characters by the underlying Win32 API.
        _notifyIcon.Text = tooltip.Length > 63 ? tooltip[..63] : tooltip;
    }

    public void ShowBalloon(string title, string text, ToolTipIcon icon)
    {
        try
        {
            _notifyIcon.ShowBalloonTip(4000, title, text, icon);
        }
        catch
        {
            // Best-effort - a failed toast should never crash the app.
        }
    }

    private static async Task SafeRunAsync(Func<Task> action)
    {
        try
        {
            await action();
        }
        catch
        {
            // Tray menu actions are fire-and-forget; failures are already logged/surfaced
            // via SteamProcessService.Warning through the normal activity log path.
        }
    }

    private static Icon LoadAppIcon()
    {
        try
        {
            var processPath = Environment.ProcessPath;
            if (!string.IsNullOrEmpty(processPath))
            {
                var extracted = Icon.ExtractAssociatedIcon(processPath);
                if (extracted is not null) return extracted;
            }
        }
        catch
        {
            // Fall through to the system default below.
        }

        return SystemIcons.Application;
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;

        _notifyIcon.Visible = false;
        _notifyIcon.Dispose();
    }
}
