using Wafl.Audio;
using Wafl.Clips;
using Wafl.Infrastructure;
using Wafl.Injection;
using Wafl.Pipeline;
using Wafl.Settings;
using Wafl.Words;
using Wafl.Suggestions;
using Wafl.Transcription;
using Wafl.Status;

namespace Wafl.Startup;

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
    /// <paramref name="status"/> machine and <paramref name="injector"/> are supplied by the host
    /// so the WPF-bound pieces (dispatcher-backed text injection) stay out of the composition root.
    /// <paramref name="settings"/> gives the current settings: what's wired at startup is read once
    /// here, and the live ones (microphone, clip saving, Use glossary, Use replacements) on each use, as
    /// are the other delegates, so a tray toggle, a settings save, or a change of foreground window all
    /// take effect on the next dictation without a restart.
    /// Capture and transcription each report through their own status source, so a recording that
    /// overlaps the previous clip's transcription still shows as recording.
    /// </summary>
    public static AppServices Build(
        StatusMachine status,
        AppPaths paths,
        Func<AppSettings> settings,
        IReadOnlyList<string> glossaryTerms,
        ITextInjector injector,
        Func<bool> isDiscordModeEnabled,
        Func<bool> isDiscordForeground,
        Func<TranscriptReplacer> replacer,
        IUnsureWordRecorder? unsureWords = null)
    {
        AppSettings startup = settings();

        // Reads the saved device fresh on each Start so a device change applies on the next recording.
        var capture = new AudioCaptureService(
            status.CreateSource(),
            TimeSpan.FromMilliseconds(Math.Max(0, startup.MinimumClipDurationMs)),
            () => settings().AudioDevice);

        // Resolve the CPU inference thread count once at startup: the configured override, or the
        // performance-core count on hybrid CPUs (falling back to the logical count when detection fails).
        int inferenceThreads = ParakeetTranscriptionService.ResolveInferenceThreads(
            startup.CpuInferenceThreads, ProcessorTopology.PerformanceCoreCount());
        // A glossary switched off loads as no terms (Parakeet then decodes greedily); switching it on
        // swaps them in live.
        ILocalTranscriptionService transcription = CreateTranscription(
            status.CreateSource(), paths, startup, glossaryTerms, inferenceThreads);

        var clips = new ClipLibrary(paths.ClipsDirectory);
        var clipRecorder = new ClipRecorder(
            clips, () => settings().SaveClips, SpeechModels.FromId(startup.Model).Id,
            transcription.BackendDescription, () => settings().GlossaryEnabled);

        DictationPipeline pipeline = AssemblePipeline(
            capture, transcription, injector, isDiscordModeEnabled, isDiscordForeground, clipRecorder,
            () => settings().ReplacementsEnabled ? replacer() : TranscriptReplacer.None,
            unsureWords);

        return new AppServices(capture, transcription, pipeline, clips);
    }

    /// <summary>
    /// Creates the Parakeet engine for the configured model, with the glossary as hotwords. A saved
    /// model that isn't offered on this machine (one since dropped, such as Whisper's, or the GPU model
    /// without the GPU runtime) falls back to the default, logged so the switch isn't silent.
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

        return new ParakeetTranscriptionService(
            status, paths, SpeechModels.FromId(settings.Model), inferenceThreads, glossaryTerms);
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
        Func<bool> isDiscordForeground,
        IClipRecorder? clipRecorder = null,
        Func<TranscriptReplacer>? replacements = null,
        IUnsureWordRecorder? unsureWords = null) =>
        new(capture, transcription, injector, isDiscordModeEnabled, isDiscordForeground, clipRecorder, replacements, unsureWords);
}
