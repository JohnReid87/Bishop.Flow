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
        var options = new List<PttTriggerOption> { new("Keyboard key (bound above)", null) };
        options.AddRange(PttMouseButton.All.Select(button => new PttTriggerOption(button.DisplayName, button)));

        PttTriggerOption selected =
            options.FirstOrDefault(option => option.MouseButton?.Id == savedMouseButton?.Id) ?? options[0];

        return (options, selected);
    }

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
    /// A null <paramref name="beamSearch"/> falls back to the default (off).
    /// </summary>
    internal static AppSettings BuildSettings(
        int pttKey, ISpeechModel? model, string minClipText, bool? showIndicator,
        AudioDeviceOption? audioDevice, bool discordModeEnabled, string cpuThreadsText,
        WhisperBackend? backend, PttMouseButton? mouseButton = null, bool? beamSearch = null)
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
            AudioDevice = audioDevice?.DeviceName ?? AppSettings.DefaultAudioDevice,
            DiscordModeEnabled = discordModeEnabled,
            CpuInferenceThreads = cpuThreads,
            InferenceBackend = (backend ?? WhisperBackend.Default).Id,
            BeamSearchEnabled = beamSearch ?? AppSettings.DefaultBeamSearchEnabled,
        };
    }
}
