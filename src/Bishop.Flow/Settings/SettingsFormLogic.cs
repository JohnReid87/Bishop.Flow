using System.Linq;
using System.Windows.Input;
using Bishop.Flow.Audio;
using Bishop.Flow.Transcription;

namespace Bishop.Flow.Settings;

/// <summary>
/// View-independent logic backing <see cref="SettingsWindow"/>: the pure functions that resolve the
/// audio-device selection, label hotkeys, turn raw form values into a persisted <see cref="AppSettings"/>,
/// and parse/describe the glossary. Kept out of the code-behind so it stays unit-testable and the window
/// itself reduces to event wiring and view binding.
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

    /// <summary>
    /// Turns the glossary text box (one term per line) into a clean term list: trims each line, drops
    /// blanks, and removes case-insensitive duplicates while preserving the first occurrence's order and
    /// casing.
    /// </summary>
    internal static List<string> ParseGlossary(string text)
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var terms = new List<string>();
        foreach (string line in text.Split('\n'))
        {
            string trimmed = line.Trim();
            if (trimmed.Length > 0 && seen.Add(trimmed))
            {
                terms.Add(trimmed);
            }
        }

        return terms;
    }

    /// <summary>
    /// Describes the glossary box's term count against the prompt budget for the live hint. Reuses
    /// <see cref="GlossaryPrompt.Curate"/> so the UI and the transcriber agree on what "fits": when every
    /// term survives curation the hint reassures, and when the tail would be dropped it names how many
    /// terms will actually prime decoding.
    /// </summary>
    internal static string DescribeGlossaryBudget(string text)
    {
        List<string> terms = ParseGlossary(text);
        if (terms.Count == 0)
        {
            return "No glossary terms.";
        }

        int kept = GlossaryPrompt.Curate(terms).Count;
        string plural = terms.Count == 1 ? "term" : "terms";
        return kept < terms.Count
            ? $"{terms.Count} {plural} — only the first {kept} will be used."
            : $"{terms.Count} {plural} — well within budget.";
    }
}
