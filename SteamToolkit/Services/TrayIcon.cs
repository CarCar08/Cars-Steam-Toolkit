using System.Drawing;
using System.IO;
using System.Windows.Forms;
using SteamToolkit.Models;

namespace SteamToolkit.Services;

/// <summary>
/// The notification-area icon and its menu.
///
/// <para>Fixes over V1:</para>
/// <list type="bullet">
/// <item><b>Menu actions report back.</b> V1's tray menu called the process service directly,
/// bypassing the view models, so clicking "Quick Restart" produced no log entry and no
/// notification - only silence unless it failed. Every item here raises a command request that
/// the main view model handles exactly as if the button had been clicked.</item>
/// <item><b>No ghost icon.</b> V1 only disposed the icon from its Exit handler, so any other
/// exit - a crash, Task Manager, Windows shutting down - left an icon behind until hovered.
/// Disposal is now also wired to process exit and session end.</item>
/// <item><b>No leaks.</b> The menu, the bold font and the extracted icon are all disposed.</item>
/// </list>
/// </summary>
public sealed class TrayIcon : IDisposable
{
    private readonly NotifyIcon _notifyIcon;
    private readonly ContextMenuStrip _menu;
    private readonly ToolStripMenuItem _statusItem;
    private readonly ToolStripMenuItem _showItem;
    private readonly ToolStripMenuItem _startItem;
    private readonly ToolStripMenuItem _stopItem;
    private readonly ToolStripMenuItem _restartItem;
    private readonly ToolStripMenuItem _webHelperItem;
    private readonly Font _boldFont;
    private readonly Icon? _ownedIcon;

    private bool _disposed;

    public TrayIcon()
    {
        _menu = new ContextMenuStrip();

        _statusItem = new ToolStripMenuItem("Steam: checking...") { Enabled = false };
        _restartItem = new ToolStripMenuItem("Quick Restart Steam", null, (_, _) => QuickRestartRequested?.Invoke());
        _startItem = new ToolStripMenuItem("Start Steam", null, (_, _) => StartRequested?.Invoke());
        _stopItem = new ToolStripMenuItem("Stop Steam", null, (_, _) => StopRequested?.Invoke());
        _webHelperItem = new ToolStripMenuItem("Restart Web Helper", null, (_, _) => RestartWebHelperRequested?.Invoke());
        _showItem = new ToolStripMenuItem($"Open {AppPaths.ProductName}", null, (_, _) => ShowRequested?.Invoke());

        _boldFont = new Font(_showItem.Font, FontStyle.Bold);
        _showItem.Font = _boldFont;

        _menu.Items.AddRange(new ToolStripItem[]
        {
            _statusItem,
            new ToolStripSeparator(),
            _restartItem,
            _startItem,
            _stopItem,
            _webHelperItem,
            new ToolStripSeparator(),
            _showItem,
            new ToolStripSeparator(),
            new ToolStripMenuItem("Exit", null, (_, _) => ExitRequested?.Invoke())
        });

        _ownedIcon = LoadIcon();

        _notifyIcon = new NotifyIcon
        {
            Icon = _ownedIcon ?? SystemIcons.Application,
            Text = AppPaths.ProductName,
            ContextMenuStrip = _menu,
            Visible = true
        };

        _notifyIcon.DoubleClick += (_, _) => ShowRequested?.Invoke();

        // Belt and braces so the icon cannot outlive the process.
        AppDomain.CurrentDomain.ProcessExit += OnProcessExit;
        Microsoft.Win32.SystemEvents.SessionEnding += OnSessionEnding;
    }

    public event Action? ShowRequested;
    public event Action? ExitRequested;
    public event Action? QuickRestartRequested;
    public event Action? StartRequested;
    public event Action? StopRequested;
    public event Action? RestartWebHelperRequested;

    /// <summary>Reflects live Steam status in the tooltip and the menu's enabled states.</summary>
    public void UpdateStatus(bool isRunning, int? processId)
    {
        if (_disposed) return;

        var status = isRunning ? $"Steam: Running (PID {processId})" : "Steam: Not running";

        _statusItem.Text = status;
        _startItem.Enabled = !isRunning;
        _stopItem.Enabled = isRunning;
        _webHelperItem.Enabled = isRunning;

        // NotifyIcon.Text throws above 63 characters on some Windows versions.
        var tooltip = $"{AppPaths.ProductName}\n{status}";
        _notifyIcon.Text = tooltip.Length > 62 ? tooltip[..62] : tooltip;
    }

    public void ShowBalloon(string title, string message, ToolTipIcon icon)
    {
        if (_disposed) return;

        try
        {
            _notifyIcon.BalloonTipTitle = title;
            _notifyIcon.BalloonTipText = message.Length > 255 ? message[..255] : message;
            _notifyIcon.BalloonTipIcon = icon;
            _notifyIcon.ShowBalloonTip(4000);
        }
        catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            // A notification failing to appear must never disrupt the operation that caused it.
        }
    }

    /// <summary>Maps a log level onto the matching notification icon.</summary>
    public static ToolTipIcon IconFor(LogLevel level) => level switch
    {
        LogLevel.Success => ToolTipIcon.Info,
        LogLevel.Warning => ToolTipIcon.Warning,
        LogLevel.Error => ToolTipIcon.Error,
        _ => ToolTipIcon.None
    };

    /// <summary>
    /// Loads the notification-area icon at exactly the size Windows is asking for.
    /// <para>
    /// The .ico is embedded with frames from 16px to 256px. Selecting the frame that matches
    /// <see cref="SystemInformation.SmallIconSize"/> - which already accounts for display
    /// scaling - means Windows never has to rescale, which is what keeps the icon crisp at
    /// 125%, 150% and 200%.
    /// </para>
    /// </summary>
    private static Icon? LoadIcon()
    {
        var wanted = SystemInformation.SmallIconSize;

        try
        {
            using var stream = typeof(TrayIcon).Assembly.GetManifestResourceStream("CarsSteamToolkit.app.ico");
            if (stream is not null)
            {
                return new Icon(stream, wanted);
            }
        }
        catch (Exception ex) when (ex is IOException or ArgumentException or OutOfMemoryException)
        {
            // Fall through to extracting from the executable.
        }

        try
        {
            var path = Environment.ProcessPath;
            if (!string.IsNullOrEmpty(path) && File.Exists(path))
            {
                return Icon.ExtractAssociatedIcon(path);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            // Fall back to the stock application icon.
        }

        return null;
    }

    private void OnProcessExit(object? sender, EventArgs e) => Dispose();

    private void OnSessionEnding(object sender, Microsoft.Win32.SessionEndingEventArgs e) => Dispose();

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;

        AppDomain.CurrentDomain.ProcessExit -= OnProcessExit;

        try
        {
            Microsoft.Win32.SystemEvents.SessionEnding -= OnSessionEnding;
        }
        catch (InvalidOperationException)
        {
            // SystemEvents can already be torn down during shutdown.
        }

        _notifyIcon.Visible = false;
        _notifyIcon.Dispose();
        _menu.Dispose();
        _boldFont.Dispose();
        _ownedIcon?.Dispose();
    }
}
