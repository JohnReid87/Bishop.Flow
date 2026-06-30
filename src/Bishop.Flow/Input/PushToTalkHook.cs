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
    private const int HC_ACTION = 0;
    private const int WM_KEYDOWN = 0x0100;
    private const int WM_KEYUP = 0x0101;
    private const int WM_SYSKEYDOWN = 0x0104;
    private const int WM_SYSKEYUP = 0x0105;
    private const int VK_RWIN = 0x5C;

    // KBDLLHOOKSTRUCT.flags bit set when the event was synthesised (e.g. our own SendInput releases)
    // rather than typed on a physical keyboard.
    private const int LLKHF_INJECTED = 0x10;

    // Byte offset of the flags field in KBDLLHOOKSTRUCT: vkCode (4) + scanCode (4) = 8.
    private const int KbdLlHookStructFlagsOffset = 8;

    // Windows silently removes a low-level hook whose callback overruns LowLevelHooksTimeout (300 ms by
    // default) and then delivers the keystroke un-swallowed — which is how a slow callback leaves the
    // PTT key logically stuck. The callback only raises events, so it should return in microseconds;
    // warn well below the OS ceiling so a machine that breaches it (a subscriber doing real work on this
    // thread instead of marshalling off it) shows up in the log.
    private static readonly TimeSpan CallbackWarnThreshold = TimeSpan.FromMilliseconds(50);

    // The virtual-key code this hook treats as push-to-talk. Configurable so the user can rebind.
    private readonly int _pttKey;

    // Releases the Win keys after each PTT release and on dispose, as a safety net against a rare
    // hook timeout leaving the PTT key logically held. Injected so tests can verify the behaviour
    // without sending real input.
    private readonly IKeyReleaser _keyReleaser;

    // The native hook seam (install / uninstall / chain). Injected so tests can drive the
    // install/dispose/callback paths with a fake instead of the real keyboard subsystem.
    private readonly IKeyboardHook _hook;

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
        : this(pushToTalkKey, new KeyReleaser(), new Win32KeyboardHook())
    {
    }

    // Test seam: lets the unit tests supply a fake releaser so the auto-release on PTT release/dispose
    // can be asserted without SendInput touching the host's real keyboard state.
    internal PushToTalkHook(int pushToTalkKey, IKeyReleaser keyReleaser)
        : this(pushToTalkKey, keyReleaser, new Win32KeyboardHook())
    {
    }

    // Test seam: also fakes the native hook so Install/Dispose/HookCallback can run without touching
    // the real keyboard subsystem.
    internal PushToTalkHook(int pushToTalkKey, IKeyReleaser keyReleaser, IKeyboardHook hook)
    {
        _pttKey = pushToTalkKey;
        _keyReleaser = keyReleaser;
        _hook = hook;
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

        _hookHandle = _hook.Install(_proc);
    }

    // Internal (not private) so tests can drive the marshalling + timing wrapper directly with a
    // crafted KBDLLHOOKSTRUCT pointer, rather than only the inner ProcessKey decision logic.
    internal IntPtr HookCallback(int nCode, IntPtr wParam, IntPtr lParam)
    {
        long startTimestamp = Stopwatch.GetTimestamp();
        try
        {
            // KBDLLHOOKSTRUCT.vkCode is the first field, so it sits at the start of lParam; the flags
            // field (carrying LLKHF_INJECTED) sits a further two DWORDs in.
            if (nCode == HC_ACTION)
            {
                int vkCode = Marshal.ReadInt32(lParam);
                bool isInjected = (Marshal.ReadInt32(lParam, KbdLlHookStructFlagsOffset) & LLKHF_INJECTED) != 0;
                if (ProcessKey((int)wParam, vkCode, isInjected))
                {
                    // Non-zero swallows the key: it never reaches the focused app or the shell,
                    // which is what suppresses the Start-menu-on-tap.
                    return 1;
                }
            }

            return _hook.CallNext(_hookHandle, nCode, wParam, lParam);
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
    /// Decision logic for a single keyboard message, split out from the native callback so the
    /// down/up/auto-repeat behaviour can be unit-tested without installing a hook. Raises the PTT
    /// events and returns <c>true</c> when the key should be swallowed.
    /// </summary>
    /// <param name="isInjected">
    /// <c>true</c> when the event was synthesised (LLKHF_INJECTED) rather than physically typed.
    /// Injected events are always passed through un-swallowed so the app's own <c>SendInput</c>
    /// releases reach the OS — without this, our defensive Win-key release would be swallowed by our
    /// own hook and never clear a stuck key.
    /// </param>
    internal bool ProcessKey(int message, int vkCode, bool isInjected = false)
    {
        if (isInjected || vkCode != _pttKey)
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
                    // Safety net: even though the user just released the PTT key, a prior hook timeout
                    // could have leaked a Win-key-down un-swallowed. Clear both Win keys so the next
                    // keystroke can't land as Win+<something>.
                    _keyReleaser.Release(KeyReleaser.WinKeys);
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

        // Release the Win keys before tearing the hook down: on exit the app must not leave a key it
        // controls logically held. Done while the hook is still installed so the injected key-ups pass
        // through it (LLKHF_INJECTED) rather than being swallowed.
        _keyReleaser.Release(KeyReleaser.WinKeys);

        if (_hookHandle != IntPtr.Zero)
        {
            _hook.Uninstall(_hookHandle);
            _hookHandle = IntPtr.Zero;
        }
    }
}
