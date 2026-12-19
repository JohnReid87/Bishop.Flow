using System.Diagnostics.CodeAnalysis;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Threading;
using Wafl.Input;
using Serilog;

namespace Wafl.Injection;

/// <summary>
/// The production <see cref="ITextInjectionPlatform"/>: the Win32/WPF boundary for text injection.
/// Wraps <c>GetForegroundWindow</c>/<c>GetClassName</c>, the STA clipboard, and the <c>SendInput</c>
/// keystroke batches. The path-selection and the pure keystroke/sequence builders live in
/// <see cref="TextInjector"/>; this class only performs the side effects they can't run under test.
/// </summary>
[ExcludeFromCodeCoverage]
internal sealed class WindowsTextInjectionPlatform : ITextInjectionPlatform
{
    private const ushort VK_LWIN = 0x5B;
    private const ushort VK_RWIN = 0x5C;
    private const uint KEYEVENTF_KEYUP = 0x0002;
    private const uint KEYEVENTF_UNICODE = 0x0004;

    /// <summary>High bit of a <see cref="GetAsyncKeyState"/> result: set while the key is down.</summary>
    private const short KeyDownMask = unchecked((short)0x8000);

    /// <summary>
    /// How long to wait after the synthesised Ctrl+V before restoring the prior clipboard
    /// contents. Long enough for the target app to have read the pasted transcript, short enough
    /// that a user pressing Ctrl+V again gets their own content back almost immediately.
    /// </summary>
    private static readonly TimeSpan ClipboardRestoreDelay = TimeSpan.FromMilliseconds(250);

    private readonly Dispatcher _dispatcher;

    public WindowsTextInjectionPlatform(Dispatcher dispatcher) => _dispatcher = dispatcher;

    /// <inheritdoc />
    public string ForegroundWindowClass()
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

    /// <inheritdoc />
    public IntPtr ForegroundWindowHandle() => GetForegroundWindow();

    /// <inheritdoc />
    public uint ClipboardSequence => GetClipboardSequenceNumber();

    public bool TrySnapshotClipboard(out DataObject? snapshot)
    {
        try
        {
            snapshot = TextInjector.CopyDataObject(Clipboard.GetDataObject());
            return snapshot is not null || CountClipboardFormats() == 0;
        }
        catch (Exception ex)
        {
            Log.Warning(ex, "Could not snapshot clipboard before injection; using Unicode input");
            snapshot = null;
            return false;
        }
    }

    /// <inheritdoc />
    public void SetClipboardText(string text) => CopyTranscript(text);

    internal static void CopyTranscript(string text)
    {
        var data = new DataObject();
        data.SetText(text, TextDataFormat.UnicodeText);
        Clipboard.SetDataObject(TextInjector.ExcludeFromClipboardHistory(data), copy: true);
    }

    /// <inheritdoc />
    public void SendCtrlV()
    {
        WarnIfWinKeyHeld();

        IReadOnlyList<(ushort VirtualKey, bool KeyUp)> sequence = TextInjector.CtrlVSequence();
        var events = new KeyboardInput.KeyboardEvent[sequence.Count];
        for (int i = 0; i < sequence.Count; i++)
        {
            events[i] = new KeyboardInput.KeyboardEvent(
                VirtualKey: sequence[i].VirtualKey,
                ScanCode: 0,
                Flags: sequence[i].KeyUp ? KEYEVENTF_KEYUP : 0);
        }

        uint sent = KeyboardInput.Send(events);
        if (sent != events.Length)
        {
            Log.Error("SendInput delivered {Sent} of {Total} keystrokes", sent, events.Length);
        }
    }

    /// <inheritdoc />
    public void SendUnicode(string text)
    {
        IReadOnlyList<(ushort ScanCode, bool KeyUp)> keystrokes = TextInjector.UnicodeKeystrokes(text);
        if (keystrokes.Count == 0)
        {
            return;
        }

        var events = new KeyboardInput.KeyboardEvent[keystrokes.Count];
        for (int i = 0; i < keystrokes.Count; i++)
        {
            events[i] = new KeyboardInput.KeyboardEvent(
                VirtualKey: 0,
                ScanCode: keystrokes[i].ScanCode,
                Flags: KEYEVENTF_UNICODE | (keystrokes[i].KeyUp ? KEYEVENTF_KEYUP : 0));
        }

        uint sent = KeyboardInput.Send(events);
        if (sent != events.Length)
        {
            Log.Error("SendInput delivered {Sent} of {Total} Unicode keystrokes", sent, events.Length);
        }
    }

    /// <inheritdoc />
    public void RestoreClipboard(DataObject? snapshot)
    {
        if (snapshot is null)
        {
            Clipboard.Clear();
        }
        else
        {
            Clipboard.SetDataObject(TextInjector.ExcludeFromClipboardHistory(snapshot), copy: true);
        }
    }

    public void AfterPaste(Action cleanup)
    {
        var timer = new DispatcherTimer(DispatcherPriority.Background, _dispatcher)
        {
            Interval = ClipboardRestoreDelay,
        };
        timer.Tick += (_, _) =>
        {
            timer.Stop();
            try
            {
                cleanup();
            }
            catch (Exception ex)
            {
                Log.Warning(ex, "Could not restore clipboard after injection");
            }
        };
        timer.Start();
    }

    /// <summary>
    /// Logs a warning when a Win key is held at paste time, naming which one. The leading
    /// <c>LWin↑ RWin↑</c> in <see cref="TextInjector.CtrlVSequence"/> clears it unconditionally
    /// regardless of this check — the warning only surfaces the (rare) condition under which the leak
    /// actually occurred.
    /// </summary>
    private static void WarnIfWinKeyHeld()
    {
        bool lwinDown = (GetAsyncKeyState(VK_LWIN) & KeyDownMask) != 0;
        bool rwinDown = (GetAsyncKeyState(VK_RWIN) & KeyDownMask) != 0;
        string? held = TextInjector.HeldWinKeyWarning(lwinDown, rwinDown);
        if (held is not null)
        {
            Log.Warning("{WinKey} held at paste time; clearing before Ctrl+V to avoid the audio selector", held);
        }
    }

    [DllImport("user32.dll")]
    private static extern short GetAsyncKeyState(int vKey);

    [DllImport("user32.dll")]
    private static extern uint GetClipboardSequenceNumber();

    [DllImport("user32.dll")]
    private static extern int CountClipboardFormats();

    [DllImport("user32.dll")]
    private static extern IntPtr GetForegroundWindow();

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern int GetClassName(IntPtr hWnd, StringBuilder lpClassName, int nMaxCount);
}
