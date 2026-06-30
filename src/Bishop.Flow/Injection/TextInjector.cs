using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Threading;
using Serilog;

namespace Bishop.Flow.Injection;

/// <summary>
/// Drops a transcript into whatever field currently has focus. The path is chosen by the focused
/// window's class: recognised terminals (Windows Terminal, legacy console/conhost) get the text
/// typed as Unicode keystrokes via <c>SendInput</c>, because terminals don't bind Ctrl+V to paste
/// so a synthesised paste is a silent no-op there. Every other window falls back to setting the
/// clipboard and synthesising Ctrl+V, which lands reliably across GUI targets — editors, Slack,
/// Notepad — regardless of input-rate or IME quirks.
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
    private const uint KEYEVENTF_UNICODE = 0x0004;

    /// <summary>
    /// Window classes treated as terminals — routed through Unicode keystroke typing rather than
    /// clipboard + Ctrl+V, which terminals leave unbound. <c>CASCADIA_HOSTING_WINDOW_CLASS</c> is
    /// Windows Terminal; <c>ConsoleWindowClass</c> covers the legacy console host (conhost /
    /// OpenConsole), i.e. cmd or PowerShell in a classic console window.
    /// </summary>
    private static readonly string[] TerminalWindowClasses =
    [
        "CASCADIA_HOSTING_WINDOW_CLASS",
        "ConsoleWindowClass",
    ];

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
    /// Injects <paramref name="text"/> into the focused field. The path is chosen by the foreground
    /// window's class: recognised terminals are typed as Unicode keystrokes (leaving the clipboard
    /// untouched); every other window gets clipboard + Ctrl+V with snapshot/restore. Null, empty, or
    /// whitespace-only text is ignored. Runs on the STA UI thread because the clipboard path needs it.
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
                string windowClass = GetForegroundWindowClass();
                if (IsTerminalWindowClass(windowClass))
                {
                    InjectAsUnicode(text, windowClass);
                }
                else
                {
                    InjectViaClipboard(text, windowClass);
                }
            }
            catch (Exception ex)
            {
                Log.Error(ex, "Text injection failed");
            }
        });
    }

    /// <summary>
    /// Sets <paramref name="text"/> on the clipboard and pastes it with Ctrl+V, snapshotting the
    /// prior clipboard contents first and restoring them once the paste has had time to land. This
    /// is the default path for any non-terminal (GUI) window.
    /// </summary>
    private void InjectViaClipboard(string text, string windowClass)
    {
        DataObject? snapshot = SnapshotClipboard();
        Clipboard.SetText(text);
        SendCtrlV();
        Log.Information(
            "Injected transcript ({Length} chars) via clipboard+Ctrl+V (window class {WindowClass})",
            text.Length,
            windowClass);
        ScheduleClipboardRestore(snapshot);
    }

    /// <summary>
    /// Types <paramref name="text"/> into a terminal as Unicode keystrokes via a single
    /// <c>SendInput</c> batch, leaving the clipboard untouched. Embedded newlines are flattened to
    /// spaces first so a stray line break can't submit the prompt early.
    /// </summary>
    private static void InjectAsUnicode(string text, string windowClass)
    {
        string flattened = FlattenNewlines(text);
        SendUnicode(flattened);
        Log.Information(
            "Injected transcript ({Length} chars) via Unicode typing (terminal window class {WindowClass})",
            flattened.Length,
            windowClass);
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

    /// <summary>
    /// Returns the window class of the current foreground window, or the empty string when there is
    /// no foreground window or its class can't be read. Used to pick the injection path.
    /// </summary>
    private static string GetForegroundWindowClass()
    {
        IntPtr hwnd = GetForegroundWindow();
        if (hwnd == IntPtr.Zero)
        {
            return string.Empty;
        }

        var buffer = new StringBuilder(256);
        int length = GetClassName(hwnd, buffer, buffer.Capacity);
        return length > 0 ? buffer.ToString() : string.Empty;
    }

    /// <summary>
    /// True when <paramref name="windowClass"/> is a recognised terminal (see
    /// <see cref="TerminalWindowClasses"/>), which is typed as Unicode keystrokes rather than pasted.
    /// Match is case-sensitive (Win32 class names are exact) and pure so the decision can be unit-tested.
    /// </summary>
    internal static bool IsTerminalWindowClass(string? windowClass) =>
        !string.IsNullOrEmpty(windowClass)
        && Array.IndexOf(TerminalWindowClasses, windowClass) >= 0;

    /// <summary>
    /// Flattens every <c>\r\n</c>, <c>\r</c>, and <c>\n</c> in <paramref name="text"/> to a single
    /// space so a stray newline can't submit a terminal prompt early. Pure so it can be unit-tested.
    /// </summary>
    internal static string FlattenNewlines(string text) =>
        text.Replace("\r\n", " ").Replace('\r', ' ').Replace('\n', ' ');

    /// <summary>
    /// Expands <paramref name="text"/> into a Unicode keystroke sequence: a keydown then keyup per
    /// UTF-16 code unit (so characters outside the BMP go out as their surrogate pair, which Windows
    /// reconstructs). Pure so the expansion can be unit-tested without sending input.
    /// </summary>
    internal static IReadOnlyList<(ushort ScanCode, bool KeyUp)> UnicodeKeystrokes(string text)
    {
        var keystrokes = new List<(ushort ScanCode, bool KeyUp)>(text.Length * 2);
        foreach (char c in text)
        {
            keystrokes.Add(((ushort)c, false));
            keystrokes.Add(((ushort)c, true));
        }

        return keystrokes;
    }

    /// <summary>
    /// Types <paramref name="text"/> as Unicode keystrokes through a single <c>SendInput</c> batch.
    /// Each unit is a <c>wVk = 0</c>, <c>wScan = unit</c> keyboard event flagged
    /// <c>KEYEVENTF_UNICODE</c> — so it injects the literal character regardless of layout and never
    /// lands as a hotkey chord.
    /// </summary>
    private static void SendUnicode(string text)
    {
        IReadOnlyList<(ushort ScanCode, bool KeyUp)> keystrokes = UnicodeKeystrokes(text);
        if (keystrokes.Count == 0)
        {
            return;
        }

        var inputs = new INPUT[keystrokes.Count];
        for (int i = 0; i < keystrokes.Count; i++)
        {
            inputs[i] = new INPUT
            {
                type = INPUT_KEYBOARD,
                u = new InputUnion
                {
                    ki = new KEYBDINPUT
                    {
                        wVk = 0,
                        wScan = keystrokes[i].ScanCode,
                        dwFlags = KEYEVENTF_UNICODE | (keystrokes[i].KeyUp ? KEYEVENTF_KEYUP : 0),
                    },
                },
            };
        }

        uint sent = SendInput((uint)inputs.Length, inputs, Marshal.SizeOf<INPUT>());
        if (sent != inputs.Length)
        {
            Log.Error("SendInput delivered {Sent} of {Total} Unicode keystrokes", sent, inputs.Length);
        }
    }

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

    [DllImport("user32.dll")]
    private static extern IntPtr GetForegroundWindow();

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern int GetClassName(IntPtr hWnd, StringBuilder lpClassName, int nMaxCount);
}
