using Wafl.Audio;
using Wafl.Input;
using Wafl.Settings;
using Wafl.Transcription;

namespace Wafl.Tests.Settings;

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
            model: ParakeetModel.Gpu,
            minClipText: "500",
            showIndicator: false,
            audioDevice: device,
            discordModeEnabled: true,
            cpuThreadsText: "6");

        settings.PushToTalkKey.Should().Be(0x42);
        settings.MinimumClipDurationMs.Should().Be(500);
        settings.Model.Should().Be("parakeet-unified-gpu");
        settings.ShowRecordingIndicator.Should().BeFalse();
        settings.AudioDevice.Should().Be("Headset Microphone");
        settings.DiscordModeEnabled.Should().BeTrue();
        settings.CpuInferenceThreads.Should().Be(6);
        settings.GlossaryEnabled.Should().BeTrue();
    }

    [Fact]
    public void BuildSettings_NullMouseButton_PersistsNullSoTheTriggerIsTheKeyboardKey()
    {
        AppSettings settings = BuildWithDefaults(mouseButton: null);

        settings.PushToTalkMouseButton.Should().BeNull();
        settings.PushToTalkTrigger.Kind.Should().Be(PttTriggerKind.Keyboard);
    }

    [Theory]
    [InlineData(true, true)]
    [InlineData(false, false)]
    [InlineData(null, false)] // unset falls back to the default: off
    public void BuildSettings_SaveClips_PersistsTheChoice_DefaultingToOff(bool? saveClips, bool expected)
    {
        AppSettings settings = SettingsFormLogic.BuildSettings(
            pttKey: 0x5C, model: null, minClipText: "300", showIndicator: true, audioDevice: null,
            discordModeEnabled: false, cpuThreadsText: "0", saveClips: saveClips);

        settings.SaveClips.Should().Be(expected);
    }

    [Theory]
    [InlineData(false, false, false, false)]
    [InlineData(true, true, true, true)]
    [InlineData(null, null, true, true)] // unset falls back to the defaults: both on
    public void BuildSettings_StartWithWindowsAndUpdateChecks_PersistTheChoice(
        bool? startWithWindows, bool? checkForUpdates, bool expectedStart, bool expectedCheck)
    {
        AppSettings settings = SettingsFormLogic.BuildSettings(
            pttKey: 0x5C, model: null, minClipText: "300", showIndicator: true, audioDevice: null,
            discordModeEnabled: false, cpuThreadsText: "0",
            startWithWindows: startWithWindows, checkForUpdates: checkForUpdates);

        settings.StartWithWindows.Should().Be(expectedStart);
        settings.CheckForUpdates.Should().Be(expectedCheck);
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
    public void BuildSettings_NullModel_FallsBackToDefaultModel()
    {
        AppSettings settings = BuildWithDefaults(model: null);

        settings.Model.Should().Be(SpeechModels.Default.Id);
    }

    [Fact]
    public void BuildSettings_NullDevice_FallsBackToDefaultAudioDevice()
    {
        AppSettings settings = BuildWithDefaults(audioDevice: null);

        settings.AudioDevice.Should().Be(AppSettings.DefaultAudioDevice);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void BuildSettings_CarriesTheGlossaryToggleThrough(bool enabled)
    {
        BuildWithDefaults(glossaryEnabled: enabled).GlossaryEnabled.Should().Be(enabled);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void BuildSettings_CarriesTheReplacementsToggleThrough(bool enabled)
    {
        SettingsFormLogic.BuildSettings(
                0x5C, null, "300", true, null, discordModeEnabled: false, cpuThreadsText: "0",
                replacementsEnabled: enabled)
            .ReplacementsEnabled.Should().Be(enabled);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void BuildSettings_CarriesTheSuggestionsToggleThrough(bool enabled)
    {
        SettingsFormLogic.BuildSettings(
                0x5C, null, "300", true, null, discordModeEnabled: false, cpuThreadsText: "0",
                suggestReplacements: enabled)
            .SuggestReplacements.Should().Be(enabled);
    }

    private static AppSettings BuildWithDefaults(
        int pttKey = 0x5C,
        ParakeetModel? model = null,
        string minClipText = "300",
        bool? showIndicator = true,
        AudioDeviceOption? audioDevice = null,
        bool discordModeEnabled = false,
        string cpuThreadsText = "0",
        PttMouseButton? mouseButton = null,
        bool glossaryEnabled = true) =>
        SettingsFormLogic.BuildSettings(
            pttKey, model, minClipText, showIndicator, audioDevice, discordModeEnabled, cpuThreadsText,
            mouseButton, glossaryEnabled: glossaryEnabled);

    private static IReadOnlyList<AudioDeviceOption> Connected() =>
    [
        new AudioDeviceOption(AudioDeviceEnumerator.SystemDefaultLabel, ""),
        new AudioDeviceOption("Headset", "Headset"),
    ];
}
