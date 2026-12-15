namespace Wafl.Clips;

/// <summary>
/// What is known about one saved dictation clip, stored as <c>&lt;id&gt;.json</c> beside its
/// <c>&lt;id&gt;.wav</c> in the clips folder. <see cref="Transcript"/> is what the model produced at
/// the time; <see cref="Reference"/> is the corrected text, filled in when the clip is reviewed, and
/// is what accuracy is scored against.
/// </summary>
internal sealed record SavedClip
{
    /// <summary>When the dictation was transcribed.</summary>
    public required DateTimeOffset RecordedAt { get; init; }

    /// <summary>The speech model id that transcribed it (e.g. <c>parakeet-unified-gpu</c>).</summary>
    public required string Model { get; init; }

    /// <summary>The backend the model ran on (e.g. "NVIDIA GPU (CUDA)"), or null if unknown.</summary>
    public string? Backend { get; init; }

    /// <summary>Whether the glossary was biasing the decode.</summary>
    public bool GlossaryEnabled { get; init; }

    /// <summary>Length of the saved audio, in seconds.</summary>
    public double AudioSeconds { get; init; }

    /// <summary>How long transcription took, in milliseconds.</summary>
    public double TranscribeMilliseconds { get; init; }

    /// <summary>The model's text, before any Discord-mode formatting; null if transcription failed.</summary>
    public string? Transcript { get; init; }

    /// <summary>The corrected text once the clip has been reviewed; null until then.</summary>
    public string? Reference { get; init; }

    /// <summary>
    /// Marked in review as impossible to say for sure (a mumble, a made-up word), so it's left out of
    /// every accuracy score: whatever the reference said there would only favour one model's guess.
    /// </summary>
    public bool Unclear { get; init; }
}
