using Bishop.Flow.Audio;
using Bishop.Flow.Injection;
using Bishop.Flow.Input;
using Bishop.Flow.Transcription;
using Serilog;

namespace Bishop.Flow.Pipeline;

/// <summary>
/// Owns the push-to-talk dictation flow, wiring the three services together so <see cref="App"/>
/// only has to construct them: a PTT press starts capture, and a completed capture is transcribed
/// and injected into the focused field. Holding the wiring here (rather than in the WPF
/// <see cref="System.Windows.Application"/> host) keeps the orchestration unit-testable with fake
/// capture/transcription/injection seams.
/// </summary>
/// <remarks>
/// The pipeline subscribes to <see cref="IAudioCaptureService.CaptureCompleted"/> for its lifetime.
/// The push-to-talk hook is attached separately via <see cref="Attach"/> / <see cref="Detach"/>
/// because the hook is installed and torn down on the WPF UI thread by the host.
/// </remarks>
public sealed class DictationPipeline
{
    private readonly IAudioCaptureService _capture;
    private readonly ITranscriptionService _transcription;
    private readonly ITextInjector _injector;

    private PushToTalkHook? _hook;

    public DictationPipeline(
        IAudioCaptureService capture, ITranscriptionService transcription, ITextInjector injector)
    {
        _capture = capture;
        _transcription = transcription;
        _injector = injector;
        _capture.CaptureCompleted += OnCaptureCompleted;
    }

    /// <summary>
    /// Wires the push-to-talk hook so a press starts capture and a release stops it. The hook is
    /// not installed here — the host owns that — only its events are subscribed.
    /// </summary>
    public void Attach(PushToTalkHook hook)
    {
        _hook = hook;
        hook.PttPressed += OnPttPressed;
        hook.PttReleased += OnPttReleased;
    }

    /// <summary>Unsubscribes from the attached hook. A no-op when nothing is attached.</summary>
    public void Detach()
    {
        if (_hook is null)
        {
            return;
        }

        _hook.PttPressed -= OnPttPressed;
        _hook.PttReleased -= OnPttReleased;
        _hook = null;
    }

    private void OnPttPressed(object? sender, EventArgs e)
    {
        // Until the model is warm, a press does nothing — there is nothing to transcribe into.
        if (_transcription.IsReady)
        {
            _capture.Start();
        }
    }

    private void OnPttReleased(object? sender, EventArgs e) => _capture.Stop();

    // Event handlers can't be awaited, so we fire the pipeline and observe its Task rather than
    // letting it run as async void — an unobserved fault on this path (native Whisper crash, OOM)
    // would otherwise reach the Dispatcher and terminate the process with no log. This is the
    // hottest path in the app: it runs on every key release.
    private void OnCaptureCompleted(object? sender, byte[] wav) =>
        _ = ProcessCaptureAsync(wav).ContinueWith(
            t => Log.Error(t.Exception, "Capture pipeline failed"),
            TaskContinuationOptions.OnlyOnFaulted);

    /// <summary>
    /// The golden path: transcribe the captured WAV and inject the result into the focused field.
    /// Exposed internally so it can be awaited directly in tests without racing the fire-and-forget
    /// event handler.
    /// </summary>
    internal async Task ProcessCaptureAsync(byte[] wav)
    {
        string? transcript = await _transcription.TranscribeAsync(wav);
        _injector.Inject(transcript);
    }
}
