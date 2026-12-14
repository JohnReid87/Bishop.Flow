namespace Bishop.Flow.Transcription;

/// <summary>
/// Reports progress of a background model download: the model being fetched, how many bytes
/// have landed, and the model's approximate total size. Carried by both
/// <see cref="ILocalTranscriptionService.DownloadStarted"/> (with <see cref="BytesReceived"/> 0) and
/// <see cref="ILocalTranscriptionService.DownloadProgressChanged"/>.
/// </summary>
internal sealed class ModelDownloadProgressEventArgs(string modelId, long bytesReceived, long totalBytes)
    : EventArgs
{
    /// <summary>The persisted model id being downloaded (e.g. <c>parakeet-unified-gpu</c>).</summary>
    public string ModelId { get; } = modelId;

    /// <summary>Bytes written to disk so far.</summary>
    public long BytesReceived { get; } = bytesReceived;

    /// <summary>The model's approximate total download size in bytes.</summary>
    public long TotalBytes { get; } = totalBytes;
}
