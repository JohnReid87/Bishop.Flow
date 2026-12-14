using Whisper.net.Ggml;

namespace Bishop.Flow.Transcription;

/// <summary>
/// A selectable Whisper model: its persisted id (e.g. <c>large-v3-turbo</c>), a human-readable
/// display name for the settings UI, the <see cref="Whisper.net.Ggml.GgmlType"/> to download,
/// the on-disk cache file name, and the approximate download size in bytes. This is the
/// latency-vs-accuracy lever — smaller models transcribe faster but less accurately.
/// </summary>
/// <param name="SizeBytes">
/// Approximate GGML download size, used for the tray download tooltip and start balloon. The
/// Whisper.net downloader returns a bare stream with no reliable total, but GGML sizes are fixed and
/// few, so a per-model constant is more dependable than a Content-Length read. Decimal megabytes
/// (÷1,000,000) so 466,000,000 reads as "466 MB".
/// </param>
/// <param name="Quantization">
/// GGML quantization level to download. Defaults to <see cref="QuantizationType.NoQuantization"/>
/// (full precision); a quantized level (e.g. <see cref="QuantizationType.Q5_1"/>) trades a sliver of
/// accuracy for a smaller, faster-on-CPU model.
/// </param>
internal sealed record WhisperModel(
    string Id, string DisplayName, GgmlType GgmlType, string FileName, long SizeBytes,
    QuantizationType Quantization = QuantizationType.NoQuantization) : ISpeechModel
{
    /// <summary>
    /// Multilingual large-v3 with a distilled decoder — near-large accuracy at a fraction of the cost.
    /// The fastest engine on an NVIDIA GPU; the app pins language to English so the multilingual
    /// weights run English-only. Very slow on a CPU, where Parakeet is the better choice.
    /// </summary>
    public static readonly WhisperModel LargeV3Turbo = new("large-v3-turbo", "Whisper Large v3 Turbo — fastest on GPU", GgmlType.LargeV3Turbo, "ggml-large-v3-turbo.bin", 1_624_000_000);

    /// <summary>
    /// The one offered Whisper model. Tiny/Base/Small/Medium were dropped once Parakeet became the
    /// default: in the Dec 2026 spike each was slower or less accurate than Parakeet on a CPU, and than
    /// Turbo on a GPU. A saved id for a dropped model resolves to <see cref="SpeechModels.Default"/>.
    /// </summary>
    public static IReadOnlyList<WhisperModel> All { get; } = [LargeV3Turbo];
}
