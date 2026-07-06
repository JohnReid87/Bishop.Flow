using Whisper.net.LibraryLoader;

namespace Bishop.Flow.Transcription;

/// <summary>
/// One selectable Whisper inference backend: its persisted id (e.g. <c>vulkan</c>), a human-readable
/// display name for the settings dropdown, and the native <see cref="RuntimeLibrary"/> it forces (or
/// <c>null</c> for <see cref="Auto"/>, which keeps the full probe order). This is the escape hatch for
/// machines whose auto-picked GPU backend is broken (e.g. a crashing Vulkan driver): forcing a working
/// backend overrides the probe order rather than leaving the user stuck with its pick.
/// </summary>
/// <param name="ForcedLibrary">
/// The single GPU/CPU backend this option forces, or <c>null</c> for <see cref="Auto"/>. Drives
/// <see cref="ResolveLibraryOrder"/>: a forced GPU backend probes only itself then CPU, so a settings
/// mistake still transcribes; <see cref="Auto"/> keeps the full <c>CUDA → Vulkan → CPU</c> order.
/// </param>
internal sealed record WhisperBackend(string Id, string DisplayName, RuntimeLibrary? ForcedLibrary)
{
    /// <summary>The default: keep the full <c>CUDA → Vulkan → CPU</c> probe order.</summary>
    public static readonly WhisperBackend Auto = new("auto", "Auto (CUDA → Vulkan → CPU)", null);

    /// <summary>Force NVIDIA CUDA, falling back to CPU if it fails to load.</summary>
    public static readonly WhisperBackend Cuda = new("cuda", "CUDA (NVIDIA GPU)", RuntimeLibrary.Cuda);

    /// <summary>Force Vulkan (the integrated-GPU path), falling back to CPU if it fails to load.</summary>
    public static readonly WhisperBackend Vulkan = new("vulkan", "Vulkan (integrated GPU)", RuntimeLibrary.Vulkan);

    /// <summary>Force CPU inference, skipping every GPU backend.</summary>
    public static readonly WhisperBackend Cpu = new("cpu", "CPU", RuntimeLibrary.Cpu);

    /// <summary>The backend used when none is configured or the configured id is unknown.</summary>
    public static readonly WhisperBackend Default = Auto;

    /// <summary>All offered backends, in probe-order-then-CPU order, for the settings dropdown.</summary>
    public static IReadOnlyList<WhisperBackend> All { get; } = [Auto, Cuda, Vulkan, Cpu];

    /// <summary>
    /// Resolves a persisted id to a backend, case-insensitively. An unknown or unset id falls back to
    /// <see cref="Default"/> so a hand-edited <c>settings.json</c> can never wedge the pipeline.
    /// </summary>
    public static WhisperBackend FromId(string? id) =>
        All.FirstOrDefault(backend => string.Equals(backend.Id, id, StringComparison.OrdinalIgnoreCase)) ?? Default;

    /// <summary>
    /// The <see cref="RuntimeOptions.RuntimeLibraryOrder"/> this backend maps to: <see cref="Auto"/>
    /// keeps the full <c>CUDA → Vulkan → CPU</c> order; a forced GPU backend probes itself then CPU so a
    /// failed load still transcribes; forced CPU probes CPU alone. A fresh list per call, since the
    /// caller assigns it into process-global runtime options right before the native load.
    /// </summary>
    public List<RuntimeLibrary> ResolveLibraryOrder() => ForcedLibrary switch
    {
        null => [RuntimeLibrary.Cuda, RuntimeLibrary.Vulkan, RuntimeLibrary.Cpu],
        RuntimeLibrary.Cpu => [RuntimeLibrary.Cpu],
        RuntimeLibrary forced => [forced, RuntimeLibrary.Cpu],
    };
}
