using System.Diagnostics.CodeAnalysis;
using System.Runtime.InteropServices;
using System.Windows.Interop;
using Serilog;

namespace Bishop.Flow.Input;

/// <summary>
/// A system-wide key combination registered with Win32 <c>RegisterHotKey</c>, delivered to a hidden
/// message-only window on the UI thread. Windows consumes the chord, so the focused app never sees
/// it. Registration fails when another app already owns the chord; the caller surfaces that.
/// </summary>
/// <remarks>
/// Pure Win32 glue with no branching worth a fake, so it is excluded from coverage like the app's
/// other OS shell parts. The chord parsing and the release wait it feeds are tested separately.
/// </remarks>
[ExcludeFromCodeCoverage]
internal sealed class GlobalHotkey : IDisposable
{
    private const int WmHotkey = 0x0312;
    private const uint ModNoRepeat = 0x4000; // one WM_HOTKEY per press, not one per auto-repeat
    private const int HotkeyId = 1;

    private static readonly IntPtr HwndMessage = new(-3);

    private readonly HwndSource _window;
    private HotkeyChord? _registered;

    public GlobalHotkey()
    {
        _window = new HwndSource(new HwndSourceParameters("BishopFlowHotkey") { ParentWindow = HwndMessage });
        _window.AddHook(WndProc);
    }

    /// <summary>Raised on the UI thread each time the registered chord is pressed.</summary>
    public event EventHandler? Pressed;

    /// <summary>Registers <paramref name="chord"/>, replacing any earlier one. Returns <c>false</c> if
    /// another app already owns it.</summary>
    public bool Register(HotkeyChord chord)
    {
        Unregister();
        if (!RegisterHotKey(_window.Handle, HotkeyId, (uint)chord.Modifiers | ModNoRepeat, (uint)chord.VirtualKey))
        {
            Log.Warning("Could not register global hotkey {Chord} (Win32 error {Error})", chord, Marshal.GetLastWin32Error());
            return false;
        }

        _registered = chord;
        Log.Information("Registered global hotkey {Chord}", chord);
        return true;
    }

    /// <summary>Releases the chord, if registered, so other apps (or a capture box) can receive it.</summary>
    public void Unregister()
    {
        if (_registered is not null)
        {
            UnregisterHotKey(_window.Handle, HotkeyId);
            _registered = null;
        }
    }

    public void Dispose()
    {
        Unregister();
        _window.Dispose();
    }

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == WmHotkey && wParam.ToInt32() == HotkeyId)
        {
            handled = true;
            Pressed?.Invoke(this, EventArgs.Empty);
        }

        return IntPtr.Zero;
    }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool RegisterHotKey(IntPtr hWnd, int id, uint fsModifiers, uint vk);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool UnregisterHotKey(IntPtr hWnd, int id);
}
