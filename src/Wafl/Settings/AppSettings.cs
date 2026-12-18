using System.Text.Json.Serialization;
using Wafl.Input;

namespace Wafl.Settings;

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
    /// Default speech model id: unset, which resolves to the GPU model when the GPU runtime is
    /// installed and the CPU model otherwise (see <see cref="Transcription.SpeechModels"/>).
    /// </summary>
    public const string DefaultModel = "";

    /// <summary>The recording indicator overlay is shown by default.</summary>
    public const bool DefaultShowRecordingIndicator = true;

    /// <summary>The start/stop sounds play by default.</summary>
    public const bool DefaultPlaySounds = true;

    /// <summary>The app starts when the user signs in to Windows by default.</summary>
    public const bool DefaultStartWithWindows = true;

    /// <summary>An installed copy checks for updates by default.</summary>
    public const bool DefaultCheckForUpdates = true;

    /// <summary>An empty audio-device name means "follow the system default" — the fresh-install default.</summary>
    public const string DefaultAudioDevice = "";

    /// <summary>Discord mode is off on a fresh install — opt-in, then persisted once toggled.</summary>
    public const bool DefaultDiscordModeEnabled = false;

    /// <summary>
    /// Auto-detect sentinel for the CPU inference thread count: <c>0</c> means "resolve at startup"
    /// (to the performance-core count, or the logical processor count when detection fails).
    /// </summary>
    public const int DefaultCpuInferenceThreads = 0;

    /// <summary>The glossary is on by default.</summary>
    public const bool DefaultGlossaryEnabled = true;

    /// <summary>Replacements are on by default.</summary>
    public const bool DefaultReplacementsEnabled = true;

    /// <summary>Saving dictation clips is off by default: it keeps a copy of everything dictated.</summary>
    public const bool DefaultSaveClips = false;

    /// <summary>Replacement suggestions are on by default: they keep only the words the model was
    /// unsure of, and their counts, never what was said.</summary>
    public const bool DefaultSuggestReplacements = true;

    /// <summary>The sync server signing in goes to, unless the user names another.</summary>
    public const string DefaultSyncServer = "https://wafl.fotm.io";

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
    /// Speech model id — <c>parakeet-unified</c> (CPU) or <c>parakeet-unified-gpu</c>. Unset, unknown
    /// (including models since dropped, such as Whisper's) or not runnable on this machine falls back
    /// to the default at load time.
    /// </summary>
    public string Model { get; init; } = DefaultModel;

    /// <summary>Whether to show the cursor-anchored pulsing dot while recording and transcribing.</summary>
    public bool ShowRecordingIndicator { get; init; } = DefaultShowRecordingIndicator;

    /// <summary>
    /// Whether to play Windows' speech-on/off sounds when recording starts and stops. Applies live,
    /// with no restart.
    /// </summary>
    public bool PlaySounds { get; init; } = DefaultPlaySounds;

    /// <summary>
    /// Whether the app starts when the user signs in to Windows, through the per-user Run key (see
    /// <see cref="Infrastructure.AutoStart"/>). Applies on save, with no restart.
    /// </summary>
    public bool StartWithWindows { get; init; } = DefaultStartWithWindows;

    /// <summary>
    /// Whether an installed copy checks GitHub for updates shortly after starting and once a day, and
    /// downloads one it finds (see <see cref="Startup.AppUpdates"/>). The tray's Check for updates works
    /// either way. Read live.
    /// </summary>
    public bool CheckForUpdates { get; init; } = DefaultCheckForUpdates;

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
    /// Number of threads CPU inference runs on. <c>0</c> means auto-detect (the
    /// performance-core count on hybrid CPUs, falling back to the logical processor count); a
    /// positive value is an explicit override. On hybrid Intel chips half the logical count
    /// under-utilises and all-cores over-subscribes onto the slow E-cores, so the P-core count is
    /// the auto default.
    /// </summary>
    public int CpuInferenceThreads { get; init; } = DefaultCpuInferenceThreads;

    /// <summary>
    /// Whether the glossary biases transcription, as Parakeet hotwords. Toggled from the tray and
    /// applied live; off skips the hotword cost, which grows with clip length and is far higher on the
    /// GPU. The terms are kept either way.
    /// </summary>
    public bool GlossaryEnabled { get; init; } = DefaultGlossaryEnabled;

    /// <summary>
    /// Whether the replacements are applied to each transcript. Toggled from the tray or Settings and
    /// applied live; the rules are kept either way.
    /// </summary>
    public bool ReplacementsEnabled { get; init; } = DefaultReplacementsEnabled;

    /// <summary>
    /// Whether to save each dictation's audio and transcript to the clips folder, to benchmark speech
    /// models on real dictation. Off by default; applies live. The clips never leave this PC.
    /// </summary>
    public bool SaveClips { get; init; } = DefaultSaveClips;

    /// <summary>
    /// Whether to keep count of the words the speech model is unsure of and suggest replacements for
    /// the ones it keeps getting wrong (see <see cref="Suggestions.ReplacementSuggestions"/>). Applies
    /// live, from the next dictation.
    /// </summary>
    public bool SuggestReplacements { get; init; } = DefaultSuggestReplacements;

    /// <summary>
    /// The server Sign in with GitHub goes to (the Sync tab's "Use a different server…"). Whether this
    /// PC is signed in is decided by the account stored in the sync folder, not by a setting, and once
    /// signed in Wafl keeps using the server it signed in to. Nothing is sent to it until someone signs in.
    /// </summary>
    public string SyncServer { get; init; } = DefaultSyncServer;

    /// <summary>
    /// Whether the words sync by themselves once signed in: at startup, every 15 minutes, when Settings
    /// opens and after a Save. Off, they sync only on the Sync tab's Sync now (or the passphrase panel).
    /// Applies live.
    /// </summary>
    public bool SyncAutomatically { get; init; } = true;
}
