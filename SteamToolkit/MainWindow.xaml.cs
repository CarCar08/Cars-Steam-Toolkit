using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media.Animation;
using SteamToolkit.Controls;
using SteamToolkit.Services;
using SteamToolkit.Shared.Theming;
using SteamToolkit.ViewModels;

namespace SteamToolkit;

public partial class MainWindow : Window
{
    private readonly AppServices _services;
    private readonly MainWindowViewModel _viewModel;

    private bool _isTrulyClosing;
    private bool _hasWarnedAboutTray;

    /// <summary>Owns the log's FlowDocument. Null only before <c>InitializeComponent</c> runs.</summary>
    private readonly ActivityLogPresenter _logPresenter;

    public MainWindow(AppServices services, MainWindowViewModel viewModel)
    {
        _services = services;
        _viewModel = viewModel;

        InitializeComponent();
        DataContext = viewModel;

        Width = services.CurrentSettings.WindowWidth;
        Height = services.CurrentSettings.WindowHeight;
        if (services.CurrentSettings.WindowMaximized) WindowState = WindowState.Maximized;

        viewModel.MinimizeRequested += () => WindowState = WindowState.Minimized;
        viewModel.MaximizeRestoreRequested += ToggleMaximize;
        viewModel.CloseRequested += Close;
        viewModel.ShowWindowRequested += ShowAndActivate;
        viewModel.ExitRequested += ExitApplication;
        viewModel.PageChanged += PlayPageTransition;

        services.Theme.ThemeApplied += OnThemeApplied;
        viewModel.LogStateChanged += OnLogStateChanged;

        _logPresenter = new ActivityLogPresenter(LogView, services.Log.Entries);

        LogRow.Height = new GridLength(services.CurrentSettings.LogPanelHeight, GridUnitType.Pixel);

        RegisterShortcuts(viewModel);

        Closing += OnClosing;
    }

    /// <summary>
    /// Application-wide keyboard shortcuts.
    /// <para>
    /// Through 2.5.0 this app had exactly one (Ctrl+L). Everything else needed the mouse, which is
    /// slow for a utility whose whole point is doing something quickly and getting out.
    /// </para>
    /// </summary>
    private void RegisterShortcuts(MainWindowViewModel viewModel)
    {
        // Ctrl+L cycles the log, so it stays reachable when fully hidden.
        InputBindings.Add(new KeyBinding(viewModel.ToggleLogCommand, Key.L, ModifierKeys.Control));

        InputBindings.Add(new KeyBinding(viewModel.RefreshCurrentPageCommand, Key.F5, ModifierKeys.None));
        InputBindings.Add(new KeyBinding(viewModel.FocusSearchCommand, Key.F, ModifierKeys.Control));
        InputBindings.Add(new KeyBinding(viewModel.CopyDiagnosticsCommand, Key.D, ModifierKeys.Control | ModifierKeys.Shift));

        // Ctrl+1..7 jump straight to a page, in nav-rail order.
        var numberKeys = new[] { Key.D1, Key.D2, Key.D3, Key.D4, Key.D5, Key.D6, Key.D7 };
        for (var i = 0; i < numberKeys.Length; i++)
        {
            InputBindings.Add(new KeyBinding(viewModel.GoToPageCommand, numberKeys[i], ModifierKeys.Control)
            {
                CommandParameter = i
            });
        }
    }

    // ================================================================
    // Activity log panel
    // ================================================================

    /// <summary>
    /// Animates the log row between its expanded height and the collapsed header strip.
    /// <para>
    /// The animation MUST be cleared on completion and the value assigned directly. A held
    /// animation outranks local-value precedence in WPF's property system, which would leave the
    /// GridSplitter unable to resize the row afterwards - the panel would look draggable and
    /// simply refuse to move.
    /// </para>
    /// </summary>
    private void OnLogStateChanged(LogPanelState state)
    {
        if (LogRow is null) return;

        var target = state switch
        {
            LogPanelState.Expanded => Math.Clamp(_services.CurrentSettings.LogPanelHeight, 88, 480),
            LogPanelState.Collapsed => 36,
            _ => 0
        };

        var animation = new Shared.Animation.GridLengthAnimation
        {
            From = new GridLength(LogRow.ActualHeight, GridUnitType.Pixel),
            To = new GridLength(target, GridUnitType.Pixel),
            Duration = new Duration(TimeSpan.FromMilliseconds(180)),
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
        };

        animation.Completed += (_, _) =>
        {
            LogRow.BeginAnimation(RowDefinition.HeightProperty, null);
            LogRow.Height = new GridLength(target, GridUnitType.Pixel);
        };

        LogRow.BeginAnimation(RowDefinition.HeightProperty, animation);
    }

