using Whisper.net.Ggml;

namespace Bishop.Flow.Transcription;

/// <summary>
/// One selectable Whisper model: its persisted id (e.g. <c>small.en</c>), a human-readable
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
    /// <summary>Smallest and fastest English model; lowest accuracy.</summary>
    public static readonly WhisperModel TinyEn = new("tiny.en", "Whisper Tiny — fastest", GgmlType.TinyEn, "ggml-tiny.en.bin", 75_000_000);

    /// <summary>Mid-size English model; balances speed and accuracy.</summary>
    public static readonly WhisperModel BaseEn = new("base.en", "Whisper Base — balanced", GgmlType.BaseEn, "ggml-base.en.bin", 142_000_000);

    /// <summary>
    /// Accurate English model that still runs comfortably on CPU; the default. Downloaded as the
    /// q5_1 quantized variant — roughly a third the size of full precision and cheaper to run on CPU,
    /// with negligible dictation-accuracy loss. The persisted id stays <c>small.en</c> so existing
    /// <c>settings.json</c> selections keep resolving here.
    /// </summary>
    public static readonly WhisperModel SmallEn = new("small.en", "Whisper Small — accurate", GgmlType.SmallEn, "ggml-small.en-q5_1.bin", 182_000_000, QuantizationType.Q5_1);

    /// <summary>
    /// Largest of the offered English models; highly accurate, slowest to load and run. Practical on a
    /// GPU (CUDA) and on strong CPUs, but heavy enough that small stays the default for CPU-only boxes.
    /// </summary>
    public static readonly WhisperModel MediumEn = new("medium.en", "Whisper Medium — high accuracy (GPU)", GgmlType.MediumEn, "ggml-medium.en.bin", 1_533_000_000);

    /// <summary>
    /// Multilingual large-v3 with a distilled decoder — near-large accuracy at a fraction of the cost.
    /// The recommended pick on GPU-capable machines; the app pins language to English so the
    /// multilingual weights run English-only. Heaviest download, so small stays the CPU default.
    /// </summary>
    public static readonly WhisperModel LargeV3Turbo = new("large-v3-turbo", "Whisper Large v3 Turbo — fastest on GPU", GgmlType.LargeV3Turbo, "ggml-large-v3-turbo.bin", 1_624_000_000);

    /// <summary>The model used when none is configured or the configured id is unknown.</summary>
    public static readonly WhisperModel Default = SmallEn;

    /// <summary>All offered models, in increasing accuracy (and cost) order, for the settings dropdown.</summary>
    public static IReadOnlyList<WhisperModel> All { get; } = [TinyEn, BaseEn, SmallEn, MediumEn, LargeV3Turbo];

    /// <summary>
    /// Resolves a persisted id to a model, case-insensitively. An unknown or unset id falls back
    /// to <see cref="Default"/> so a hand-edited <c>settings.json</c> can never wedge the pipeline.
    /// </summary>
    public static WhisperModel FromId(string? id) =>
        All.FirstOrDefault(model => string.Equals(model.Id, id, StringComparison.OrdinalIgnoreCase)) ?? Default;
}
