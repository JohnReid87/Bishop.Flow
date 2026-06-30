using System.Windows;

namespace Bishop.Flow.Injection;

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
    /// A detached snapshot of the current clipboard contents, or <c>null</c> when the clipboard is
    /// empty or unreadable (callers treat <c>null</c> as "nothing to restore").
    /// </summary>
    DataObject? SnapshotClipboard();

    /// <summary>Sets the clipboard to the given plain text.</summary>
    void SetClipboardText(string text);

    /// <summary>Synthesises the Ctrl+V paste chord, clearing any held Win key first.</summary>
    void SendCtrlV();

    /// <summary>Types <paramref name="text"/> as Unicode keystrokes, leaving the clipboard untouched.</summary>
    void SendUnicode(string text);

    /// <summary>
    /// Restores <paramref name="snapshot"/> to the clipboard after a short delay, so the restore does
    /// not race the in-flight paste reading the transcript.
    /// </summary>
    void RestoreClipboard(DataObject snapshot);
}
