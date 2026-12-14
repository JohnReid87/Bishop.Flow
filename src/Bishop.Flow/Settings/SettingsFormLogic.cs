using System.Linq;
using System.Windows.Input;
using Bishop.Flow.Audio;
using Bishop.Flow.Input;
using Bishop.Flow.Transcription;

namespace Bishop.Flow.Settings;

/// <summary>
/// One entry in the push-to-talk trigger dropdown: either the keyboard key (bound separately by the
/// capture button, so <see cref="MouseButton"/> is <c>null</c>) or a specific mouse button.
/// </summary>
internal sealed record PttTriggerOption(string DisplayName, PttMouseButton? MouseButton);

/// <summary>One entry in the CPU-threads dropdown: a label and the persisted value (<c>0</c> = auto).</summary>
internal sealed record CpuThreadsOption(string DisplayName, int Value);

/// <summary>
/// View-independent logic backing <see cref="SettingsWindow"/>: the pure functions that resolve the
/// audio-device selection, label hotkeys, and turn raw form values into a persisted
/// <see cref="AppSettings"/>. Glossary parsing/description lives in <see cref="GlossaryFormLogic"/>. Kept
/// out of the code-behind so it stays unit-testable and the window itself reduces to event wiring and
/// view binding.
/// </summary>
internal static class SettingsFormLogic
{
    /// <summary>
    /// Starts from the connected device options and picks the one matching <paramref name="savedDevice"/>
    /// (case-insensitively). When the saved device is absent, appends a "(not connected)" entry and selects
    /// it so the name round-trips through Save unchanged; an empty saved device selects the leading
    /// "system default" entry.
    /// </summary>
    internal static (List<AudioDeviceOption> Options, AudioDeviceOption Selected) ResolveAudioDeviceSelection(
        IEnumerable<AudioDeviceOption> connected, string savedDevice)
    {
        var options = new List<AudioDeviceOption>(connected);
        AudioDeviceOption? selected = options.FirstOrDefault(
            o => string.Equals(o.DeviceName, savedDevice, StringComparison.OrdinalIgnoreCase));

        if (selected is null && !string.IsNullOrEmpty(savedDevice))
        {
            selected = new AudioDeviceOption($"{savedDevice} (not connected)", savedDevice);
            options.Add(selected);
        }

        return (options, selected ?? options[0]);
    }

    /// <summary>
    /// Builds the push-to-talk trigger dropdown options and selects the one matching <paramref name="savedMouseButton"/>.
    /// The leading option is the keyboard key (whose specific key the bind button sets); the rest are the
    /// offered mouse buttons. A null or unknown saved button selects the keyboard option.
    /// </summary>
    internal static (List<PttTriggerOption> Options, PttTriggerOption Selected) ResolveTriggerSelection(
        PttMouseButton? savedMouseButton)
    {
        var options = new List<PttTriggerOption> { new("Keyboard key", null) };
        options.AddRange(PttMouseButton.All.Select(button => new PttTriggerOption(button.DisplayName, button)));

        PttTriggerOption selected =
            options.FirstOrDefault(option => option.MouseButton?.Id == savedMouseButton?.Id) ?? options[0];

        return (options, selected);
    }

    /// <summary>
    /// The one-line description shown under the model dropdown: what the model is good at and where it
    /// runs, plus its download size.
    /// </summary>
    internal static string DescribeModel(ISpeechModel model)
    {
        string summary = model.Id switch
        {
            "parakeet-unified" => "Most accurate on fast or noisy speech. Runs on the CPU on any machine.",
            "large-v3-turbo" => "The fastest option on an NVIDIA GPU. Very slow without one.",
            _ => model is ParakeetModel ? "Runs on the CPU." : "Whisper model.",
        };

        return $"{summary} {FormatDownloadSize(model.SizeBytes)} download.";
    }

    /// <summary>
    /// The status line for the running model: "Ready · &lt;backend&gt;", flagged as a warning when
    /// Whisper ended up on the CPU, where it takes seconds a clip and Parakeet is the better choice.
    /// </summary>
    internal static (string Text, bool Warning) DescribeRunningStatus(ISpeechModel running, string backend) =>
        running is WhisperModel && backend.StartsWith("CPU", StringComparison.Ordinal)
            ? ($"Ready · {backend} — Whisper is very slow without a GPU; Parakeet is the better choice here.", true)
            : ($"Ready · {backend}", false);

    /// <summary>Formats a byte count as e.g. "660 MB" or "1.6 GB" (decimal units, matching the tray).</summary>
    internal static string FormatDownloadSize(long bytes) =>
        bytes >= 1_000_000_000 ? $"{bytes / 1_000_000_000.0:0.0} GB" : $"{bytes / 1_000_000} MB";

