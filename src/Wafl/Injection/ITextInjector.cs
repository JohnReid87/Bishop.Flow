namespace Wafl.Injection;

/// <summary>
/// Drops a transcript into whatever field currently has focus. The seam the dictation pipeline
/// depends on, so the orchestration can be exercised with a fake injector that records the text
/// instead of touching the clipboard or synthesising keystrokes.
/// </summary>
internal interface ITextInjector
{
    /// <summary>
    /// Injects <paramref name="text"/> into the focused field. Null/blank text is ignored.
    /// <paramref name="joinsPrevious"/> means it starts with a joining replacement (such as
    /// <c>/</c>), so it never gets a space to separate it from the previous dictation.
    /// </summary>
    void Inject(string? text, bool joinsPrevious = false);
}
