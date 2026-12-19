using System.Windows;

namespace Wafl.Injection;

/// <summary>
/// The platform side-effects <see cref="TextInjector"/> needs but can't run under test: reading the
/// foreground window class, touching the clipboard, and synthesising keystrokes via <c>SendInput</c>.
/// Seaming these behind an interface keeps the terminal-aware path-selection in <see cref="TextInjector"/>
/// unit-testable — a fake records which path ran without typing into the real desktop. The production
/// implementation is <see cref="WindowsTextInjectionPlatform"/>.
/// </summary>
internal interface ITextInjectionPlatform
{
    /// <summary>
    /// The window class of the current foreground window, or the empty string when there is no
    /// foreground window or its class can't be read. Drives the terminal-vs-GUI path choice.
    /// </summary>
    string ForegroundWindowClass();

    /// <summary>
    /// The current foreground window's handle, or <see cref="IntPtr.Zero"/> when there is none. Used
    /// to tell whether a dictation continues the previous one (see <see cref="DictationSpacing"/>).
    /// </summary>
    IntPtr ForegroundWindowHandle();

    /// <summary>
    /// Returns false for an unreadable clipboard. A successful null snapshot means empty.
    /// </summary>
    bool TrySnapshotClipboard(out DataObject? snapshot);

    uint ClipboardSequence { get; }

    /// <summary>
    /// Sets the clipboard to the given plain text, flagged so Windows clipboard history, cloud
    /// clipboard sync and clipboard managers skip it (see <see cref="TextInjector.ExcludeFromClipboardHistory"/>).
    /// </summary>
    void SetClipboardText(string text);

    /// <summary>Synthesises the Ctrl+V paste chord, clearing any held Win key first.</summary>
    void SendCtrlV();

    /// <summary>Types <paramref name="text"/> as Unicode keystrokes, leaving the clipboard untouched.</summary>
    void SendUnicode(string text);

    /// <summary>
    /// Runs cleanup on the UI thread after the target has had time to read the paste.
    /// </summary>
    void AfterPaste(Action cleanup);

    /// <summary>Restore previous contents, or clear an originally empty clipboard.</summary>
    void RestoreClipboard(DataObject? snapshot);
}
