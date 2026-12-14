using System.Diagnostics.CodeAnalysis;
using Bishop.Flow.Audio;
using Bishop.Flow.Clips;
using Bishop.Flow.Pipeline;
using Bishop.Flow.Transcription;

namespace Bishop.Flow.Startup;

/// <summary>
/// The dictation service graph the composition root wires together, handed back to the WPF host which
/// owns its lifetime: the host subscribes UI-facing events on these services, installs the
/// push-to-talk hook, and disposes them on exit. The concrete <see cref="AudioCaptureService"/> and the
/// full <see cref="ILocalTranscriptionService"/> are exposed (rather than the pipeline's narrower seams)
/// because the host subscribes to progress/failure events that live only on those.
/// </summary>
[ExcludeFromCodeCoverage]
internal sealed class AppServices
{
    public AppServices(
        AudioCaptureService capture,
        ILocalTranscriptionService transcription,
        DictationPipeline pipeline,
        ClipLibrary clips)
    {
        Capture = capture;
        Transcription = transcription;
        Pipeline = pipeline;
        Clips = clips;
    }

    public AudioCaptureService Capture { get; }

    public ILocalTranscriptionService Transcription { get; }

    public DictationPipeline Pipeline { get; }

    /// <summary>The saved-clips folder, for the settings window's count and delete button.</summary>
    public ClipLibrary Clips { get; }
}
