using Serilog;

namespace Bishop.Flow.Input;

/// <summary>
/// Synthesises key-up events so the app can clear a modifier it may have left logically held —
/// most often the push-to-talk key after a rare hook timeout. Split behind an interface so the
/// hook's release behaviour can be unit-tested without sending real input.
/// </summary>
internal interface IKeyReleaser
{
    /// <summary>Sends a key-up for each virtual-key in <paramref name="virtualKeys"/>. A key-up on an
    /// already-released key is a harmless no-op.</summary>
    void Release(IReadOnlyList<ushort> virtualKeys);
}

/// <summary>
/// Releases keys through <c>SendInput</c>. The releases are injected events, so
/// <see cref="PushToTalkHook"/> passes injected keys through its hook (rather than swallowing them)
/// for these key-ups to actually reach the OS and clear the stuck key.
/// </summary>
internal sealed class KeyReleaser : IKeyReleaser
{
    public const ushort VK_SHIFT = 0x10;
    public const ushort VK_CONTROL = 0x11;
    public const ushort VK_MENU = 0x12; // Alt
    public const ushort VK_LWIN = 0x5B;
    public const ushort VK_RWIN = 0x5C;

    private const uint KEYEVENTF_KEYUP = 0x0002;

    /// <summary>The two Windows keys — the only modifiers the PTT hook itself can leak, so the only
    /// ones released automatically (cancelling a Ctrl/Shift/Alt the user is legitimately holding would
    /// be surprising).</summary>
    public static readonly IReadOnlyList<ushort> WinKeys = [VK_LWIN, VK_RWIN];

    /// <summary>Win/Ctrl/Shift/Alt — the full modifier set for the manual "release stuck keys" escape
    /// hatch, where the user has explicitly asked to clear everything.</summary>
    public static readonly IReadOnlyList<ushort> AllModifiers =
        [VK_LWIN, VK_RWIN, VK_CONTROL, VK_SHIFT, VK_MENU];

    // Sends the synthesised key-ups. Defaults to the real SendInput batch; injected so tests can
    // assert the composed events (and the partial-send error path) without touching the host keyboard.
    private readonly Func<IReadOnlyList<KeyboardInput.KeyboardEvent>, uint> _send;

    public KeyReleaser()
        : this(KeyboardInput.Send)
    {
    }

    internal KeyReleaser(Func<IReadOnlyList<KeyboardInput.KeyboardEvent>, uint> send)
    {
        _send = send;
    }

    public void Release(IReadOnlyList<ushort> virtualKeys)
    {
        if (virtualKeys.Count == 0)
        {
            return;
        }

        var events = new KeyboardInput.KeyboardEvent[virtualKeys.Count];
        for (int i = 0; i < virtualKeys.Count; i++)
        {
            events[i] = new KeyboardInput.KeyboardEvent(virtualKeys[i], 0, KEYEVENTF_KEYUP);
        }

        uint sent = _send(events);
        if (sent != events.Length)
        {
            Log.Error("SendInput released {Sent} of {Total} keys", sent, events.Length);
        }
    }
}
