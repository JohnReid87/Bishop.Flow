using System.IO;
using System.Windows;
using System.Windows.Threading;
using Serilog;

namespace Wafl.Injection;

/// <summary>
/// Drops a transcript into whatever field currently has focus. The path is chosen by the focused
/// window's class: recognised terminals (Windows Terminal, legacy console/conhost) get the text
/// typed as Unicode keystrokes via <c>SendInput</c>, because terminals don't bind Ctrl+V to paste
/// so a synthesised paste is a silent no-op there. Every other window falls back to setting the
/// clipboard and synthesising Ctrl+V, which lands reliably across GUI targets — editors, Slack,
/// Notepad — regardless of input-rate or IME quirks.
/// </summary>
/// <remarks>
/// The clipboard is an STA resource, so <see cref="Inject"/> marshals the work onto the WPF UI
/// (STA) thread via <see cref="_dispatcher"/> before pasting. The platform side effects — reading
/// the foreground window class, clipboard access, and <c>SendInput</c> — are seamed behind
/// <see cref="ITextInjectionPlatform"/> so the path-selection here is unit-testable; the production
/// platform is <see cref="WindowsTextInjectionPlatform"/>. The prior clipboard contents are
/// snapshotted before the set and restored after a short delay — the restore is deferred because
/// the synthesised Ctrl+V reaches the target app asynchronously and reads the clipboard there,
/// so overwriting it immediately would race the paste and inject the wrong (old) content.
/// </remarks>
internal sealed class TextInjector : ITextInjector
{
    private const ushort VK_CONTROL = 0x11;
    private const ushort VK_LWIN = 0x5B;
    private const ushort VK_RWIN = 0x5C;
    private const ushort VK_V = 0x56;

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

    private readonly Dispatcher _dispatcher;
    private readonly ITextInjectionPlatform _platform;
    private readonly DictationSpacing _spacing;

    // UI thread only. Overlapping pastes share the original clipboard, never a transcript.
    private sealed record PendingPaste(uint Sequence, DataObject? Original);

    private PendingPaste? _pending;

    /// <param name="dispatcher">The WPF UI (STA) dispatcher the clipboard work runs on.</param>
    /// <param name="spacing">
    /// Adds the space between back-to-back dictations. Owned by the host so the push-to-talk hook can
    /// reset it on other input.
    /// </param>
    public TextInjector(Dispatcher dispatcher, DictationSpacing spacing)
        : this(dispatcher, new WindowsTextInjectionPlatform(dispatcher), spacing)
    {
    }

    internal TextInjector(Dispatcher dispatcher, ITextInjectionPlatform platform, DictationSpacing? spacing = null)
    {
        _dispatcher = dispatcher;
        _platform = platform;
        _spacing = spacing ?? new DictationSpacing();
    }

    /// <summary>
    /// Injects <paramref name="text"/> into the focused field, with a leading space when it continues
    /// the previous dictation (see <see cref="DictationSpacing"/>). The path is chosen by the foreground
    /// window's class: recognised terminals are typed as Unicode keystrokes (leaving the clipboard
    /// untouched); every other window gets clipboard + Ctrl+V with snapshot/restore. Null, empty, or
    /// whitespace-only text is ignored. Runs on the STA UI thread because the clipboard path needs it.
    /// </summary>
    public void Inject(string? text, bool joinsPrevious = false)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return;
        }

        _dispatcher.Invoke(() =>
        {
            try
            {
                string windowClass = _platform.ForegroundWindowClass();
                string spaced = _spacing.Apply(text, _platform.ForegroundWindowHandle(), joinsPrevious);
                if (IsTerminalWindowClass(windowClass))
                {
                    InjectAsUnicode(spaced, windowClass);
                }
                else
                {
                    InjectViaClipboard(spaced, windowClass);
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
        DataObject? snapshot;
        if (_pending is { } prior && prior.Sequence == _platform.ClipboardSequence)
        {
            snapshot = prior.Original;
        }
        else if (!_platform.TrySnapshotClipboard(out snapshot))
        {
            InjectAsUnicode(text, windowClass);
            return;
        }

        _platform.SetClipboardText(text);
        var paste = new PendingPaste(_platform.ClipboardSequence, snapshot);
        _pending = paste;
        try
        {
            _platform.SendCtrlV();
            Log.Information(
                "Injected transcript ({Length} chars) via clipboard+Ctrl+V (window class {WindowClass})",
                text.Length,
                windowClass);
        }
        finally
        {
            _platform.AfterPaste(() => FinishPaste(paste));
        }
    }

    private void FinishPaste(PendingPaste paste)
    {
        if (!ReferenceEquals(_pending, paste))
        {
            return;
        }

        _pending = null;
        if (paste.Sequence != 0 && paste.Sequence == _platform.ClipboardSequence)
        {
            _platform.RestoreClipboard(paste.Original);
        }
    }

    /// <summary>
    /// Types <paramref name="text"/> into a terminal as Unicode keystrokes, leaving the clipboard
    /// untouched. Embedded newlines are flattened to spaces first so a stray line break can't submit
    /// the prompt early.
    /// </summary>
    private void InjectAsUnicode(string text, string windowClass)
    {
        string flattened = FlattenNewlines(text);
        _platform.SendUnicode(flattened);
        Log.Information(
            "Injected transcript ({Length} chars) via Unicode typing (terminal window class {WindowClass})",
            flattened.Length,
            windowClass);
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
    /// Clipboard formats that tell Windows and well-behaved clipboard tools to leave our writes alone:
    /// <c>ExcludeClipboardContentFromMonitorProcessing</c> (clipboard managers and history skip it) and
    /// the DWORD-0 <c>CanIncludeInClipboardHistory</c> / <c>CanUploadToCloudClipboard</c> pair (Win+V
    /// history and cross-device cloud sync). Every transcript is pasted through the clipboard, so
    /// without these each one would be kept in history and, with cloud clipboard on, synced off the
    /// machine.
    /// </summary>
    internal static readonly IReadOnlyList<string> PrivateClipboardFormats =
    [
        "ExcludeClipboardContentFromMonitorProcessing",
        "CanIncludeInClipboardHistory",
        "CanUploadToCloudClipboard",
    ];

    /// <summary>
    /// Marks <paramref name="data"/> with <see cref="PrivateClipboardFormats"/>, each a DWORD of zero,
    /// and returns it. Applied to the transcript and to the restored prior clipboard (which is already
    /// in the user's history from when they copied it, so restoring it must not add a duplicate).
    /// </summary>
    internal static DataObject ExcludeFromClipboardHistory(DataObject data)
    {
        foreach (string format in PrivateClipboardFormats)
        {
            data.SetData(format, new MemoryStream(new byte[sizeof(uint)]));
        }

        return data;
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
}
