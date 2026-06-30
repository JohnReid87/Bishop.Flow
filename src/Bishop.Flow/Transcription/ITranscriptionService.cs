namespace Bishop.Flow.Transcription;

/// <summary>
/// Turns an in-memory WAV into raw text. The seam the dictation pipeline depends on, so the
/// orchestration can be exercised with a fake transcriber that returns canned text without
/// loading a Whisper model.
/// </summary>
internal interface ITranscriptionService
{
    /// <summary>Whether the model is loaded and ready to transcribe. PTT stays inert until true.</summary>
    bool IsReady { get; }

    /// <summary>Raised once the model is loaded and warm.</summary>
    event EventHandler? ModelReady;

    /// <summary>Transcribes <paramref name="wav"/>, returning the text or <c>null</c> when not ready or on failure.</summary>
    Task<string?> TranscribeAsync(byte[] wav);
}
