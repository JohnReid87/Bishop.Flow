using Bishop.Flow.Audio;
using Bishop.Flow.Infrastructure;
using Bishop.Flow.Injection;
using Bishop.Flow.Pipeline;
using Bishop.Flow.Settings;
using Bishop.Flow.Transcription;
using Bishop.Flow.Tray;

namespace Bishop.Flow.Startup;

/// <summary>
/// Manual composition root (no DI container) for the dictation service graph, extracted from the WPF
/// <see cref="System.Windows.Application"/> so the graph can be constructed outside the WPF/hardware
/// lifecycle. <see cref="Build"/> news up the concrete audio/transcription services; both it and the
/// seam-based <see cref="AssemblePipeline"/> share the wiring, and the latter lets a smoke test
/// compose the graph with fakes.
/// </summary>
internal static class AppBootstrapper
{
    /// <summary>
    /// Constructs the concrete dictation service graph from loaded configuration. The
    /// <paramref name="trayState"/> machine and <paramref name="injector"/> are supplied by the host
    /// so the WPF-bound pieces (dispatcher-backed text injection) stay out of the composition root.
    /// The delegates are read live on each use so a tray toggle, a settings save, or a change of
    /// foreground window all take effect on the next dictation without a restart.
    /// Capture and transcription each report through their own tray source, so a recording that
    /// overlaps the previous clip's transcription still shows as recording.
    /// </summary>
    public static AppServices Build(
        TrayIconStateMachine trayState,
        AppPaths paths,
        AppSettings settings,
        Glossary glossary,
        ITextInjector injector,
        Func<string> audioDeviceProvider,
        Func<bool> isDiscordModeEnabled,
        Func<bool> isDiscordForeground)
    {
        // Reads the saved device fresh on each Start so a device change applies on the next recording.
        var capture = new AudioCaptureService(
            trayState.CreateSource(),
            TimeSpan.FromMilliseconds(Math.Max(0, settings.MinimumClipDurationMs)),
            audioDeviceProvider);

        // Resolve the CPU inference thread count once at startup: the configured override, or the
        // performance-core count on hybrid CPUs (falling back to the logical count when detection fails).
        int inferenceThreads = WhisperTranscriptionService.ResolveInferenceThreads(
            settings.CpuInferenceThreads, ProcessorTopology.PerformanceCoreCount());
        // A glossary switched off in the tray loads as no glossary (Parakeet then decodes greedily);
        // the tray toggle swaps it back in live.
        ILocalTranscriptionService transcription = CreateTranscription(
            trayState.CreateSource(), paths, settings, settings.GlossaryEnabled ? glossary.Terms : [], inferenceThreads);

        DictationPipeline pipeline = AssemblePipeline(
            capture, transcription, injector, isDiscordModeEnabled, isDiscordForeground);

        return new AppServices(capture, transcription, pipeline);
    }

    /// <summary>
    /// Picks the engine from the configured model: a Parakeet model runs on sherpa-onnx (CPU) with the
    /// glossary as hotwords; a Whisper model on Whisper.net (GPU when available) with the glossary as its
    /// decoder prompt. A saved model that's no longer offered falls back to the
    /// default, logged so the switch isn't silent.
    /// </summary>
    internal static ILocalTranscriptionService CreateTranscription(
        IStatusReporter status, AppPaths paths, AppSettings settings, IReadOnlyList<string> glossaryTerms,
        int inferenceThreads)
    {
        if (SpeechModels.Find(settings.Model) is null)
        {
            Serilog.Log.Warning(
                "Speech model {Configured} is not offered; using {Default}",
                settings.Model, SpeechModels.Default.Id);
        }

        switch (SpeechModels.FromId(settings.Model))
        {
            case ParakeetModel parakeet:
                return new ParakeetTranscriptionService(status, paths, parakeet, inferenceThreads, glossaryTerms);

            case WhisperModel whisper:
                // The glossary primes Whisper's decoder toward .NET spellings. With no glossary, a short
                // conversational style prompt still primes it toward plain punctuated prose (rather than
                // the subtitle conventions an unprompted decode drifts into).
                string glossaryPrompt = GlossaryPrompt.Build(glossaryTerms) ?? GlossaryPrompt.StylePrompt;
                return new WhisperTranscriptionService(status, paths, whisper, glossaryPrompt, inferenceThreads);

            case var other:
                throw new InvalidOperationException($"No engine for model type {other.GetType().Name}");
        }
    }

    /// <summary>
    /// Wires the capture/transcription/injection seams into a <see cref="DictationPipeline"/>. Kept
    /// separate from <see cref="Build"/> so a smoke test can assemble the graph with fakes, without
    /// touching WPF or real audio/model hardware.
    /// </summary>
    public static DictationPipeline AssemblePipeline(
        IAudioCaptureService capture,
        ITranscriptionService transcription,
        ITextInjector injector,
        Func<bool> isDiscordModeEnabled,
        Func<bool> isDiscordForeground) =>
        new(capture, transcription, injector, isDiscordModeEnabled, isDiscordForeground);
}
