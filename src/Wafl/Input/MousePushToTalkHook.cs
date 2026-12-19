using System.Diagnostics;
using System.Runtime.InteropServices;
using Serilog;

namespace Wafl.Input;

/// <summary>
/// A global low-level mouse hook (<c>WH_MOUSE_LL</c>) that turns a configurable mouse button (e.g. MB4)
/// into a push-to-talk trigger. The first button-down raises <see cref="PttPressed"/> and the matching
/// button-up raises <see cref="PttReleased"/>; the button is swallowed while held so its default action
/// (browser-back on MB4) does not fire during dictation. The mouse counterpart to
/// <see cref="PushToTalkHook"/>, sharing the <see cref="IPushToTalkHook"/> contract so the pipeline is
/// unchanged whichever trigger is configured.
/// </summary>
/// <remarks>
/// <para>
/// <c>WH_MOUSE_LL</c> is used over Raw Input because only the low-level hook can suppress the button
/// (return 1); Raw Input is observe-only, so MB4's default browser-back would still fire during PTT.
/// </para>
/// <para>
/// The callback must return immediately: it only raises events. It runs for every mouse event on the
/// machine (including the high-volume move stream), so doing real work here would stall the whole mouse
/// system. Subscribers must marshal to their own thread.
/// </para>
/// <para>
/// It also installs a low-level keyboard hook, only to turn Esc pressed while the button is held into
/// <see cref="PttCancelled"/> (see <see cref="EscapeCancelGate"/>). That hook passes every other key
/// straight on and raises nothing else: with a mouse trigger, typing still doesn't count as
/// <see cref="OtherInput"/>.
/// </para>
/// <para>
/// Unlike <see cref="PushToTalkHook"/> there is no defensive key-releaser: the app never synthesises
/// mouse input, and a physical button naturally emits its own up, so a swallowed button can't leave
/// anything logically stuck the way a leaked keyboard key-down can.
/// </para>
/// </remarks>
internal sealed class MousePushToTalkHook : IPushToTalkHook
{
    private const int HC_ACTION = 0;
    private const int WM_LBUTTONDOWN = 0x0201;
    private const int WM_RBUTTONDOWN = 0x0204;
    private const int WM_MBUTTONDOWN = 0x0207;
    private const int WM_XBUTTONDOWN = 0x020B;

    // Byte offset of the mouseData field in MSLLHOOKSTRUCT (x64): pt.x (4) + pt.y (4) = 8. Its high word
    // carries the XBUTTON discriminator the gate uses to tell the two thumb buttons apart.
    private const int MsllHookStructMouseDataOffset = 8;

    // Windows silently removes a low-level hook whose callback overruns LowLevelHooksTimeout (300 ms by
    // default) and then delivers the event un-swallowed. The callback only raises events, so it should
    // return in microseconds; warn well below the OS ceiling so a machine that breaches it shows up in
    // the log. Mirrors PushToTalkHook.
    private static readonly TimeSpan CallbackWarnThreshold = TimeSpan.FromMilliseconds(50);

    // The push-to-talk mouse-button state machine (down/up/repeat decisions). Owns the held state and
    // the configured button; this hook acts on its decisions (raise events, swallow).
    private readonly MouseButtonGate _gate;

    // The native hook seam (install / uninstall / chain). Injected so tests can drive the
    // install/dispose/callback paths with a fake instead of the real mouse subsystem.
    private readonly IMouseHook _hook;

    // The keyboard hook seam, for Esc-to-cancel while the button is held.
    private readonly IKeyboardHook _keyboardHook;

    private readonly EscapeCancelGate _cancelGate = new();

    public Func<bool>? CanCancel { get; set; }

    // Held in a field so the GC can't collect the delegate while the native hook still holds a pointer
    // to it — otherwise the callback would be reclaimed and crash the process on the next mouse event.
    private readonly LowLevelMouseProc _proc;

    // Held in a field for the same reason as _proc.
    private readonly LowLevelKeyboardProc _keyboardProc;

    private IntPtr _hookHandle;
    private IntPtr _keyboardHookHandle;
    private bool _disposed;

    /// <summary>Raised once when the configured mouse button is first pressed.</summary>
    public event EventHandler? PttPressed;

    /// <summary>Raised once when the configured mouse button is released after a press.</summary>
    public event EventHandler? PttReleased;

    /// <inheritdoc />
    public event EventHandler? PttCancelled;

    /// <inheritdoc />
    public event EventHandler? OtherInput;

    /// <summary>Creates a hook bound to <paramref name="button"/> (e.g. <see cref="PttMouseButton.XButton1"/>).</summary>
    public MousePushToTalkHook(PttMouseButton button)
        : this(button, new Win32MouseHook(), new Win32KeyboardHook())
    {
    }