    private void LogSplitter_DragCompleted(object sender, System.Windows.Controls.Primitives.DragCompletedEventArgs e)
    {
        if (LogRow is null) return;

        _services.CurrentSettings.LogPanelHeight = Math.Clamp(LogRow.ActualHeight, 88, 480);
        _services.Settings.RequestSave(_services.CurrentSettings);
    }

    // ================================================================
    // Window chrome
    // ================================================================

    private void Window_SourceInitialized(object? sender, EventArgs e)
    {
        var handle = new WindowInteropHelper(this).Handle;

        HwndSource.FromHwnd(handle)?.AddHook(WndProc);
        ApplyTitleBarTheme(_services.Theme.ResolvedTheme);
    }

    private void Window_StateChanged(object? sender, EventArgs e)
    {
        _viewModel.IsMaximized = WindowState == WindowState.Maximized;

        // Minimising to the taskbar is not the same as hiding to the tray, but in both cases
        // the window is not in front of the user, so status polling can slow down.
        _viewModel.SetWindowVisible(WindowState != WindowState.Minimized && IsVisible);
    }

    private void ToggleMaximize() =>
        WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        const int WM_GETMINMAXINFO = 0x0024;

        if (msg == WM_GETMINMAXINFO)
        {
            ConstrainMaximizedSize(hwnd, lParam);
            handled = true;
        }

