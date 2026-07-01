namespace Bishop.Flow.Transcription;

/// <summary>
/// Reports progress of a background Whisper model download: the model being fetched, how many bytes
/// have landed, and the model's approximate total size. Carried by both
/// <see cref="WhisperTranscriptionService.DownloadStarted"/> (with <see cref="BytesReceived"/> 0) and
/// <see cref="WhisperTranscriptionService.DownloadProgressChanged"/>.
/// </summary>
internal sealed class ModelDownloadProgressEventArgs(string modelId, long bytesReceived, long totalBytes)
    : EventArgs
{
    /// <summary>The persisted model id being downloaded (e.g. <c>small.en</c>).</summary>
    public string ModelId { get; } = modelId;

    /// <summary>Bytes written to disk so far.</summary>
    public long BytesReceived { get; } = bytesReceived;

    /// <summary>The model's approximate total download size in bytes.</summary>
    public long TotalBytes { get; } = totalBytes;
}
