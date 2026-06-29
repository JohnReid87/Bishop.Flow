namespace Bishop.Flow.Settings;

/// <summary>
/// User-configurable settings, persisted as <c>settings.json</c> under
/// <see cref="Infrastructure.AppPaths.SettingsDirectory"/>. A freshly-constructed instance
/// carries the application defaults, so a missing or unreadable file falls back to sensible
/// values without any extra plumbing.
/// </summary>
public sealed class AppSettings
{
    /// <summary>Virtual-key code for the push-to-talk key. Defaults to Right Windows (<c>VK_RWIN</c>).</summary>
    public const int DefaultPushToTalkKey = 0x5C;

    /// <summary>Default minimum clip duration in milliseconds; shorter clips are treated as taps.</summary>
    public const int DefaultMinimumClipDurationMs = 300;

    /// <summary>Default Whisper model id — the accuracy end of the latency/accuracy lever.</summary>
    public const string DefaultModel = "small.en";

    /// <summary>The recording indicator overlay is shown by default.</summary>
    public const bool DefaultShowRecordingIndicator = true;

    /// <summary>The virtual-key code that holds push-to-talk. Stored as a raw VK so any key binds.</summary>
    public int PushToTalkKey { get; set; } = DefaultPushToTalkKey;

    /// <summary>Captures shorter than this (in ms) are discarded as accidental taps.</summary>
    public int MinimumClipDurationMs { get; set; } = DefaultMinimumClipDurationMs;

    /// <summary>
    /// Whisper model id — one of <c>tiny.en</c> / <c>base.en</c> / <c>small.en</c>. The
    /// latency-vs-accuracy lever; unknown values fall back to the default at load time.
    /// </summary>
    public string Model { get; set; } = DefaultModel;

    /// <summary>Whether to show the cursor-anchored pulsing dot while recording and transcribing.</summary>
    public bool ShowRecordingIndicator { get; set; } = DefaultShowRecordingIndicator;
}
