namespace Bishop.Flow.Clips;

/// <summary>
/// Receives each finished dictation so it can be saved for benchmarking. The pipeline calls it after
/// the text has been pasted, so recording never adds to dictation latency.
/// </summary>
internal interface IClipRecorder
{
    /// <summary>
    /// Saves the clip if saving is switched on; otherwise does nothing. Never throws: a failure is
    /// logged, because a clip that can't be saved must not disturb dictation.
    /// </summary>
    Task RecordAsync(byte[] wav, string? transcript, TimeSpan transcribeTime);
}
