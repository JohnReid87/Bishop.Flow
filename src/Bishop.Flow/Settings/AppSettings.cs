using System.Text.Json.Serialization;
using Bishop.Flow.Input;

namespace Bishop.Flow.Settings;

/// <summary>
/// User-configurable settings, persisted as <c>settings.json</c> under
/// <see cref="Infrastructure.AppPaths.SettingsDirectory"/>. A freshly-constructed instance
/// carries the application defaults, so a missing or unreadable file falls back to sensible
/// values without any extra plumbing.
/// </summary>
/// <remarks>
/// Immutable: properties are <c>init</c>-only, so every change goes through a single
/// replace-whole-instance path (a <c>with</c>-update, then swap the cached field). This keeps one
/// mutation style for the object — an in-place setter and a wholesale swap no longer coexist, which
/// removed an easy source of a stale/lost field when a setting is next added.
/// </remarks>
internal sealed record AppSettings
{
    /// <summary>Virtual-key code for the push-to-talk key. Defaults to Right Windows (<c>VK_RWIN</c>).</summary>
    public const int DefaultPushToTalkKey = 0x5C;

    /// <summary>Default minimum clip duration in milliseconds; shorter clips are treated as taps.</summary>
    public const int DefaultMinimumClipDurationMs = 300;

    /// <summary>Default <see cref="PasteLastTranscriptHotkey"/>.</summary>
    public static readonly string DefaultPasteLastTranscriptHotkey = HotkeyChord.DefaultPasteLastTranscript.ToString();

    /// <summary>
    /// Default speech model id — Parakeet Unified, which beat every Whisper model on CPU and matched or
    /// beat large-v3-turbo on a GPU in the Dec 2026 benchmark.
    /// </summary>
    public const string DefaultModel = "parakeet-unified";

    /// <summary>The recording indicator overlay is shown by default.</summary>
    public const bool DefaultShowRecordingIndicator = true;

    /// <summary>An empty audio-device name means "follow the system default" — the fresh-install default.</summary>
    public const string DefaultAudioDevice = "";

    /// <summary>Discord mode is off on a fresh install — opt-in, then persisted once toggled.</summary>
    public const bool DefaultDiscordModeEnabled = false;

    /// <summary>
    /// Auto-detect sentinel for the CPU inference thread count: <c>0</c> means "resolve at startup"
    /// (to the performance-core count, or the logical processor count when detection fails).
    /// </summary>
    public const int DefaultCpuInferenceThreads = 0;

    /// <summary>Default inference backend id — <c>auto</c> keeps the full <c>CUDA → Vulkan → CPU</c> probe order.</summary>
    public const string DefaultInferenceBackend = "auto";

    /// <summary>
    /// Beam search is off by default: on large-v3-turbo it gave no measurable accuracy gain in the
    /// Dec 2026 benchmark (3.89% → 3.84% WER) for ~65 ms more per clip.
    /// </summary>
    public const bool DefaultBeamSearchEnabled = false;

    /// <summary>The virtual-key code that holds push-to-talk. Stored as a raw VK so any key binds.</summary>
    public int PushToTalkKey { get; init; } = DefaultPushToTalkKey;

    /// <summary>
    /// The mouse button bound as the push-to-talk trigger, as a <see cref="PttMouseButton"/> id (e.g.
    /// <c>x1</c> for MB4), or <c>null</c> — the default — to trigger on <see cref="PushToTalkKey"/>
    /// instead. Persisting the keyboard key alongside means switching back to it keeps the prior
    /// binding. Unknown ids fall back to the keyboard trigger via <see cref="PushToTalkTrigger"/>.
    /// </summary>
    public string? PushToTalkMouseButton { get; init; }