    /// <summary>
    /// Builds the CPU-threads dropdown — "Auto" (persisted as <c>0</c>) then 1…<paramref name="processorCount"/>
    /// — and selects <paramref name="saved"/>. "Auto" names the count it resolves to when detection
    /// succeeded. A saved value beyond the processor count (e.g. settings copied from a bigger machine)
    /// is kept as an extra entry so it round-trips through Save unchanged.
    /// </summary>
    internal static (List<CpuThreadsOption> Options, CpuThreadsOption Selected) ResolveCpuThreadsSelection(
        int saved, int processorCount, int? autoResolvesTo)
    {
        string auto = autoResolvesTo is int n && n > 0 ? $"Auto ({n} performance cores)" : "Auto";
        var options = new List<CpuThreadsOption> { new(auto, 0) };
        options.AddRange(Enumerable.Range(1, Math.Max(1, processorCount)).Select(i => new CpuThreadsOption($"{i}", i)));
        if (saved > processorCount)
        {
            options.Add(new CpuThreadsOption($"{saved}", saved));
        }

        CpuThreadsOption selected = options.FirstOrDefault(o => o.Value == Math.Max(0, saved)) ?? options[0];
        return (options, selected);
    }

    /// <summary>
    /// Whether saving <paramref name="edited"/> over <paramref name="saved"/> needs an app restart to take
    /// effect. The microphone is read live and the glossary is swapped in live, so neither needs one;
    /// every other setting binds at startup.
    /// </summary>
    internal static bool RequiresRestart(AppSettings saved, AppSettings edited) =>
        saved with { AudioDevice = edited.AudioDevice, PlaySounds = edited.PlaySounds } != edited;

    /// <summary>Renders a virtual-key code as a readable label for the bind button.</summary>
    internal static string DescribeKey(int vk) => vk switch
    {
        0x5C => "Right Windows",
        0x5B => "Left Windows",
        _ => KeyInterop.KeyFromVirtualKey(vk) is var key && key != Key.None
            ? key.ToString()
            : $"Key 0x{vk:X2}",
    };

    /// <summary>
    /// Turns the raw form values into a persisted <see cref="AppSettings"/>. A null model, device, or
    /// backend falls back to the documented defaults, and a non-numeric, blank, or negative minimum-clip
    /// or CPU-thread entry falls back to its default (the auto sentinel for threads) rather than
    /// rejecting the save. A null <paramref name="mouseButton"/> means the trigger is the keyboard key;
    /// <paramref name="pttKey"/> is persisted either way so switching back to the keyboard keeps it.
    /// A null <paramref name="pasteHotkey"/> falls back to the default chord unless
    /// <paramref name="pasteHotkeyCleared"/> says the user removed it.
    /// </summary>
    internal static AppSettings BuildSettings(
        int pttKey, ISpeechModel? model, string minClipText, bool? showIndicator,
        AudioDeviceOption? audioDevice, bool discordModeEnabled, string cpuThreadsText,
        PttMouseButton? mouseButton = null, HotkeyChord? pasteHotkey = null, bool pasteHotkeyCleared = false,
        bool glossaryEnabled = AppSettings.DefaultGlossaryEnabled, bool? playSounds = null)
    {
        int minClipMs = int.TryParse(minClipText, out int parsed) && parsed >= 0
            ? parsed
            : AppSettings.DefaultMinimumClipDurationMs;

        // A blank, non-numeric, or negative entry falls back to the 0/auto sentinel; 0 stays 0 (auto).
        int cpuThreads = int.TryParse(cpuThreadsText, out int parsedThreads) && parsedThreads >= 0
            ? parsedThreads
            : AppSettings.DefaultCpuInferenceThreads;

        return new AppSettings
        {
            PushToTalkKey = pttKey,
            PushToTalkMouseButton = mouseButton?.Id,
            MinimumClipDurationMs = minClipMs,
            Model = (model ?? SpeechModels.Default).Id,
            ShowRecordingIndicator = showIndicator ?? AppSettings.DefaultShowRecordingIndicator,
            PlaySounds = playSounds ?? AppSettings.DefaultPlaySounds,
            AudioDevice = audioDevice?.DeviceName ?? AppSettings.DefaultAudioDevice,
            DiscordModeEnabled = discordModeEnabled,
            CpuInferenceThreads = cpuThreads,
            GlossaryEnabled = glossaryEnabled,
            PasteLastTranscriptHotkey = pasteHotkeyCleared
                ? string.Empty
                : (pasteHotkey ?? HotkeyChord.DefaultPasteLastTranscript).ToString(),
        };
    }
}
