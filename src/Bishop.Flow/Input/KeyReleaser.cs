using System.Runtime.InteropServices;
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

    private const uint INPUT_KEYBOARD = 1;
    private const uint KEYEVENTF_KEYUP = 0x0002;

    /// <summary>The two Windows keys — the only modifiers the PTT hook itself can leak, so the only
    /// ones released automatically (cancelling a Ctrl/Shift/Alt the user is legitimately holding would
    /// be surprising).</summary>
    public static readonly IReadOnlyList<ushort> WinKeys = [VK_LWIN, VK_RWIN];

    /// <summary>Win/Ctrl/Shift/Alt — the full modifier set for the manual "release stuck keys" escape
    /// hatch, where the user has explicitly asked to clear everything.</summary>
    public static readonly IReadOnlyList<ushort> AllModifiers =
        [VK_LWIN, VK_RWIN, VK_CONTROL, VK_SHIFT, VK_MENU];

    public void Release(IReadOnlyList<ushort> virtualKeys)
    {
        if (virtualKeys.Count == 0)
        {
            return;
        }

        var inputs = new INPUT[virtualKeys.Count];
        for (int i = 0; i < virtualKeys.Count; i++)
        {
            inputs[i] = new INPUT
            {
                type = INPUT_KEYBOARD,
                u = new InputUnion
                {
                    ki = new KEYBDINPUT
                    {
                        wVk = virtualKeys[i],
                        dwFlags = KEYEVENTF_KEYUP,
                    },
                },
            };
        }

        uint sent = SendInput((uint)inputs.Length, inputs, Marshal.SizeOf<INPUT>());
        if (sent != inputs.Length)
        {
            Log.Error("SendInput released {Sent} of {Total} keys", sent, inputs.Length);
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct INPUT
    {
        public uint type;
        public InputUnion u;
    }

    // The union must carry all three input shapes even though only KEYBDINPUT is used: Windows
    // sizes INPUT to the largest member (MOUSEINPUT), and SendInput rejects every input — returning
    // 0 — when the cbSize we pass doesn't match its own sizeof(INPUT) (40 bytes on x64).
    [StructLayout(LayoutKind.Explicit)]
    private struct InputUnion
    {
        [FieldOffset(0)]
        public MOUSEINPUT mi;

        [FieldOffset(0)]
        public KEYBDINPUT ki;

        [FieldOffset(0)]
        public HARDWAREINPUT hi;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MOUSEINPUT
    {
        public int dx;
        public int dy;
        public uint mouseData;
        public uint dwFlags;
        public uint time;
        public IntPtr dwExtraInfo;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct KEYBDINPUT
    {
        public ushort wVk;
        public ushort wScan;
        public uint dwFlags;
        public uint time;
        public IntPtr dwExtraInfo;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct HARDWAREINPUT
    {
        public uint uMsg;
        public ushort wParamL;
        public ushort wParamH;
    }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern uint SendInput(uint nInputs, INPUT[] pInputs, int cbSize);
}
