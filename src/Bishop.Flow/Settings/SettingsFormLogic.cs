using System.Linq;
using System.Windows.Input;
using Bishop.Flow.Audio;
using Bishop.Flow.Transcription;

namespace Bishop.Flow.Settings;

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
    /// Turns the raw form values into a persisted <see cref="AppSettings"/>. A null model or device falls
    /// back to the documented defaults, and a non-numeric, blank, or negative minimum-clip entry falls back
    /// to the default gate rather than rejecting the save.
    /// </summary>
    internal static AppSettings BuildSettings(
        int pttKey, WhisperModel? model, string minClipText, bool? showIndicator,
        AudioDeviceOption? audioDevice, bool discordModeEnabled)
    {
        int minClipMs = int.TryParse(minClipText, out int parsed) && parsed >= 0
            ? parsed
            : AppSettings.DefaultMinimumClipDurationMs;

        return new AppSettings
        {
            PushToTalkKey = pttKey,
            MinimumClipDurationMs = minClipMs,
            Model = (model ?? WhisperModel.Default).Id,
            ShowRecordingIndicator = showIndicator ?? AppSettings.DefaultShowRecordingIndicator,
            AudioDevice = audioDevice?.DeviceName ?? AppSettings.DefaultAudioDevice,
            DiscordModeEnabled = discordModeEnabled,
        };
    }
}
