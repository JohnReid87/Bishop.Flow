using Bishop.Flow.Settings;
using Bishop.Flow.Transcription;

namespace Bishop.Flow.Tests.Settings;

public class SettingsFormLogicRestartTests
{
    private static readonly AppSettings Saved = new() { Model = "parakeet-unified", AudioDevice = "" };

    [Fact]
    public void RequiresRestart_IdenticalSettings_IsFalse()
    {
        SettingsFormLogic.RequiresRestart(Saved, Saved with { }).Should().BeFalse();
    }

    [Fact]
    public void RequiresRestart_MicrophoneIsLive_IsFalse()
    {
        SettingsFormLogic.RequiresRestart(Saved, Saved with { AudioDevice = "Headset" }).Should().BeFalse();
    }

    [Fact]
    public void RequiresRestart_SoundsAreLive_IsFalse()
    {
        SettingsFormLogic.RequiresRestart(Saved, Saved with { PlaySounds = false }).Should().BeFalse();
    }

    [Theory]
    [InlineData("model")]
    [InlineData("key")]
    [InlineData("mouse trigger")]
    [InlineData("min clip")]
    [InlineData("threads")]
    [InlineData("indicator")]
    [InlineData("paste hotkey")]
    public void RequiresRestart_StartupBoundSetting_IsTrue(string change)
    {
        AppSettings edited = change switch
        {
            "model" => Saved with { Model = "large-v3-turbo" },
            "key" => Saved with { PushToTalkKey = 0x78 },
            "mouse trigger" => Saved with { PushToTalkMouseButton = "x1" },
            "min clip" => Saved with { MinimumClipDurationMs = 500 },
            "threads" => Saved with { CpuInferenceThreads = 4 },
            "indicator" => Saved with { ShowRecordingIndicator = false },
            "paste hotkey" => Saved with { PasteLastTranscriptHotkey = "Ctrl+Shift+F9" },
            _ => throw new ArgumentException(change),
        };

        SettingsFormLogic.RequiresRestart(Saved, edited).Should().BeTrue(change);
    }

    [Theory]
    [InlineData("parakeet-unified", "CPU (sherpa-onnx, 8 threads)", false)]
    [InlineData("large-v3-turbo", "GPU (CUDA)", false)]
    [InlineData("large-v3-turbo", "CPU", true)]           // Whisper fell back to the CPU: warn
    [InlineData("large-v3-turbo", "CPU (no AVX)", true)]
    public void DescribeRunningStatus_WarnsOnlyWhenWhisperIsOnTheCpu(string model, string backend, bool warning)
    {
        (string text, bool warns) = SettingsFormLogic.DescribeRunningStatus(SpeechModels.FromId(model), backend);

        text.Should().StartWith($"Ready · {backend}");
        warns.Should().Be(warning);
        if (warning)
        {
            text.Should().Contain("Parakeet");
        }
    }

    [Theory]
    [InlineData("parakeet-unified", "Most accurate on fast or noisy speech")]
    [InlineData("large-v3-turbo", "NVIDIA GPU")]
    public void DescribeModel_SaysWhatTheModelIsForAndItsSize(string id, string expected)
    {
        ISpeechModel model = SpeechModels.FromId(id);

        string description = SettingsFormLogic.DescribeModel(model);

        description.Should().Contain(expected).And.EndWith(" download.");
        description.Should().Contain(SettingsFormLogic.FormatDownloadSize(model.SizeBytes));
    }

    [Fact]
    public void DescribeModel_EveryOfferedModelHasItsOwnDescription()
    {
        SpeechModels.All.Select(SettingsFormLogic.DescribeModel).Should().OnlyHaveUniqueItems();
    }

    [Theory]
    [InlineData(663_043_117, "663 MB")]
    [InlineData(75_000_000, "75 MB")]
    [InlineData(1_624_000_000, "1.6 GB")]
    public void FormatDownloadSize_UsesMbBelowAGigabyte(long bytes, string expected)
    {
        SettingsFormLogic.FormatDownloadSize(bytes).Should().Be(expected);
    }

    [Fact]
    public void ResolveCpuThreadsSelection_ListsAutoThenEachCount_AndSelectsTheSavedValue()
    {
        var (options, selected) = SettingsFormLogic.ResolveCpuThreadsSelection(saved: 4, processorCount: 8, autoResolvesTo: 6);

        options.Select(o => o.Value).Should().Equal(0, 1, 2, 3, 4, 5, 6, 7, 8);
        options[0].DisplayName.Should().Be("Auto (6 performance cores)");
        selected.Value.Should().Be(4);
    }

    [Fact]
    public void ResolveCpuThreadsSelection_AutoWithoutDetection_IsPlainAuto()
    {
        var (options, selected) = SettingsFormLogic.ResolveCpuThreadsSelection(saved: 0, processorCount: 4, autoResolvesTo: null);

        options[0].DisplayName.Should().Be("Auto");
        selected.Should().BeSameAs(options[0]);
    }

    [Fact]
    public void ResolveCpuThreadsSelection_SavedValueAboveProcessorCount_RoundTrips()
    {
        var (options, selected) = SettingsFormLogic.ResolveCpuThreadsSelection(saved: 24, processorCount: 16, autoResolvesTo: 8);

        selected.Value.Should().Be(24);
        options[^1].Should().BeSameAs(selected);
    }
}
