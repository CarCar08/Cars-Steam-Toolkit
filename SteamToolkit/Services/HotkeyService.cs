using System.Runtime.InteropServices;
using System.Windows.Input;
using System.Windows.Interop;
using SteamToolkit.Shared.Diagnostics;

namespace SteamToolkit.Services;

/// <summary>
/// Registers a system-wide hotkey.
///
/// <para><b>The bug this fixes.</b> V1 registered its hotkey against the main window's HWND,
/// obtained in <c>Window.SourceInitialized</c>. That event only fires when a window is actually
/// rendered - and the run-at-startup shortcut launches with <c>--tray</c>, which never calls
/// <c>Show()</c>. So the HWND was null, registration silently returned without even logging,
/// and the global hotkey did not work in the one mode it exists for. It only started working if
/// the user happened to open the window manually.</para>
///
/// <para>This service owns its own message-only window, created eagerly and independent of any
/// UI, so the hotkey works from the moment the app starts in any mode.</para>
/// </summary>
public sealed class HotkeyService : IDisposable
{
    private const int WM_HOTKEY = 0x0312;
    private const int HotkeyId = 0x5100;

    [Flags]
    private enum Modifiers : uint
    {
        None = 0,
        Alt = 0x0001,
        Control = 0x0002,
        Shift = 0x0004,
        Win = 0x0008,
        NoRepeat = 0x4000
    }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool RegisterHotKey(IntPtr hWnd, int id, uint fsModifiers, uint vk);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool UnregisterHotKey(IntPtr hWnd, int id);

    private readonly HwndSource _messageWindow;
    private bool _registered;
    private bool _disposed;

    public HotkeyService()
    {
        // A message-only window (HWND_MESSAGE parent) exists purely to receive WM_HOTKEY. It is
        // never shown and does not appear in the taskbar or Alt-Tab.
        var parameters = new HwndSourceParameters("CarsSteamToolkit.HotkeySink")
        {
            ParentWindow = new IntPtr(-3), // HWND_MESSAGE
            Width = 0,
            Height = 0,
            PositionX = 0,
            PositionY = 0
        };

        _messageWindow = new HwndSource(parameters);
        _messageWindow.AddHook(WndProc);
    }

    /// <summary>Raised on the UI thread when the registered hotkey is pressed.</summary>
    public event Action? HotkeyPressed;

    public bool IsRegistered => _registered;

    /// <summary>
    /// Registers a gesture such as <c>Ctrl+Alt+R</c>. Any previous registration is released
    /// first. Failure is reported rather than thrown - another app owning the combination is a
    /// normal condition, not an error in this app.
    /// </summary>
    public OpResult Register(string gesture)
    {
        if (_disposed) return OpResult.Failure("The hotkey service has been shut down.");

        Unregister();

        if (!TryParseGesture(gesture, out var modifiers, out var key, out var parseError))
        {
            return OpResult.Failure($"'{gesture}' is not a valid shortcut: {parseError}");
        }

        var virtualKey = (uint)KeyInterop.VirtualKeyFromKey(key);

        // NoRepeat stops a held key from firing the action continuously.
        if (RegisterHotKey(_messageWindow.Handle, HotkeyId, modifiers | (uint)Modifiers.NoRepeat, virtualKey))
        {
            _registered = true;
            return OpResult.Success($"Global shortcut {gesture} is active.");
        }

        var error = Marshal.GetLastWin32Error();

        // ERROR_HOTKEY_ALREADY_REGISTERED
        return error == 1409
            ? OpResult.Failure($"{gesture} is already used by another application, so it could not be registered. Choose a different combination in Settings.")
            : OpResult.Failure($"Windows refused to register {gesture} (error {error}).");
    }

    public void Unregister()
    {
        if (!_registered || _disposed) return;

        UnregisterHotKey(_messageWindow.Handle, HotkeyId);
        _registered = false;
    }

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == WM_HOTKEY && wParam.ToInt32() == HotkeyId)
        {
            handled = true;
            HotkeyPressed?.Invoke();
        }

        return IntPtr.Zero;
    }

    /// <summary>Parses "Ctrl+Alt+R" into modifier flags and a key.</summary>
    public static bool TryParseGesture(string gesture, out uint modifiers, out Key key, out string error)
    {
        modifiers = 0;
        key = Key.None;
        error = string.Empty;

        if (string.IsNullOrWhiteSpace(gesture))
        {
            error = "it is empty";
            return false;
        }

        var parsed = Modifiers.None;
        var parts = gesture.Split('+', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

        foreach (var part in parts)
        {
            switch (part.ToUpperInvariant())
            {
                case "CTRL":
                case "CONTROL":
                    parsed |= Modifiers.Control;
                    break;
                case "ALT":
                    parsed |= Modifiers.Alt;
                    break;
                case "SHIFT":
                    parsed |= Modifiers.Shift;
                    break;
                case "WIN":
                case "WINDOWS":
                    parsed |= Modifiers.Win;
                    break;
                default:
                    if (!Enum.TryParse<Key>(part, ignoreCase: true, out var parsedKey) || parsedKey == Key.None)
                    {
                        error = $"'{part}' is not a recognised key";
                        return false;
                    }

                    if (key != Key.None)
                    {
                        error = "it names more than one key";
                        return false;
                    }

                    key = parsedKey;
                    break;
            }
        }

        if (key == Key.None)
        {
            error = "no key was given";
            return false;
        }

        if (parsed == Modifiers.None)
        {
            error = "a global shortcut needs at least one modifier (Ctrl, Alt, Shift or Win)";
            return false;
        }

        modifiers = (uint)parsed;
        return true;
    }

    public void Dispose()
    {
        if (_disposed) return;

        Unregister();
        _disposed = true;

        _messageWindow.RemoveHook(WndProc);
        _messageWindow.Dispose();
    }
}
