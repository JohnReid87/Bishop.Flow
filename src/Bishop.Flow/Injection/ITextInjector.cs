namespace Bishop.Flow.Injection;

/// <summary>
/// Drops a transcript into whatever field currently has focus. The seam the dictation pipeline
/// depends on, so the orchestration can be exercised with a fake injector that records the text
/// instead of touching the clipboard or synthesising keystrokes.
/// </summary>
internal interface ITextInjector
{
    /// <summary>Injects <paramref name="text"/> into the focused field. Null/blank text is ignored.</summary>
    void Inject(string? text);
}
