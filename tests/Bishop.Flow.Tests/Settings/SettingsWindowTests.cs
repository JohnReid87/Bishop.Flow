using Bishop.Flow.Audio;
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
        Assert.Equal(expected, SettingsFormLogic.DescribeKey(vk));
    }

    [Fact]
    public void DescribeKey_UnmappedCode_FallsBackToHexLabel()
    {
        // VK 0 maps to Key.None, so the switch falls through to the raw-hex fallback.
        Assert.Equal("Key 0x00", SettingsFormLogic.DescribeKey(0x00));
    }

    [Fact]
    public void BuildSettings_ValidValues_RoundTripThrough()
    {
        var device = new AudioDeviceOption("Headset", "Headset Microphone");

        AppSettings settings = SettingsFormLogic.BuildSettings(
            pttKey: 0x42,
            model: WhisperModel.TinyEn,
            minClipText: "500",
            showIndicator: false,
            audioDevice: device,
            discordModeEnabled: true);

        Assert.Equal(0x42, settings.PushToTalkKey);
        Assert.Equal(500, settings.MinimumClipDurationMs);
        Assert.Equal("tiny.en", settings.Model);
        Assert.False(settings.ShowRecordingIndicator);
        Assert.Equal("Headset Microphone", settings.AudioDevice);
        Assert.True(settings.DiscordModeEnabled);
    }

    [Fact]
    public void BuildSettings_NullModel_FallsBackToDefaultModel()
    {
        AppSettings settings = BuildWithDefaults(model: null);

        Assert.Equal(WhisperModel.Default.Id, settings.Model);
    }

    [Fact]
    public void BuildSettings_NullDevice_FallsBackToDefaultAudioDevice()
    {
        AppSettings settings = BuildWithDefaults(audioDevice: null);

        Assert.Equal(AppSettings.DefaultAudioDevice, settings.AudioDevice);
    }

    [Fact]
    public void BuildSettings_NullShowIndicator_FallsBackToDefault()
    {
        AppSettings settings = BuildWithDefaults(showIndicator: null);

        Assert.Equal(AppSettings.DefaultShowRecordingIndicator, settings.ShowRecordingIndicator);
    }

    [Theory]
    [InlineData("abc")]   // non-numeric
    [InlineData("")]      // blank
    [InlineData("-5")]    // negative is rejected, not clamped
    public void BuildSettings_InvalidMinClip_FallsBackToDefaultGate(string minClipText)
    {
        AppSettings settings = BuildWithDefaults(minClipText: minClipText);

        Assert.Equal(AppSettings.DefaultMinimumClipDurationMs, settings.MinimumClipDurationMs);
    }

    [Fact]
    public void BuildSettings_ZeroMinClip_IsAccepted()
    {
        AppSettings settings = BuildWithDefaults(minClipText: "0");

        Assert.Equal(0, settings.MinimumClipDurationMs);
    }

    [Fact]
    public void ResolveAudioDeviceSelection_SavedDeviceConnected_SelectsItWithoutAddingEntries()
    {
        IReadOnlyList<AudioDeviceOption> connected = Connected();

        (List<AudioDeviceOption> options, AudioDeviceOption selected) =
            SettingsFormLogic.ResolveAudioDeviceSelection(connected, "Headset");

        Assert.Equal(connected.Count, options.Count);
        Assert.Equal("Headset", selected.DeviceName);
    }

    [Fact]
    public void ResolveAudioDeviceSelection_MatchesCaseInsensitively()
    {
        (_, AudioDeviceOption selected) =
            SettingsFormLogic.ResolveAudioDeviceSelection(Connected(), "headset");

        Assert.Equal("Headset", selected.DeviceName);
    }

    [Fact]
    public void ResolveAudioDeviceSelection_EmptySavedDevice_SelectsTheLeadingDefault()
    {
        (List<AudioDeviceOption> options, AudioDeviceOption selected) =
            SettingsFormLogic.ResolveAudioDeviceSelection(Connected(), "");

        Assert.Same(options[0], selected);
        Assert.Equal("", selected.DeviceName);
    }

    [Fact]
    public void ResolveAudioDeviceSelection_SavedDeviceAbsent_AppendsNotConnectedEntryAndSelectsIt()
    {
        IReadOnlyList<AudioDeviceOption> connected = Connected();

        (List<AudioDeviceOption> options, AudioDeviceOption selected) =
            SettingsFormLogic.ResolveAudioDeviceSelection(connected, "Old Mic");

        Assert.Equal(connected.Count + 1, options.Count);
        Assert.Same(options[^1], selected);
        Assert.Equal("Old Mic", selected.DeviceName);
        Assert.Equal("Old Mic (not connected)", selected.DisplayName);
    }

    private static AppSettings BuildWithDefaults(
        int pttKey = 0x5C,
        WhisperModel? model = null,
        string minClipText = "300",
        bool? showIndicator = true,
        AudioDeviceOption? audioDevice = null,
        bool discordModeEnabled = false) =>
        SettingsFormLogic.BuildSettings(
            pttKey, model, minClipText, showIndicator, audioDevice, discordModeEnabled);

    private static IReadOnlyList<AudioDeviceOption> Connected() =>
    [
        new AudioDeviceOption(AudioDeviceEnumerator.SystemDefaultLabel, ""),
        new AudioDeviceOption("Headset", "Headset"),
    ];
}
