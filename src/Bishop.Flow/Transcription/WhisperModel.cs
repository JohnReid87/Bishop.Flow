using Whisper.net.Ggml;

namespace Bishop.Flow.Transcription;

/// <summary>
/// One selectable Whisper model: its persisted id (e.g. <c>small.en</c>), a human-readable
/// display name for the settings UI, the <see cref="Whisper.net.Ggml.GgmlType"/> to download,
/// and the on-disk cache file name. This is the latency-vs-accuracy lever — smaller models
/// transcribe faster but less accurately.
/// </summary>
public sealed record WhisperModel(string Id, string DisplayName, GgmlType GgmlType, string FileName)
{
    /// <summary>Smallest and fastest English model; lowest accuracy.</summary>
    public static readonly WhisperModel TinyEn = new("tiny.en", "Tiny — fastest", GgmlType.TinyEn, "ggml-tiny.en.bin");

    /// <summary>Mid-size English model; balances speed and accuracy.</summary>
    public static readonly WhisperModel BaseEn = new("base.en", "Base — balanced", GgmlType.BaseEn, "ggml-base.en.bin");

    /// <summary>Accurate English model that still runs comfortably on CPU; the default.</summary>
    public static readonly WhisperModel SmallEn = new("small.en", "Small — accurate", GgmlType.SmallEn, "ggml-small.en.bin");

    /// <summary>
    /// Largest of the offered English models; most accurate, slowest to load and run. Practical on a
    /// GPU (CUDA) and on strong CPUs, but heavy enough that small stays the default for CPU-only boxes.
    /// </summary>
    public static readonly WhisperModel MediumEn = new("medium.en", "Medium — most accurate (GPU)", GgmlType.MediumEn, "ggml-medium.en.bin");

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
