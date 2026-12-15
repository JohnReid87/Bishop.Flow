namespace Wafl.Transcription;

/// <summary>
/// Turns an in-memory WAV into raw text. The seam the dictation pipeline depends on, so the
/// orchestration can be exercised with a fake transcriber that returns canned text without
/// loading a speech model.
/// </summary>
internal interface ITranscriptionService
{
    /// <summary>Whether the model is loaded and ready to transcribe. PTT stays inert until true.</summary>
    bool IsReady { get; }

    /// <summary>Raised once the model is loaded and warm.</summary>
    event EventHandler? ModelReady;

    /// <summary>Transcribes <paramref name="wav"/>, returning the text or <c>null</c> when not ready or on failure.</summary>
    Task<string?> TranscribeAsync(byte[] wav);

    /// <summary>
    /// How sure the model was of each word of the last transcription, or <c>null</c> if it's no longer
    /// held (each transcription can be read once). Called after the paste, off the dictation path.
    /// </summary>
    IReadOnlyList<ScoredWord>? TakeLastWords();
}