    /// <summary>
    /// The resolved push-to-talk trigger: a mouse button when <see cref="PushToTalkMouseButton"/> names
    /// a known one, otherwise the keyboard <see cref="PushToTalkKey"/>. Computed, so it is not itself
    /// persisted — the two backing fields above are.
    /// </summary>
    [JsonIgnore]
    public PttTrigger PushToTalkTrigger =>
        PttMouseButton.FromId(PushToTalkMouseButton) is { } button
            ? PttTrigger.Mouse(button)
            : PttTrigger.Keyboard(PushToTalkKey);

    /// <summary>
    /// The global chord that pastes the last transcript again, as display text (e.g. <c>Win+Alt+V</c>),
    /// or empty for none. Unparseable text also means none; see <see cref="PasteLastTranscriptChord"/>.
    /// </summary>
    public string PasteLastTranscriptHotkey { get; init; } = DefaultPasteLastTranscriptHotkey;

    /// <summary>The parsed <see cref="PasteLastTranscriptHotkey"/>, or <c>null</c> when none is bound.</summary>
    [JsonIgnore]
    public HotkeyChord? PasteLastTranscriptChord => HotkeyChord.Parse(PasteLastTranscriptHotkey);

    /// <summary>Captures shorter than this (in ms) are discarded as accidental taps.</summary>
    public int MinimumClipDurationMs { get; init; } = DefaultMinimumClipDurationMs;

    /// <summary>
    /// Speech model id — <c>parakeet-unified</c> or Whisper's <c>large-v3-turbo</c>; the model decides
    /// the engine. Unknown values (including models since dropped from the catalogue) fall back to the
    /// default at load time.
    /// </summary>
    public string Model { get; init; } = DefaultModel;

    /// <summary>Whether to show the cursor-anchored pulsing dot while recording and transcribing.</summary>
    public bool ShowRecordingIndicator { get; init; } = DefaultShowRecordingIndicator;

    /// <summary>
    /// Name of the input device to capture from (e.g. a headset's product name). Empty follows the
    /// Windows default. Persisted by <em>name</em> rather than index because NAudio device indices
    /// shift on plug/unplug; the name is resolved to an index at capture time, falling back to the
    /// default when the saved device is absent.
    /// </summary>
    public string AudioDevice { get; init; } = DefaultAudioDevice;

    /// <summary>
    /// Whether Discord mode is on. When set, dictated text is lowercased and punctuation-stripped, but
    /// only while a Discord client is the foreground window (the transform is a no-op everywhere else),
    /// so leaving it on is safe. Persisted because that scoping makes it harmless outside Discord.
    /// </summary>
    public bool DiscordModeEnabled { get; init; } = DefaultDiscordModeEnabled;

    /// <summary>
    /// Number of threads Whisper's CPU inference runs on. <c>0</c> means auto-detect (the
    /// performance-core count on hybrid CPUs, falling back to the logical processor count); a
    /// positive value is an explicit override. On hybrid Intel chips half the logical count
    /// under-utilises and all-cores over-subscribes onto the slow E-cores, so the P-core count is
    /// the auto default.
    /// </summary>
    public int CpuInferenceThreads { get; init; } = DefaultCpuInferenceThreads;

    /// <summary>
    /// Inference backend id — one of <c>auto</c> / <c>cuda</c> / <c>vulkan</c> / <c>cpu</c>. <c>auto</c>
    /// keeps the <c>CUDA → Vulkan → CPU</c> probe order; a forced value overrides it, letting a user on a
    /// machine with a broken GPU backend pin a working one. Unknown values fall back to the default at
    /// load time. Only bound during the native model load, so a change takes effect on the next launch.
    /// </summary>
    public string InferenceBackend { get; init; } = DefaultInferenceBackend;

    /// <summary>
    /// Whether Whisper decodes with beam search rather than greedy sampling (Whisper models only;
    /// Parakeet ignores it). Slower, and in benchmarking no better on large-v3-turbo, so off by
    /// default. Bound when the model is built, so a change takes effect on the next launch.
    /// </summary>
    public bool BeamSearchEnabled { get; init; } = DefaultBeamSearchEnabled;
}
