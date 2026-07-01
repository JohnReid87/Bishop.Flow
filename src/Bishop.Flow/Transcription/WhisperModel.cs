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
internal sealed record WhisperModel(string Id, string DisplayName, GgmlType GgmlType, string FileName, long SizeBytes)
{
    /// <summary>Smallest and fastest English model; lowest accuracy.</summary>
    public static readonly WhisperModel TinyEn = new("tiny.en", "Tiny — fastest", GgmlType.TinyEn, "ggml-tiny.en.bin", 75_000_000);

    /// <summary>Mid-size English model; balances speed and accuracy.</summary>
    public static readonly WhisperModel BaseEn = new("base.en", "Base — balanced", GgmlType.BaseEn, "ggml-base.en.bin", 142_000_000);

    /// <summary>Accurate English model that still runs comfortably on CPU; the default.</summary>
    public static readonly WhisperModel SmallEn = new("small.en", "Small — accurate", GgmlType.SmallEn, "ggml-small.en.bin", 466_000_000);

    /// <summary>
    /// Largest of the offered English models; most accurate, slowest to load and run. Practical on a
    /// GPU (CUDA) and on strong CPUs, but heavy enough that small stays the default for CPU-only boxes.
    /// </summary>
    public static readonly WhisperModel MediumEn = new("medium.en", "Medium — most accurate (GPU)", GgmlType.MediumEn, "ggml-medium.en.bin", 1_533_000_000);

    /// <summary>The model used when none is configured or the configured id is unknown.</summary>
    public static readonly WhisperModel Default = SmallEn;

    /// <summary>All offered models, in increasing accuracy (and cost) order, for the settings dropdown.</summary>
    public static IReadOnlyList<WhisperModel> All { get; } = [TinyEn, BaseEn, SmallEn, MediumEn];

    /// <summary>
    /// Resolves a persisted id to a model, case-insensitively. An unknown or unset id falls back
    /// to <see cref="Default"/> so a hand-edited <c>settings.json</c> can never wedge the pipeline.
    /// </summary>
    public static WhisperModel FromId(string? id) =>
        All.FirstOrDefault(model => string.Equals(model.Id, id, StringComparison.OrdinalIgnoreCase)) ?? Default;
}