    // Test seam: fakes the native hooks so Install/Dispose/HookCallback can run without touching the
    // real mouse or keyboard subsystem.
    internal MousePushToTalkHook(PttMouseButton button, IMouseHook hook, IKeyboardHook keyboardHook)
    {
        _gate = new MouseButtonGate(button);
        _hook = hook;
        _keyboardHook = keyboardHook;
        _proc = HookCallback;
        _keyboardProc = KeyboardHookCallback;
    }

    /// <summary>
    /// Installs the system-wide hook. Must be called on a thread with a running message pump (the WPF
    /// UI thread); low-level hooks are dispatched through that pump.
    /// </summary>
    /// <exception cref="Win32Exception">The hook could not be installed.</exception>
    public void Install()
    {
        if (_hookHandle != IntPtr.Zero)
        {
            return;
        }

        _hookHandle = _hook.Install(_proc);
        _keyboardHookHandle = _keyboardHook.Install(_keyboardProc);
    }

    // Internal (not private) so tests can drive the marshalling + timing wrapper directly with a crafted
    // MSLLHOOKSTRUCT pointer, rather than only the inner ProcessMouse decision logic.
    internal IntPtr HookCallback(int nCode, IntPtr wParam, IntPtr lParam)
    {
        long startTimestamp = Stopwatch.GetTimestamp();
        try
        {
            if (nCode == HC_ACTION)
            {
                int mouseData = Marshal.ReadInt32(lParam, MsllHookStructMouseDataOffset);
                if (ProcessMouse((int)wParam, mouseData))
                {
                    // Non-zero swallows the button: it never reaches the focused app or the shell, which
                    // is what suppresses MB4's default browser-back while it is held for dictation.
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
                    "Mouse-hook callback took {ElapsedMs:F1} ms to return (warn threshold {ThresholdMs:F0} ms); the PTT button risks being delivered un-swallowed",
                    elapsed.TotalMilliseconds, CallbackWarnThreshold.TotalMilliseconds);
            }
        }
    }

    // Internal so tests can drive it with a crafted KBDLLHOOKSTRUCT pointer, like HookCallback. Runs for
    // every keystroke on the machine, so it only reads the struct and asks the gate.
    internal IntPtr KeyboardHookCallback(int nCode, IntPtr wParam, IntPtr lParam)
    {
        if (nCode == HC_ACTION)
        {
            KeyboardHookEvent key = KeyboardHookEvent.Read(lParam);
            if (ProcessKey((int)wParam, key.VkCode, key.IsSelfInjected))
            {
                return 1;
            }
        }

        return _keyboardHook.CallNext(_keyboardHookHandle, nCode, wParam, lParam);
    }

    /// <summary>
    /// Decision logic for a single keyboard message: Esc while the button is held cancels the
    /// dictation. Returns <c>true</c> when the key should be swallowed.
    /// </summary>
    internal bool ProcessKey(int message, int vkCode, bool isSelfInjected = false)
    {
        switch (_cancelGate.Evaluate(message, vkCode, isSelfInjected, CanCancel?.Invoke() ?? _gate.IsHeld))
        {
            case CancelKeyAction.Cancel:
                PttCancelled?.Invoke(this, EventArgs.Empty);
                return true;

            case CancelKeyAction.Swallow:
                return true;

            default:
                return false;
        }
    }

    /// <summary>
    /// Decision logic for a single mouse message, split out from the native callback so the
    /// down/up/repeat behaviour can be unit-tested without installing a hook. Raises the PTT events and
    /// returns <c>true</c> when the button should be swallowed.
    /// </summary>
    internal bool ProcessMouse(int message, int mouseData)
    {
        switch (_gate.Evaluate(message, mouseData))
        {
            case PttKeyAction.Press:
                PttPressed?.Invoke(this, EventArgs.Empty);
                return true;

            case PttKeyAction.Release:
                PttReleased?.Invoke(this, EventArgs.Empty);
                return true;

            case PttKeyAction.Swallow:
                return true;

            default:
                // Any other button press may have moved the caret. Moves and wheel turns don't count.
                if (message is WM_LBUTTONDOWN or WM_RBUTTONDOWN or WM_MBUTTONDOWN or WM_XBUTTONDOWN)
                {
                    OtherInput?.Invoke(this, EventArgs.Empty);
                }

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
            _hook.Uninstall(_hookHandle);
            _hookHandle = IntPtr.Zero;
        }

        if (_keyboardHookHandle != IntPtr.Zero)
        {
            _keyboardHook.Uninstall(_keyboardHookHandle);
            _keyboardHookHandle = IntPtr.Zero;
        }
    }
}
