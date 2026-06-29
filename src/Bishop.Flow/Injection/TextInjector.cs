using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Threading;
using Serilog;

namespace Bishop.Flow.Injection;

/// <summary>
/// Drops a transcript into whatever field currently has focus by setting the clipboard and
/// synthesising Ctrl+V through <c>SendInput</c>. Clipboard paste is used over a per-character
/// <c>SendInput</c> of the text because paste lands reliably across every target app — editors,
/// Slack, Notepad — regardless of input-rate or IME quirks.
/// </summary>
/// <remarks>
/// The clipboard is an STA resource, so <see cref="Inject"/> marshals the set onto the WPF UI
/// (STA) thread via <see cref="_dispatcher"/> before pasting. This clobbers the clipboard and
/// does not restore its prior contents — that is tracked separately.
/// </remarks>
public sealed class TextInjector
{
    private const ushort VK_CONTROL = 0x11;
    private const ushort VK_V = 0x56;
    private const uint INPUT_KEYBOARD = 1;
    private const uint KEYEVENTF_KEYUP = 0x0002;

    private readonly Dispatcher _dispatcher;

    public TextInjector(Dispatcher dispatcher) => _dispatcher = dispatcher;

    /// <summary>
    /// Sets <paramref name="text"/> on the clipboard (on the STA UI thread) and pastes it into
    /// the focused field with Ctrl+V. Null, empty, or whitespace-only text is ignored.
    /// </summary>
    public void Inject(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return;
        }

        _dispatcher.Invoke(() =>
        {
            try
            {
                Clipboard.SetText(text);
                SendCtrlV();
                Log.Information("Injected transcript ({Length} chars)", text.Length);
            }
            catch (Exception ex)
            {
                Log.Error(ex, "Text injection failed");
            }
        });
    }

    /// <summary>
    /// The virtual-key sequence that pastes via Ctrl+V: Ctrl down, V down, V up, Ctrl up.
    /// Split out from the native call so the ordering can be unit-tested without sending input.
    /// </summary>
    internal static IReadOnlyList<(ushort VirtualKey, bool KeyUp)> CtrlVSequence() =>
    [
        (VK_CONTROL, false),
        (VK_V, false),
        (VK_V, true),
        (VK_CONTROL, true),
    ];

    private static void SendCtrlV()
    {
        IReadOnlyList<(ushort VirtualKey, bool KeyUp)> sequence = CtrlVSequence();
        var inputs = new INPUT[sequence.Count];
        for (int i = 0; i < sequence.Count; i++)
        {
            inputs[i] = new INPUT
            {
                type = INPUT_KEYBOARD,
                u = new InputUnion
                {
                    ki = new KEYBDINPUT
                    {
                        wVk = sequence[i].VirtualKey,
                        dwFlags = sequence[i].KeyUp ? KEYEVENTF_KEYUP : 0,
                    },
                },
            };
        }

        uint sent = SendInput((uint)inputs.Length, inputs, Marshal.SizeOf<INPUT>());
        if (sent != inputs.Length)
        {
            Log.Error("SendInput delivered {Sent} of {Total} keystrokes", sent, inputs.Length);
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
