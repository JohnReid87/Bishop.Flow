using System.Linq;
using System.Windows.Input;
using Wafl.Audio;
using Wafl.Input;
using Wafl.Transcription;

namespace Wafl.Settings;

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
    /// The one-line description shown under the model dropdown: where the model runs and what that
    /// buys, plus its download size.
    /// </summary>
    internal static string DescribeModel(ParakeetModel model)
    {
        string summary = model.UsesGpu
            ? "Several times faster than the CPU, most of all on long dictation."
            : "Works on any machine.";

        return $"{summary} {FormatDownloadSize(model.SizeBytes)} download.";
    }

    /// <summary>The status line for the running model, e.g. "Ready · NVIDIA GPU (CUDA)".</summary>
    internal static string DescribeRunningStatus(string backend) => $"Ready · {backend}";

    /// <summary>
    /// What the settings window's GPU row shows for <paramref name="gpu"/>'s state: its text, the
    /// button's caption, and the download's percentage when one is running. Null when the row is hidden:
    /// the GPU is already in use, there's no NVIDIA card, or that isn't known yet.
    /// </summary>
    internal static GpuRowView? DescribeGpuSupport(
        GpuSupportState state, long bytesDownloaded, long downloadBytes, string? error, long bytesPerSecond = 0,
        bool installing = false) => state switch
    {
        GpuSupportState.Downloading when installing => new(
            $"Installing GPU support… {FormatProgress(bytesDownloaded, downloadBytes)} downloaded",
            "Cancel",
            downloadBytes == 0 ? 0 : (int)(bytesDownloaded * 100 / downloadBytes)),
        GpuSupportState.Available => new(
            $"Your NVIDIA graphics card can run dictation several times faster. GPU support is a one-off " +
            $"{FormatDownloadSize(downloadBytes)} download; the GPU speech model " +
            $"({FormatDownloadSize(ParakeetModel.Gpu.SizeBytes)}) follows after a restart.",
            "Download GPU support",
            null),
        GpuSupportState.Downloading => new(
            $"Downloading GPU support… {FormatProgress(bytesDownloaded, downloadBytes)}" +
            FormatSpeed(downloadBytes - bytesDownloaded, bytesPerSecond),
            "Cancel",
            downloadBytes == 0 ? 0 : (int)(bytesDownloaded * 100 / downloadBytes)),
        GpuSupportState.Downloaded => new(
            "GPU support is ready. Restart to switch to the GPU model.",
            "Restart now",
            null),
        GpuSupportState.Failed => new(
            $"The GPU support download failed: {error ?? "unknown error"}",
            "Try again",
            null),
        _ => null,
    };

    /// <summary>
    /// Formats download progress as e.g. "1.23 of 2.20 GB", or "120 of 660 MB" for a smaller download:
    /// fine enough that a multi-GB download visibly moves every ten megabytes.
    /// </summary>
    internal static string FormatProgress(long done, long total) =>
        total >= 1_000_000_000
            ? $"{done / 1_000_000_000.0:0.00} of {total / 1_000_000_000.0:0.00} GB"
            : $"{done / 1_000_000} of {total / 1_000_000} MB";

    /// <summary>
    /// Formats the speed and time left as e.g. " · 12.3 MB/s · about 2 min left", or nothing while the
    /// speed is still unknown.
    /// </summary>
    internal static string FormatSpeed(long bytesLeft, long bytesPerSecond)
    {
        if (bytesPerSecond <= 0)
        {
            return "";
        }

        double seconds = Math.Max(0, bytesLeft) / (double)bytesPerSecond;
        string left = seconds < 60 ? "less than a minute left" : $"about {Math.Ceiling(seconds / 60)} min left";
        return $" · {bytesPerSecond / 1_000_000.0:0.0} MB/s · {left}";
    }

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
    /// What Save does after writing the settings. Once GPU support has downloaded, Save restarts onto
    /// the GPU model: the user asked for the download, and the GPU model can't be picked from the
    /// dropdown until the runtime loads, so Save would otherwise have no way to offer that restart.
    /// Otherwise it restarts only if <paramref name="settingsRequireRestart"/> (see
    /// <see cref="RequiresRestart"/>).
    /// </summary>
    internal static SaveOutcome DecideSave(bool settingsRequireRestart, GpuSupportState? gpu) =>
        gpu == GpuSupportState.Downloaded ? SaveOutcome.RestartOntoGpu
        : settingsRequireRestart ? SaveOutcome.Restart
        : SaveOutcome.Close;

    /// <summary>
    /// Whether saving <paramref name="edited"/> over <paramref name="saved"/> needs an app restart to take
    /// effect. The microphone, the sounds, clip saving, update checks, starting with Windows, Discord mode
    /// the sync server (read when signing in) and Sync automatically apply live, the glossary is swapped in live and replacements and suggestions are read on each
    /// dictation, so none of them needs one; every other setting binds at startup. The saved model compares by the model it loaded, so an
    /// unset or retired saved id doesn't call for a restart when the form shows that model unchanged.
    /// </summary>
    internal static bool RequiresRestart(AppSettings saved, AppSettings edited) =>
        saved with
        {
            AudioDevice = edited.AudioDevice,
            PlaySounds = edited.PlaySounds,
            SaveClips = edited.SaveClips,
            StartWithWindows = edited.StartWithWindows,
            CheckForUpdates = edited.CheckForUpdates,
            DiscordModeEnabled = edited.DiscordModeEnabled,
            GlossaryEnabled = edited.GlossaryEnabled,
            ReplacementsEnabled = edited.ReplacementsEnabled,
            SuggestReplacements = edited.SuggestReplacements,
            SyncServer = edited.SyncServer,
            SyncAutomatically = edited.SyncAutomatically,
            Model = SpeechModels.FromId(saved.Model).Id,
        } != edited;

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
        int pttKey, ParakeetModel? model, string minClipText, bool? showIndicator,
        AudioDeviceOption? audioDevice, bool discordModeEnabled, string cpuThreadsText,
        PttMouseButton? mouseButton = null, HotkeyChord? pasteHotkey = null, bool pasteHotkeyCleared = false,
        bool glossaryEnabled = AppSettings.DefaultGlossaryEnabled, bool? playSounds = null,
        bool? saveClips = null, bool? startWithWindows = null, bool? checkForUpdates = null,
        bool replacementsEnabled = AppSettings.DefaultReplacementsEnabled,
        bool suggestReplacements = AppSettings.DefaultSuggestReplacements)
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
            SaveClips = saveClips ?? AppSettings.DefaultSaveClips,
            StartWithWindows = startWithWindows ?? AppSettings.DefaultStartWithWindows,
            CheckForUpdates = checkForUpdates ?? AppSettings.DefaultCheckForUpdates,
            AudioDevice = audioDevice?.DeviceName ?? AppSettings.DefaultAudioDevice,
            DiscordModeEnabled = discordModeEnabled,
            CpuInferenceThreads = cpuThreads,
            GlossaryEnabled = glossaryEnabled,
            ReplacementsEnabled = replacementsEnabled,
            SuggestReplacements = suggestReplacements,
            PasteLastTranscriptHotkey = pasteHotkeyCleared
                ? string.Empty
                : (pasteHotkey ?? HotkeyChord.DefaultPasteLastTranscript).ToString(),
        };
    }
}

/// <summary>The settings window's GPU row: its text, button caption, and download percentage (if downloading).</summary>
internal sealed record GpuRowView(string Text, string Button, int? Percent);

/// <summary>What the settings window's Save button does once the settings are written.</summary>
internal enum SaveOutcome
{
    /// <summary>Everything changed applies live: just close the window.</summary>
    Close,

    /// <summary>A change only applies at startup: restart the app.</summary>
    Restart,

    /// <summary>GPU support has downloaded: restart and switch to the GPU model.</summary>
    RestartOntoGpu,
}
