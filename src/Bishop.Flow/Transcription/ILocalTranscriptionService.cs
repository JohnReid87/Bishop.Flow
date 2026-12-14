namespace Bishop.Flow.Transcription;

/// <summary>
/// The full surface the app host drives on an on-device transcription engine: the pipeline's
/// <see cref="ITranscriptionService"/> plus model download/warm-up lifecycle events and the
/// resolved-backend description the settings window shows. Implemented by
/// <see cref="WhisperTranscriptionService"/> and <see cref="ParakeetTranscriptionService"/>, so the
/// host treats either engine identically.
/// </summary>
internal interface ILocalTranscriptionService : ITranscriptionService, IDisposable
{
    /// <summary>Raised when a background model download begins, carrying the approximate total size.</summary>
    event EventHandler<ModelDownloadProgressEventArgs>? DownloadStarted;

    /// <summary>Raised (throttled) as a background model download advances.</summary>
    event EventHandler<ModelDownloadProgressEventArgs>? DownloadProgressChanged;

    /// <summary>Raised when the first-run model download fails (typically: offline).</summary>
    event EventHandler? ModelDownloadFailed;

    /// <summary>Raised when the on-disk model is present but fails to load.</summary>
    event EventHandler? ModelLoadFailed;

    /// <summary>
    /// Completes with a human-readable description of the inference backend once warm-up succeeds
    /// (e.g. "GPU (CUDA)" or "CPU (sherpa-onnx, 8 threads)"), or faults if warm-up fails.
    /// </summary>
    Task<string> BackendDescription { get; }

    /// <summary>
    /// Ensures the model is on disk (downloading it on a cache miss) and loads it warm. Failures are
    /// surfaced through the events above rather than thrown. A no-op once ready.
    /// </summary>
    Task WarmUpAsync();
}
