using System.Diagnostics.CodeAnalysis;
using System.Runtime.InteropServices;

namespace Bishop.Flow.Input;

/// <summary>
/// The single owner of the low-level keyboard <c>SendInput</c> P/Invoke and the <c>INPUT</c> struct
/// family. Centralising the explicit struct layout here is the whole point: <c>SendInput</c> silently
/// rejects every event — returning 0 — when the <c>cbSize</c> we pass drifts from its own
/// <c>sizeof(INPUT)</c>, so the sizing must live in exactly one place rather than being duplicated and
/// fixed twice.
/// </summary>
// Pure SendInput P/Invoke marshaling with no extractable branch logic — exercising it means driving
// the real Win32 input queue. Excluded from coverage like the other platform shells.
[ExcludeFromCodeCoverage]
internal static class KeyboardInput
{
    private const uint INPUT_KEYBOARD = 1;

    /// <summary>
    /// Sentinel written to <c>KEYBDINPUT.dwExtraInfo</c> on every event this app synthesises, so the
    /// PTT hook can tell its own auto-release input — which must be ignored, or it would re-trigger
    /// dictation — from foreign injected input such as a firmware-remapped mouse button, which must be
    /// honoured. The value is the ASCII bytes of "Bishop"; any non-app injector leaves this field zero.
    /// </summary>
    internal static readonly IntPtr InjectedEventSignature = new(0x42_69_73_68_6F_70);

    /// <summary>
    /// One synthesised keyboard event. Callers set <see cref="VirtualKey"/> for a virtual-key press,
    /// or <see cref="ScanCode"/> with <c>KEYEVENTF_UNICODE</c> in <see cref="Flags"/> for a literal
    /// character; <see cref="Flags"/> carries the <c>KEYEVENTF_*</c> bits (key-up, Unicode) the caller
    /// composes.
    /// </summary>
    internal readonly record struct KeyboardEvent(ushort VirtualKey, ushort ScanCode, uint Flags);

    /// <summary>
    /// Sends <paramref name="events"/> as a single keyboard <c>SendInput</c> batch and returns the
    /// number of events the OS accepted. Callers compare the result against <c>events.Count</c> to
    /// detect a partial send. Empty input is a no-op returning 0.
    /// </summary>
    internal static uint Send(IReadOnlyList<KeyboardEvent> events)
    {
        if (events.Count == 0)
        {
            return 0;
        }

        var inputs = new INPUT[events.Count];
        for (int i = 0; i < events.Count; i++)
        {
            inputs[i] = new INPUT
            {
                type = INPUT_KEYBOARD,
                u = new InputUnion
                {
                    ki = new KEYBDINPUT
                    {
                        wVk = events[i].VirtualKey,
                        wScan = events[i].ScanCode,
                        dwFlags = events[i].Flags,
                        dwExtraInfo = InjectedEventSignature,
                    },
                },
            };
        }

        return SendInput((uint)inputs.Length, inputs, Marshal.SizeOf<INPUT>());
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
