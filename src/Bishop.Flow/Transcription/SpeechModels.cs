namespace Bishop.Flow.Transcription;

/// <summary>
/// The speech models this machine can run, as the settings dropdown shows them: Parakeet on the CPU
/// always, and Parakeet on the GPU when <c>install.ps1</c> has put the CUDA runtime beside the exe.
/// </summary>
internal static class SpeechModels
{
    /// <summary>The models offered on this machine.</summary>
    public static IReadOnlyList<ParakeetModel> All => For(GpuRuntime.IsInstalled);

    /// <summary>
    /// The model used on a fresh install, or when the configured id is unknown or can't run here: the
    /// GPU model when its runtime is installed, otherwise the CPU model.
    /// </summary>
    public static ParakeetModel Default => DefaultFor(GpuRuntime.IsInstalled);

    /// <summary>Resolves a persisted id on this machine (see <see cref="FromId(string?, bool)"/>).</summary>
    public static ParakeetModel FromId(string? id) => FromId(id, GpuRuntime.IsInstalled);

    /// <summary>The offered model with this id, or <c>null</c> when it isn't offered on this machine.</summary>
    public static ParakeetModel? Find(string? id) => Find(id, GpuRuntime.IsInstalled);

    /// <summary>The models offered when the GPU runtime is, or isn't, installed.</summary>
    internal static IReadOnlyList<ParakeetModel> For(bool gpuInstalled) =>
        gpuInstalled ? [ParakeetModel.Gpu, ParakeetModel.Cpu] : [ParakeetModel.Cpu];

    /// <summary>The default model when the GPU runtime is, or isn't, installed.</summary>
    internal static ParakeetModel DefaultFor(bool gpuInstalled) =>
        gpuInstalled ? ParakeetModel.Gpu : ParakeetModel.Cpu;

    /// <summary>
    /// Resolves a persisted id to a model, case-insensitively. An unset id, an unknown one (a
    /// hand-edited <c>settings.json</c>, or a model since dropped, such as Whisper's), or the GPU model
    /// on a machine without the GPU runtime falls back to the default, so the pipeline can't wedge.
    /// </summary>
    internal static ParakeetModel FromId(string? id, bool gpuInstalled) =>
        Find(id, gpuInstalled) ?? DefaultFor(gpuInstalled);

    internal static ParakeetModel? Find(string? id, bool gpuInstalled) =>
        For(gpuInstalled).FirstOrDefault(model => string.Equals(model.Id, id, StringComparison.OrdinalIgnoreCase));
}