        return IntPtr.Zero;
    }

    /// <summary>
    /// Clamps the maximised size to the monitor's work area.
    /// <para>
    /// A WindowChrome window maximises to the full monitor bounds rather than the work area, so
    /// without this it overflows by the resize-border thickness and - the visible symptom -
    /// covers an auto-hidden taskbar, which can then never be revealed again.
    /// </para>
    /// </summary>
    private static void ConstrainMaximizedSize(IntPtr hwnd, IntPtr lParam)
    {
        var monitor = MonitorFromWindow(hwnd, MONITOR_DEFAULTTONEAREST);
        if (monitor == IntPtr.Zero) return;

        var monitorInfo = new MONITORINFO { cbSize = Marshal.SizeOf<MONITORINFO>() };
        if (!GetMonitorInfo(monitor, ref monitorInfo)) return;

        var info = Marshal.PtrToStructure<MINMAXINFO>(lParam);

        var work = monitorInfo.rcWork;
        var full = monitorInfo.rcMonitor;

        info.ptMaxPosition.x = work.left - full.left;
        info.ptMaxPosition.y = work.top - full.top;
        info.ptMaxSize.x = work.right - work.left;
        info.ptMaxSize.y = work.bottom - work.top;

        Marshal.StructureToPtr(info, lParam, true);
    }

    // ================================================================
    // Theme
    // ================================================================

    private void OnThemeApplied(AppTheme theme)
    {
        if (Dispatcher.CheckAccess()) ApplyTitleBarTheme(theme);
        else Dispatcher.Invoke(() => ApplyTitleBarTheme(theme));
    }

    /// <summary>
    /// Keeps the OS window frame and shadow in step with the app theme. The title bar itself is
    /// drawn by this app, but the frame around it is not.
    /// </summary>
    private void ApplyTitleBarTheme(AppTheme theme)
    {
        var handle = new WindowInteropHelper(this).Handle;
        if (handle == IntPtr.Zero) return;

        var useDark = theme == AppTheme.Dark ? 1 : 0;

        // Attribute 20 on Windows 10 20H1+, 19 on earlier builds. A non-zero HRESULT from both
        // just means this Windows version does not support it, which is not worth reporting.
        if (DwmSetWindowAttribute(handle, 20, ref useDark, sizeof(int)) != 0)
        {
            _ = DwmSetWindowAttribute(handle, 19, ref useDark, sizeof(int));
        }

        // Windows 11 rounded corners. WindowChrome.CornerRadius does NOT produce these - it only
        // clips the client area and looks wrong under custom chrome. Rounding is a DWM attribute,
        // and is silently ignored on Windows 10.
        var round = DWMWCP_ROUND;
        _ = DwmSetWindowAttribute(handle, DWMWA_WINDOW_CORNER_PREFERENCE, ref round, sizeof(int));
    }

    // ================================================================
    // Page transition
    // ================================================================

    /// <summary>A short fade so navigation reads as a deliberate change rather than a flicker.</summary>
    private void PlayPageTransition()
    {
        if (PageHost is null) return;

        var fade = new DoubleAnimation
        {
            From = 0,
            To = 1,
            Duration = TimeSpan.FromMilliseconds(140),
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
        };

        PageHost.BeginAnimation(OpacityProperty, fade);
    }

    // ================================================================
    // Show / hide / exit
    // ================================================================

    public void ShowAndActivate()
    {
        if (Dispatcher.CheckAccess()) ShowCore();
        else Dispatcher.Invoke(ShowCore);
    }

    private void ShowCore()
    {
        Show();
        if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;

        Activate();
        Topmost = true;
        Topmost = false;
        Focus();

        _viewModel.SetWindowVisible(true);
    }

    private void OnClosing(object? sender, System.ComponentModel.CancelEventArgs e)
    {
        if (_isTrulyClosing) return;

        SaveWindowState();

        if (_services.CurrentSettings.CloseBehavior == CloseBehavior.MinimizeToTray)
        {
            e.Cancel = true;
            Hide();
            _viewModel.SetWindowVisible(false);

            // Say where the app went, once, so hiding never looks like a crash.
            if (!_hasWarnedAboutTray)
            {
                _hasWarnedAboutTray = true;
                _services.Tray.ShowBalloon(
                    AppPaths.ProductName,
                    "Still running in the notification area. Double-click the icon to reopen, or change this in Settings.",
                    System.Windows.Forms.ToolTipIcon.Info);
            }

            return;
        }

        ExitApplication();
    }

    private void SaveWindowState()
    {
        var settings = _services.CurrentSettings;

        settings.WindowMaximized = WindowState == WindowState.Maximized;

        if (WindowState == WindowState.Normal)
        {
            settings.WindowWidth = Width;
            settings.WindowHeight = Height;
        }

        _services.Settings.RequestSave(settings);
    }

    private void ExitApplication()
    {
        if (_isTrulyClosing) return;
        _isTrulyClosing = true;

        SaveWindowState();

        _logPresenter.Dispose();
        _viewModel.Dispose();
        _services.Dispose();

        Application.Current.Shutdown();
    }

    // ================================================================
    // Interop
    // ================================================================

    private const int MONITOR_DEFAULTTONEAREST = 0x00000002;
    private const int DWMWA_WINDOW_CORNER_PREFERENCE = 33;
    private const int DWMWCP_ROUND = 2;

    [DllImport("dwmapi.dll", PreserveSig = true)]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);

    [DllImport("user32.dll")]
    private static extern IntPtr MonitorFromWindow(IntPtr hwnd, int flags);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetMonitorInfo(IntPtr hMonitor, ref MONITORINFO lpmi);

    [StructLayout(LayoutKind.Sequential)]
    private struct RECT
    {
        public int left;
        public int top;
        public int right;
        public int bottom;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MONITORINFO
    {
        public int cbSize;
        public RECT rcMonitor;
        public RECT rcWork;
        public int dwFlags;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct POINT
    {
        public int x;
        public int y;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MINMAXINFO
    {
        public POINT ptReserved;
        public POINT ptMaxSize;
        public POINT ptMaxPosition;
        public POINT ptMinTrackSize;
        public POINT ptMaxTrackSize;
    }
}
