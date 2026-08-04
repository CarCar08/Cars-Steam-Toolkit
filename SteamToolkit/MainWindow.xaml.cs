using System.Collections.Specialized;
using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using SteamToolkit.Models;
using SteamToolkit.Services;
using SteamToolkit.ViewModels;

namespace SteamToolkit;

/// <summary>
/// Interaction logic for MainWindow.xaml
/// </summary>
public partial class MainWindow : Window
{
    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int attrValue, int attrSize);

    [DllImport("user32.dll")]
    private static extern bool RegisterHotKey(IntPtr hWnd, int id, uint fsModifiers, uint vk);

    [DllImport("user32.dll")]
    private static extern bool UnregisterHotKey(IntPtr hWnd, int id);

    private const int HotkeyId = 0x9001;
    private const uint ModControl = 0x0002;
    private const uint ModAlt = 0x0001;
    private const uint VkR = 0x52; // 'R'
    private const int WM_HOTKEY = 0x0312;

    private readonly MainViewModel _vm;
    private HwndSource? _hwndSource;
    private bool _hotkeyRegistered;
    private bool _isTrulyClosing;

    public MainWindow()
    {
        InitializeComponent();

        _vm = new MainViewModel();
        DataContext = _vm;
        _vm.LogEntries.CollectionChanged += LogEntries_CollectionChanged;

        _vm.ShowWindowRequested += () => ShowFromTray();
        _vm.ExitRequested += () => ExitApplication();
        _vm.Settings.PropertyChanged += Settings_PropertyChanged;
        _vm.ThemeService.ThemeApplied += theme => Dispatcher.Invoke(() => ApplyTitleBarTheme(theme));

        Closing += MainWindow_Closing;
    }

    private void LogEntries_CollectionChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        if (e.Action == NotifyCollectionChangedAction.Add)
        {
            Dispatcher.BeginInvoke(() => LogScrollViewer.ScrollToBottom());
        }
    }

    private void Settings_PropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(SettingsViewModel.GlobalHotkeyEnabled))
        {
            UpdateGlobalHotkeyRegistration();
        }
    }

    // ===================== Close-button behavior =====================

    private void MainWindow_Closing(object? sender, CancelEventArgs e)
    {
        if (_isTrulyClosing) return;

        if (_vm.AppSettings.CloseBehavior == CloseBehavior.MinimizeToTray)
        {
            e.Cancel = true;
            Hide();
        }
        else
        {
            ExitApplication();
        }
    }

    private void ExitApplication()
    {
        if (_hotkeyRegistered && _hwndSource is not null)
        {
            UnregisterHotKey(_hwndSource.Handle, HotkeyId);
            _hotkeyRegistered = false;
        }

        _vm.Tray.Dispose();
        _isTrulyClosing = true;
        Application.Current.Shutdown();
    }

    private void ShowFromTray()
    {
        Show();
        if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
        Activate();
    }

    // ===================== Global hotkey (Ctrl+Alt+R -> Quick Restart) =====================

    private void UpdateGlobalHotkeyRegistration()
    {
        if (_hwndSource is null) return;

        var wantEnabled = _vm.AppSettings.GlobalHotkeyEnabled;
        if (wantEnabled && !_hotkeyRegistered)
        {
            if (RegisterHotKey(_hwndSource.Handle, HotkeyId, ModControl | ModAlt, VkR))
            {
                _hotkeyRegistered = true;
                _vm.Log("Global hotkey Ctrl+Alt+R registered for Quick Restart.", LogLevel.Info);
            }
            else
            {
                _vm.Log("Could not register global hotkey Ctrl+Alt+R - it's likely already in use by another application.", LogLevel.Warning);
            }
        }
        else if (!wantEnabled && _hotkeyRegistered)
        {
            UnregisterHotKey(_hwndSource.Handle, HotkeyId);
            _hotkeyRegistered = false;
        }
    }

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == WM_HOTKEY && wParam.ToInt32() == HotkeyId)
        {
            _ = _vm.Control.QuickRestartCommand.ExecuteAsync();
            handled = true;
        }

        return IntPtr.Zero;
    }

    // ===================== Dark/light title bar =====================

    private void Window_SourceInitialized(object? sender, EventArgs e)
    {
        var hwnd = new WindowInteropHelper(this).Handle;
        ApplyTitleBarTheme(_vm.ThemeService.CurrentResolvedTheme);

        _hwndSource = HwndSource.FromHwnd(hwnd);
        _hwndSource?.AddHook(WndProc);
        UpdateGlobalHotkeyRegistration();
    }

    private void ApplyTitleBarTheme(AppTheme theme)
    {
        var hwnd = new WindowInteropHelper(this).Handle;
        if (hwnd == IntPtr.Zero) return;

        int useImmersiveDarkMode = theme == AppTheme.Light ? 0 : 1;
        if (DwmSetWindowAttribute(hwnd, 20, ref useImmersiveDarkMode, sizeof(int)) != 0)
            DwmSetWindowAttribute(hwnd, 19, ref useImmersiveDarkMode, sizeof(int));
    }
}
