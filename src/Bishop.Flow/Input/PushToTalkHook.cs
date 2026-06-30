using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using Serilog;

namespace Bishop.Flow.Input;

/// <summary>
/// A global low-level keyboard hook (<c>WH_KEYBOARD_LL</c>) that turns a configurable key
/// (Right Windows by default) into a push-to-talk trigger. The first key-down raises
/// <see cref="PttPressed"/> and the matching key-up raises <see cref="PttReleased"/>;
/// auto-repeat key-downs in between are ignored. The key is swallowed so it does nothing else —
/// in particular Right Windows no longer opens the Start menu on a tap.
/// </summary>
/// <remarks>
/// <para>
/// <c>WH_KEYBOARD_LL</c> is used over <c>RegisterHotKey</c> because only the low-level hook
/// exposes true hold semantics (separate key-down/key-up) needed for push-to-talk.
/// </para>
/// <para>
/// The callback must return immediately: it only raises events. Doing any real work
/// (capture, transcribe, inject) on the hook thread would block the whole keyboard system
/// for every keystroke on the machine. Subscribers must marshal to their own thread.
/// </para>
/// </remarks>
public sealed class PushToTalkHook : IDisposable
{
    private const int WH_KEYBOARD_LL = 13;
    private const int HC_ACTION = 0;
    private const int WM_KEYDOWN = 0x0100;
    private const int WM_KEYUP = 0x0101;
    private const int WM_SYSKEYDOWN = 0x0104;
    private const int WM_SYSKEYUP = 0x0105;
    private const int VK_RWIN = 0x5C;

    // Windows silently removes a low-level hook whose callback overruns LowLevelHooksTimeout (300 ms by
    // default) and then delivers the keystroke un-swallowed — which is how a slow callback leaves the
    // PTT key logically stuck. The callback only raises events, so it should return in microseconds;
    // warn well below the OS ceiling so a machine that breaches it (a subscriber doing real work on this
    // thread instead of marshalling off it) shows up in the log.
    private static readonly TimeSpan CallbackWarnThreshold = TimeSpan.FromMilliseconds(50);

    // The virtual-key code this hook treats as push-to-talk. Configurable so the user can rebind.
    private readonly int _pttKey;

    // Held in a field so the GC can't collect the delegate while the native hook still
    // holds a pointer to it — otherwise the callback would be reclaimed and crash the
    // process the next time a key is pressed.
    private readonly LowLevelKeyboardProc _proc;

    private IntPtr _hookHandle;
    private bool _isHeld;
    private bool _disposed;

    /// <summary>Raised once when Right Windows is first pressed (auto-repeat is ignored).</summary>
    public event EventHandler? PttPressed;

    /// <summary>Raised once when Right Windows is released after a press.</summary>
    public event EventHandler? PttReleased;

    /// <summary>
    /// Creates a hook bound to <paramref name="pushToTalkKey"/> (a virtual-key code). Defaults to
    /// Right Windows (<c>VK_RWIN</c>) when not specified.
    /// </summary>
    public PushToTalkHook(int pushToTalkKey = VK_RWIN)
    {
        _pttKey = pushToTalkKey;
        _proc = HookCallback;
    }

    /// <summary>
    /// Installs the system-wide hook. Must be called on a thread with a running message
    /// pump (e.g. the WPF UI thread); low-level hooks are dispatched through that pump.
    /// </summary>
    /// <exception cref="Win32Exception">The hook could not be installed.</exception>
    public void Install()
    {
        if (_hookHandle != IntPtr.Zero)
        {
            return;
        }

        using Process process = Process.GetCurrentProcess();
        using ProcessModule module = process.MainModule!;
        _hookHandle = SetWindowsHookEx(WH_KEYBOARD_LL, _proc, GetModuleHandle(module.ModuleName), 0);

        if (_hookHandle == IntPtr.Zero)
        {
            throw new Win32Exception(Marshal.GetLastWin32Error());
        }
    }

    private IntPtr HookCallback(int nCode, IntPtr wParam, IntPtr lParam)
    {
        long startTimestamp = Stopwatch.GetTimestamp();
        try
        {
            // KBDLLHOOKSTRUCT.vkCode is the first field, so it sits at the start of lParam.
            if (nCode == HC_ACTION && ProcessKey((int)wParam, Marshal.ReadInt32(lParam)))
            {
                // Non-zero swallows the key: it never reaches the focused app or the shell,
                // which is what suppresses the Start-menu-on-tap.
                return 1;
            }

            return CallNextHookEx(_hookHandle, nCode, wParam, lParam);
        }
        finally
        {
            TimeSpan elapsed = Stopwatch.GetElapsedTime(startTimestamp);
            if (elapsed > CallbackWarnThreshold)
            {
                Log.Warning(
                    "Keyboard-hook callback took {ElapsedMs:F1} ms to return (warn threshold {ThresholdMs:F0} ms); the PTT key risks being delivered un-swallowed",
                    elapsed.TotalMilliseconds, CallbackWarnThreshold.TotalMilliseconds);
            }
        }
    }

    /// <summary>
    /// Pure decision logic for a single keyboard message, split out from the native callback
    /// so the down/up/auto-repeat behaviour can be unit-tested without installing a hook.
    /// Raises the PTT events and returns <c>true</c> when the key should be swallowed.
    /// </summary>
    internal bool ProcessKey(int message, int vkCode)
    {
        if (vkCode != _pttKey)
        {
            return false;
        }

        switch (message)
        {
            case WM_KEYDOWN:
            case WM_SYSKEYDOWN:
                if (!_isHeld)
                {
                    _isHeld = true;
                    PttPressed?.Invoke(this, EventArgs.Empty);
                }

                return true;

            case WM_KEYUP:
            case WM_SYSKEYUP:
                if (_isHeld)
                {
                    _isHeld = false;
                    PttReleased?.Invoke(this, EventArgs.Empty);
                }

                return true;

            default:
                return false;
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;

        if (_hookHandle != IntPtr.Zero)
        {
            UnhookWindowsHookEx(_hookHandle);
            _hookHandle = IntPtr.Zero;
        }
    }

    private delegate IntPtr LowLevelKeyboardProc(int nCode, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll", CharSet = CharSet.Auto, SetLastError = true)]
    private static extern IntPtr SetWindowsHookEx(int idHook, LowLevelKeyboardProc lpfn, IntPtr hMod, uint dwThreadId);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool UnhookWindowsHookEx(IntPtr hhk);

    [DllImport("user32.dll")]
    private static extern IntPtr CallNextHookEx(IntPtr hhk, int nCode, IntPtr wParam, IntPtr lParam);

    [DllImport("kernel32.dll", CharSet = CharSet.Auto, SetLastError = true)]
    private static extern IntPtr GetModuleHandle(string lpModuleName);
}
