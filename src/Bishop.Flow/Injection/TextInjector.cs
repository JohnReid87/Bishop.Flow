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
/// (STA) thread via <see cref="_dispatcher"/> before pasting. The prior clipboard contents are
/// snapshotted before the set and restored after a short delay — the restore is deferred because
/// the synthesised Ctrl+V reaches the target app asynchronously and reads the clipboard there,
/// so overwriting it immediately would race the paste and inject the wrong (old) content.
/// </remarks>
public sealed class TextInjector : ITextInjector
{
    private const ushort VK_CONTROL = 0x11;
    private const ushort VK_LWIN = 0x5B;
    private const ushort VK_RWIN = 0x5C;
    private const ushort VK_V = 0x56;
    private const uint INPUT_KEYBOARD = 1;
    private const uint KEYEVENTF_KEYUP = 0x0002;

    /// <summary>High bit of a <see cref="GetAsyncKeyState"/> result: set while the key is down.</summary>
    private const short KeyDownMask = unchecked((short)0x8000);

    /// <summary>
    /// How long to wait after the synthesised Ctrl+V before restoring the prior clipboard
    /// contents. Long enough for the target app to have read the pasted transcript, short enough
    /// that a user pressing Ctrl+V again gets their own content back almost immediately.
    /// </summary>
    private static readonly TimeSpan ClipboardRestoreDelay = TimeSpan.FromMilliseconds(250);

    private readonly Dispatcher _dispatcher;

    public TextInjector(Dispatcher dispatcher) => _dispatcher = dispatcher;

    /// <summary>
    /// Sets <paramref name="text"/> on the clipboard (on the STA UI thread) and pastes it into
    /// the focused field with Ctrl+V. Null, empty, or whitespace-only text is ignored. The prior
    /// clipboard contents are snapshotted first and restored once the paste has had time to land.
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
                DataObject? snapshot = SnapshotClipboard();
                Clipboard.SetText(text);
                SendCtrlV();
                Log.Information("Injected transcript ({Length} chars)", text.Length);
                ScheduleClipboardRestore(snapshot);
            }
            catch (Exception ex)
            {
                Log.Error(ex, "Text injection failed");
            }
        });
    }

    /// <summary>
    /// Snapshots the current clipboard contents into a detached <see cref="DataObject"/> so they
    /// survive being clobbered by the transcript paste. Returns <c>null</c> when the clipboard is
    /// empty or cannot be read; callers treat that as "nothing to restore".
    /// </summary>
    private static DataObject? SnapshotClipboard()
    {
        try
        {
            return CopyDataObject(Clipboard.GetDataObject());
        }
        catch (Exception ex)
        {
            Log.Warning(ex, "Could not snapshot clipboard before injection; it will not be restored");
            return null;
        }
    }

    /// <summary>
    /// Copies every readable format off <paramref name="source"/> into a fresh
    /// <see cref="DataObject"/>. The clipboard's own <see cref="IDataObject"/> goes stale once the
    /// clipboard is overwritten, so the data must be pulled out eagerly here. Individual formats
    /// that fail to read are skipped rather than aborting the whole snapshot. Returns <c>null</c>
    /// when <paramref name="source"/> is null or yields no usable formats.
    /// </summary>
    internal static DataObject? CopyDataObject(IDataObject? source)
    {
        if (source is null)
        {
            return null;
        }

        var copy = new DataObject();
        bool any = false;
        foreach (string format in source.GetFormats())
        {
            try
            {
                object? data = source.GetData(format);
                if (data is not null)
                {
                    copy.SetData(format, data);
                    any = true;
                }
            }
            catch (Exception ex)
            {
                Log.Debug(ex, "Skipping unreadable clipboard format {Format} during snapshot", format);
            }
        }

        return any ? copy : null;
    }

    /// <summary>
    /// Restores <paramref name="snapshot"/> to the clipboard after <see cref="ClipboardRestoreDelay"/>
    /// so the deferred restore does not race the in-flight paste. No-op when there was nothing to
    /// snapshot.
    /// </summary>
    private void ScheduleClipboardRestore(DataObject? snapshot)
    {
        if (snapshot is null)
        {
            return;
        }

        var timer = new DispatcherTimer(DispatcherPriority.Background, _dispatcher)
        {
            Interval = ClipboardRestoreDelay,
        };
        timer.Tick += (_, _) =>
        {
            timer.Stop();
            try
            {
                Clipboard.SetDataObject(snapshot, copy: true);
                Log.Debug("Restored clipboard contents after injection");
            }
            catch (Exception ex)
            {
                Log.Warning(ex, "Could not restore clipboard after injection");
            }
        };
        timer.Start();
    }

    /// <summary>
    /// The virtual-key sequence that pastes via Ctrl+V: both Win keys up, then Ctrl down, V down,
    /// V up, Ctrl up. The leading <c>LWin↑ RWin↑</c> defensively clears a held/leaked Win key so the
    /// injected Ctrl+V cannot land as <c>Win+Ctrl+V</c> (the Windows audio-output selector); a key-up
    /// on an un-held key is a harmless no-op. Split out from the native call so the ordering can be
    /// unit-tested without sending input.
    /// </summary>
    internal static IReadOnlyList<(ushort VirtualKey, bool KeyUp)> CtrlVSequence() =>
    [
        (VK_LWIN, true),
        (VK_RWIN, true),
        (VK_CONTROL, false),
        (VK_V, false),
        (VK_V, true),
        (VK_CONTROL, true),
    ];

    /// <summary>
    /// Builds a warning message naming which Win key(s) are held, or <c>null</c> when neither is.
    /// A held Win key at paste time turns the injected Ctrl+V into Win+Ctrl+V; this surfaces the
    /// condition the leading key-ups clear. Pure so the decision can be unit-tested.
    /// </summary>
    internal static string? HeldWinKeyWarning(bool lwinDown, bool rwinDown) => (lwinDown, rwinDown) switch
    {
        (true, true) => "LWin and RWin",
        (true, false) => "LWin",
        (false, true) => "RWin",
        (false, false) => null,
    };

    private static void SendCtrlV()
    {
        WarnIfWinKeyHeld();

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

    /// <summary>
    /// Logs a warning when a Win key is held at paste time, naming which one. The leading
    /// <c>LWin↑ RWin↑</c> in <see cref="CtrlVSequence"/> clears it unconditionally regardless of this
    /// check — the warning only surfaces the (rare) condition under which the leak actually occurred.
    /// </summary>
    private static void WarnIfWinKeyHeld()
    {
        bool lwinDown = (GetAsyncKeyState(VK_LWIN) & KeyDownMask) != 0;
        bool rwinDown = (GetAsyncKeyState(VK_RWIN) & KeyDownMask) != 0;
        string? held = HeldWinKeyWarning(lwinDown, rwinDown);
        if (held is not null)
        {
            Log.Warning("{WinKey} held at paste time; clearing before Ctrl+V to avoid the audio selector", held);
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

    [DllImport("user32.dll")]
    private static extern short GetAsyncKeyState(int vKey);
}
