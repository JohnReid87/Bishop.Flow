using Bishop.Flow.Audio;
using Bishop.Flow.Input;
using Bishop.Flow.Settings;
using Bishop.Flow.Transcription;

namespace Bishop.Flow.Tests.Settings;

public class SettingsWindowTests
{
    [Theory]
    [InlineData(0x5C, "Right Windows")]
    [InlineData(0x5B, "Left Windows")]
    [InlineData(0x41, "A")]            // VK_A maps straight through to Key.A
    public void DescribeKey_KnownCodes_RenderReadableLabels(int vk, string expected)
    {
        SettingsFormLogic.DescribeKey(vk).Should().Be(expected);
    }

    [Fact]
    public void DescribeKey_UnmappedCode_FallsBackToHexLabel()
    {
        // VK 0 maps to Key.None, so the switch falls through to the raw-hex fallback.
        SettingsFormLogic.DescribeKey(0x00).Should().Be("Key 0x00");
    }

    [Fact]
    public void BuildSettings_ValidValues_RoundTripThrough()
    {
        var device = new AudioDeviceOption("Headset", "Headset Microphone");

        AppSettings settings = SettingsFormLogic.BuildSettings(
            pttKey: 0x42,
            model: WhisperModel.LargeV3Turbo,
            minClipText: "500",
            showIndicator: false,
            audioDevice: device,
            discordModeEnabled: true,
            cpuThreadsText: "6",
            backend: WhisperBackend.Vulkan);

        settings.PushToTalkKey.Should().Be(0x42);
        settings.MinimumClipDurationMs.Should().Be(500);
        settings.Model.Should().Be("large-v3-turbo");
        settings.ShowRecordingIndicator.Should().BeFalse();
        settings.AudioDevice.Should().Be("Headset Microphone");
        settings.DiscordModeEnabled.Should().BeTrue();
        settings.CpuInferenceThreads.Should().Be(6);
        settings.InferenceBackend.Should().Be("vulkan");
    }

    [Fact]
    public void BuildSettings_NullMouseButton_PersistsNullSoTheTriggerIsTheKeyboardKey()
    {
        AppSettings settings = BuildWithDefaults(mouseButton: null);

        settings.PushToTalkMouseButton.Should().BeNull();
        settings.PushToTalkTrigger.Kind.Should().Be(PttTriggerKind.Keyboard);
    }

    [Fact]
    public void BuildSettings_MouseButton_PersistsItsIdAndKeepsTheKeyboardKey()
    {
        AppSettings settings = SettingsFormLogic.BuildSettings(
            pttKey: 0x42,
            model: null,
            minClipText: "300",
            showIndicator: true,
            audioDevice: null,
            discordModeEnabled: false,
            cpuThreadsText: "0",
            backend: null,
            mouseButton: PttMouseButton.XButton1);

        settings.PushToTalkMouseButton.Should().Be("x1");
        settings.PushToTalkTrigger.Kind.Should().Be(PttTriggerKind.Mouse);
        // The keyboard key is still persisted, so switching back to it keeps the prior binding.
        settings.PushToTalkKey.Should().Be(0x42);
    }

    [Fact]
    public void ResolveTriggerSelection_NullSavedButton_SelectsTheLeadingKeyboardOption()
    {
        (List<PttTriggerOption> options, PttTriggerOption selected) =
            SettingsFormLogic.ResolveTriggerSelection(null);

        selected.Should().BeSameAs(options[0]);
        selected.MouseButton.Should().BeNull();
        // Keyboard option plus every offered mouse button.
        options.Count.Should().Be(PttMouseButton.All.Count + 1);
    }

    [Fact]
    public void ResolveTriggerSelection_SavedButton_SelectsTheMatchingOption()
    {
        (_, PttTriggerOption selected) = SettingsFormLogic.ResolveTriggerSelection(PttMouseButton.XButton1);

        selected.MouseButton!.Id.Should().Be("x1");
    }

    [Fact]
    public void BuildSettings_NullBackend_FallsBackToDefaultBackend()
    {
        AppSettings settings = BuildWithDefaults(backend: null);

        settings.InferenceBackend.Should().Be(WhisperBackend.Default.Id);
    }

    [Fact]
    public void BuildSettings_NullModel_FallsBackToDefaultModel()
    {
        AppSettings settings = BuildWithDefaults(model: null);

        settings.Model.Should().Be("parakeet-unified");
    }

    [Fact]
    public void BuildSettings_NullDevice_FallsBackToDefaultAudioDevice()
    {
        AppSettings settings = BuildWithDefaults(audioDevice: null);

        settings.AudioDevice.Should().Be(AppSettings.DefaultAudioDevice);
    }

