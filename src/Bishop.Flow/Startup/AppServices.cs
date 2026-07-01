using System.Diagnostics.CodeAnalysis;
using Bishop.Flow.Audio;
using Bishop.Flow.Pipeline;
using Bishop.Flow.Transcription;

namespace Bishop.Flow.Startup;

/// <summary>
/// The dictation service graph the composition root wires together, handed back to the WPF host which
/// owns its lifetime: the host subscribes UI-facing events on these services, installs the
/// push-to-talk hook, and disposes them on exit. The concrete <see cref="AudioCaptureService"/> and
/// <see cref="WhisperTranscriptionService"/> types are exposed (rather than their seam interfaces)
/// because the host subscribes to progress/failure events that live only on the concrete classes.
/// </summary>
[ExcludeFromCodeCoverage]
internal sealed class AppServices
{
    public AppServices(
        AudioCaptureService capture,
        WhisperTranscriptionService transcription,
        DictationPipeline pipeline)
    {
        Capture = capture;
        Transcription = transcription;
        Pipeline = pipeline;
    }

    public AudioCaptureService Capture { get; }

    public WhisperTranscriptionService Transcription { get; }

    public DictationPipeline Pipeline { get; }
}
