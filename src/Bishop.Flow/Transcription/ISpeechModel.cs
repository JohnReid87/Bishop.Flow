namespace Bishop.Flow.Transcription;

/// <summary>
/// One selectable speech-recognition model, whatever engine runs it: the persisted id, the settings
/// dropdown label, and the approximate download size. Implemented by <see cref="WhisperModel"/>
/// (Whisper.net) and <see cref="ParakeetModel"/> (sherpa-onnx); the concrete type picks the engine.
/// </summary>
internal interface ISpeechModel
{
    /// <summary>The id persisted in <c>settings.json</c>, e.g. <c>parakeet-unified</c> or <c>small.en</c>.</summary>
    string Id { get; }

    /// <summary>Human-readable label for the settings dropdown.</summary>
    string DisplayName { get; }

    /// <summary>Approximate total download size in bytes, for the tray download progress.</summary>
    long SizeBytes { get; }
}