    [Fact]
    public void BuildSettings_NullBeamSearch_FallsBackToDefaultOff()
    {
        AppSettings settings = BuildWithDefaults(beamSearch: null);

        settings.BeamSearchEnabled.Should().BeFalse();
        AppSettings.DefaultBeamSearchEnabled.Should().BeFalse();
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void BuildSettings_BeamSearch_IsPersistedAsChosen(bool beamSearch)
    {
        BuildWithDefaults(beamSearch: beamSearch).BeamSearchEnabled.Should().Be(beamSearch);
    }

    [Fact]
    public void BuildSettings_NullShowIndicator_FallsBackToDefault()
    {
        AppSettings settings = BuildWithDefaults(showIndicator: null);

        settings.ShowRecordingIndicator.Should().Be(AppSettings.DefaultShowRecordingIndicator);
    }

    [Theory]
    [InlineData("abc")]   // non-numeric
    [InlineData("")]      // blank
    [InlineData("-5")]    // negative is rejected, not clamped
    public void BuildSettings_InvalidMinClip_FallsBackToDefaultGate(string minClipText)
    {
        AppSettings settings = BuildWithDefaults(minClipText: minClipText);

        settings.MinimumClipDurationMs.Should().Be(AppSettings.DefaultMinimumClipDurationMs);
    }

    [Fact]
    public void BuildSettings_ZeroMinClip_IsAccepted()
    {
        AppSettings settings = BuildWithDefaults(minClipText: "0");

        settings.MinimumClipDurationMs.Should().Be(0);
    }

    [Theory]
    [InlineData("abc")]   // non-numeric
    [InlineData("")]      // blank
    [InlineData("-2")]    // negative is rejected, not clamped
    public void BuildSettings_InvalidCpuThreads_FallsBackToAutoSentinel(string cpuThreadsText)
    {
        AppSettings settings = BuildWithDefaults(cpuThreadsText: cpuThreadsText);

        settings.CpuInferenceThreads.Should().Be(AppSettings.DefaultCpuInferenceThreads);
    }

    [Fact]
    public void BuildSettings_ZeroCpuThreads_IsAcceptedAsAuto()
    {
        AppSettings settings = BuildWithDefaults(cpuThreadsText: "0");

        settings.CpuInferenceThreads.Should().Be(0);
    }

    [Fact]
    public void BuildSettings_PositiveCpuThreads_IsAcceptedAsOverride()
    {
        AppSettings settings = BuildWithDefaults(cpuThreadsText: "8");

        settings.CpuInferenceThreads.Should().Be(8);
    }

    [Fact]
    public void ResolveAudioDeviceSelection_SavedDeviceConnected_SelectsItWithoutAddingEntries()
    {
        IReadOnlyList<AudioDeviceOption> connected = Connected();

        (List<AudioDeviceOption> options, AudioDeviceOption selected) =
            SettingsFormLogic.ResolveAudioDeviceSelection(connected, "Headset");

        options.Count.Should().Be(connected.Count);
        selected.DeviceName.Should().Be("Headset");
    }

    [Fact]
    public void ResolveAudioDeviceSelection_MatchesCaseInsensitively()
    {
        (_, AudioDeviceOption selected) =
            SettingsFormLogic.ResolveAudioDeviceSelection(Connected(), "headset");

        selected.DeviceName.Should().Be("Headset");
    }

    [Fact]
    public void ResolveAudioDeviceSelection_EmptySavedDevice_SelectsTheLeadingDefault()
    {
        (List<AudioDeviceOption> options, AudioDeviceOption selected) =
            SettingsFormLogic.ResolveAudioDeviceSelection(Connected(), "");

        selected.Should().BeSameAs(options[0]);
        selected.DeviceName.Should().Be("");
    }

    [Fact]
    public void ResolveAudioDeviceSelection_SavedDeviceAbsent_AppendsNotConnectedEntryAndSelectsIt()
    {
        IReadOnlyList<AudioDeviceOption> connected = Connected();

        (List<AudioDeviceOption> options, AudioDeviceOption selected) =
            SettingsFormLogic.ResolveAudioDeviceSelection(connected, "Old Mic");

        options.Count.Should().Be(connected.Count + 1);
        selected.Should().BeSameAs(options[^1]);
        selected.DeviceName.Should().Be("Old Mic");
        selected.DisplayName.Should().Be("Old Mic (not connected)");
    }

    private static AppSettings BuildWithDefaults(
        int pttKey = 0x5C,
        WhisperModel? model = null,
        string minClipText = "300",
        bool? showIndicator = true,
        AudioDeviceOption? audioDevice = null,
        bool discordModeEnabled = false,
        string cpuThreadsText = "0",
        WhisperBackend? backend = null,
        PttMouseButton? mouseButton = null,
        bool? beamSearch = null) =>
        SettingsFormLogic.BuildSettings(
            pttKey, model, minClipText, showIndicator, audioDevice, discordModeEnabled, cpuThreadsText, backend,
            mouseButton, beamSearch);

    private static IReadOnlyList<AudioDeviceOption> Connected() =>
    [
        new AudioDeviceOption(AudioDeviceEnumerator.SystemDefaultLabel, ""),
        new AudioDeviceOption("Headset", "Headset"),
    ];
}
