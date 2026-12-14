namespace Bishop.Flow.Transcription;

/// <summary>
/// The full model catalogue across engines, as the settings dropdown shows it: Parakeet first (the
/// recommended engine on both CPU and GPU machines), then Whisper Large v3 Turbo as the GPU fallback.
/// </summary>
internal static class SpeechModels
{
    /// <summary>The model used on a fresh install, or when the configured id is unknown.</summary>
    public static ISpeechModel Default => ParakeetModel.Unified;

    /// <summary>Every offered model, in dropdown order.</summary>
    public static IReadOnlyList<ISpeechModel> All { get; } = [.. ParakeetModel.All, .. WhisperModel.All];

    /// <summary>
    /// Resolves a persisted id to a model, case-insensitively. An unknown or unset id falls back to
    /// <see cref="Default"/> so a hand-edited <c>settings.json</c> — or one naming a model since
    /// dropped from the catalogue — can never wedge the pipeline.
    /// </summary>
    public static ISpeechModel FromId(string? id) =>
        Find(id) ?? Default;

    /// <summary>The model with this id, or <c>null</c> when it isn't (or is no longer) offered.</summary>
    public static ISpeechModel? Find(string? id) =>
        All.FirstOrDefault(model => string.Equals(model.Id, id, StringComparison.OrdinalIgnoreCase));
}
