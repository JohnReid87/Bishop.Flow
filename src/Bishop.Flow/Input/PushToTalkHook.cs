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
internal sealed class PushToTalkHook : IDisposable
{
    private const int HC_ACTION = 0;
    private const int VK_RWIN = 0x5C;

    // KBDLLHOOKSTRUCT.flags bit set when the event was synthesised (e.g. our own SendInput releases)
    // rather than typed on a physical keyboard. Set for both our own and foreign injected input, so on
    // its own it can't tell the two apart — the dwExtraInfo signature below does.
    private const int LLKHF_INJECTED = 0x10;

    // KBDLLHOOKSTRUCT.flags bit set when the event was injected from a lower integrity level than the
    // hook. Read only by the #172 MB4 characterization spike; remove with that instrumentation.
    private const int LLKHF_LOWER_IL_INJECTED = 0x02;

    // KBDLLHOOKSTRUCT.flags bit set for extended keys (right-hand modifiers, nav cluster, etc.). Read
    // only by the #172 MB4 characterization spike; remove with that instrumentation.
    private const int LLKHF_EXTENDED = 0x01;

    // Byte offset of the scanCode field in KBDLLHOOKSTRUCT: it follows vkCode (4). Read only by the
    // #172 MB4 characterization spike; remove with that instrumentation.
    private const int KbdLlHookStructScanCodeOffset = 4;

    // Byte offset of the flags field in KBDLLHOOKSTRUCT: vkCode (4) + scanCode (4) = 8.
    private const int KbdLlHookStructFlagsOffset = 8;

    // Byte offset of the dwExtraInfo field in KBDLLHOOKSTRUCT (x64): vkCode (4) + scanCode (4) +
    // flags (4) + time (4) = 16. Carries the app's signature on our own SendInput events (see
    // KeyboardInput.InjectedEventSignature) and zero on foreign injected input.
    private const int KbdLlHookStructExtraInfoOffset = 16;

    // Windows silently removes a low-level hook whose callback overruns LowLevelHooksTimeout (300 ms by
    // default) and then delivers the keystroke un-swallowed — which is how a slow callback leaves the
    // PTT key logically stuck. The callback only raises events, so it should return in microseconds;
    // warn well below the OS ceiling so a machine that breaches it (a subscriber doing real work on this
    // thread instead of marshalling off it) shows up in the log.
    private static readonly TimeSpan CallbackWarnThreshold = TimeSpan.FromMilliseconds(50);

    // The push-to-talk key state machine (down/up/auto-repeat decisions). Owns the held state and the
    // configurable PTT key; this hook acts on its decisions (raise events, release keys, swallow).
    private readonly PttKeyGate _gate;

    // The configured PTT virtual-key code — the only key a hook timeout can leak, so the only one the
    // auto-release below clears after each PTT release and on dispose.
    private readonly ushort _pushToTalkKey;

    // Releases the configured PTT key after each PTT release and on dispose, as a safety net against a
    // rare hook timeout leaving that key logically held. Injected so tests can verify the behaviour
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
        _gate = new PttKeyGate(pushToTalkKey);
        _pushToTalkKey = (ushort)pushToTalkKey;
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
            // field (carrying LLKHF_INJECTED) sits a further two DWORDs in, and dwExtraInfo two DWORDs
            // beyond that. Self-injected = injected AND carrying our signature, which is the only input
            // the gate ignores; foreign injected input (unsigned) is treated as a real press.
            if (nCode == HC_ACTION)
            {
                int vkCode = Marshal.ReadInt32(lParam);
                int flags = Marshal.ReadInt32(lParam, KbdLlHookStructFlagsOffset);
                bool isInjected = (flags & LLKHF_INJECTED) != 0;
                IntPtr extraInfo = Marshal.ReadIntPtr(lParam, KbdLlHookStructExtraInfoOffset);
                bool isSelfInjected = isInjected && extraInfo == KeyboardInput.InjectedEventSignature;

                // #172 spike: throwaway diagnostic. Emit one always-on Information line per event,
                // BEFORE any gating, capturing the full raw hook fields so MB4 can be characterized and
                // an LWIN/RWIN mismatch read at a glance. A total absence of MB4 lines is itself the
                // diagnosis (it never reaches the LL keyboard hook). Remove once MB4 is characterized.
                int scanCode = Marshal.ReadInt32(lParam, KbdLlHookStructScanCodeOffset);
                Log.Information(
                    "PTT hook event {Message} vk=0x{Vk:X2} targetVk=0x{TargetVk:X2} scan=0x{Scan:X2} flags=0x{Flags:X} injected={Injected} lowerIlInjected={LowerIlInjected} extended={Extended} extraInfo=0x{ExtraInfo:X}",
                    MessageName((int)wParam), vkCode, _pushToTalkKey, scanCode, flags,
                    isInjected, (flags & LLKHF_LOWER_IL_INJECTED) != 0, (flags & LLKHF_EXTENDED) != 0,
                    extraInfo.ToInt64());

                if (ProcessKey((int)wParam, vkCode, isSelfInjected))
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

    // #172 spike: maps the wParam window message to its KEYDOWN/KEYUP/SYSKEYDOWN/SYSKEYUP name for the
    // diagnostic log line. Remove with the HookCallback instrumentation once MB4 is characterized.
    private static string MessageName(int message) => message switch
    {
        0x0100 => "KEYDOWN",
        0x0101 => "KEYUP",
        0x0104 => "SYSKEYDOWN",
        0x0105 => "SYSKEYUP",
        _ => $"0x{message:X4}",
    };

    /// <summary>
    /// Decision logic for a single keyboard message, split out from the native callback so the
    /// down/up/auto-repeat behaviour can be unit-tested without installing a hook. Raises the PTT
    /// events and returns <c>true</c> when the key should be swallowed.
    /// </summary>
    /// <param name="isSelfInjected">
    /// <c>true</c> only when the event was synthesised by this app — LLKHF_INJECTED set and
    /// <c>dwExtraInfo</c> carrying <see cref="KeyboardInput.InjectedEventSignature"/>. Self-injected
    /// events are always passed through un-swallowed so the app's own <c>SendInput</c> releases reach
    /// the OS — without this, our defensive Win-key release would be swallowed by our own hook and
    /// never clear a stuck key. Foreign injected input (unsigned) is treated as a real key press.
    /// </param>
    internal bool ProcessKey(int message, int vkCode, bool isSelfInjected = false)
    {
        switch (_gate.Evaluate(message, vkCode, isSelfInjected))
        {
            case PttKeyAction.Press:
                PttPressed?.Invoke(this, EventArgs.Empty);
                return true;

            case PttKeyAction.Release:
                PttReleased?.Invoke(this, EventArgs.Empty);
                // Safety net: even though the user just released the PTT key, a prior hook timeout
                // could have leaked its key-down un-swallowed. Clear the configured PTT key so it
                // can't stay logically held.
                _keyReleaser.Release([_pushToTalkKey]);
                return true;

            case PttKeyAction.Swallow:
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

        // Release the configured PTT key before tearing the hook down: on exit the app must not leave a
        // key it controls logically held. Done while the hook is still installed so the injected key-up
        // passes through it (LLKHF_INJECTED) rather than being swallowed.
        _keyReleaser.Release([_pushToTalkKey]);

        if (_hookHandle != IntPtr.Zero)
        {
            _hook.Uninstall(_hookHandle);
            _hookHandle = IntPtr.Zero;
        }
    }
}
