using Wafl.Settings;
using Wafl.Transcription;

namespace Wafl.Tests.Settings;

public class SettingsFormLogicRestartTests
{
    private static readonly AppSettings Saved = new() { Model = "parakeet-unified", AudioDevice = "" };

    [Fact]
    public void RequiresRestart_IdenticalSettings_IsFalse()
    {
        SettingsFormLogic.RequiresRestart(Saved, Saved with { }).Should().BeFalse();
    }

    [Fact]
    public void RequiresRestart_SyncAutomaticallyAppliesLive_IsFalse()
    {
        SettingsFormLogic.RequiresRestart(Saved, Saved with { SyncAutomatically = false }).Should().BeFalse();
    }

    [Fact]
    public void RequiresRestart_SyncServerIsReadWhenSigningIn_IsFalse()
    {
        SettingsFormLogic.RequiresRestart(Saved, Saved with { SyncServer = "http://localhost:5199" }).Should().BeFalse();
    }

    [Fact]
    public void RequiresRestart_MicrophoneIsLive_IsFalse()
    {
        SettingsFormLogic.RequiresRestart(Saved, Saved with { AudioDevice = "Headset" }).Should().BeFalse();
    }

    [Fact]
    public void RequiresRestart_SuggestionsAreLive_IsFalse()
    {
        SettingsFormLogic.RequiresRestart(Saved, Saved with { SuggestReplacements = false }).Should().BeFalse();
    }

    [Fact]
    public void RequiresRestart_SoundsAreLive_IsFalse()
    {
        SettingsFormLogic.RequiresRestart(Saved, Saved with { PlaySounds = false }).Should().BeFalse();
    }

    [Fact]
    public void RequiresRestart_DiscordModeIsLive_IsFalse()
    {
        SettingsFormLogic.RequiresRestart(Saved, Saved with { DiscordModeEnabled = !Saved.DiscordModeEnabled })
            .Should().BeFalse();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void DecideSave_GpuSupportDownloaded_RestartsOntoTheGpu(bool settingsRequireRestart)
    {
        SettingsFormLogic.DecideSave(settingsRequireRestart, GpuSupportState.Downloaded)
            .Should().Be(SaveOutcome.RestartOntoGpu);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("Checking")]
    [InlineData("NoNvidiaGpu")]
    [InlineData("Active")]
    [InlineData("Available")]
    [InlineData("Downloading")]
    [InlineData("Failed")]
    public void DecideSave_GpuNotWaitingOnARestart_FollowsTheSettings(string? state)
    {
        GpuSupportState? gpu = state is null ? null : Enum.Parse<GpuSupportState>(state);

        SettingsFormLogic.DecideSave(true, gpu).Should().Be(SaveOutcome.Restart);
        SettingsFormLogic.DecideSave(false, gpu).Should().Be(SaveOutcome.Close);
    }

    [Theory]
    [InlineData("Checking")]
    [InlineData("NoNvidiaGpu")]
    [InlineData("Active")]
    public void DescribeGpuSupport_NothingToOffer_HidesTheRow(string state)
    {
        SettingsFormLogic.DescribeGpuSupport(Enum.Parse<GpuSupportState>(state), 0, 2_200_000_000, null).Should().BeNull();
    }

    [Fact]
    public void DescribeGpuSupport_Available_OffersTheDownloadWithItsSizes()
    {
        GpuRowView view = SettingsFormLogic.DescribeGpuSupport(GpuSupportState.Available, 0, 2_200_000_000, null)!;

        view.Text.Should().Contain("2.2 GB download")
            .And.Contain($"({SettingsFormLogic.FormatDownloadSize(ParakeetModel.Gpu.SizeBytes)})");
        view.Button.Should().Be("Download GPU support");
        view.Percent.Should().BeNull();
    }

    [Fact]
    public void DescribeGpuSupport_Downloading_ShowsProgress_AndOffersCancel()
    {
        GpuRowView view = SettingsFormLogic.DescribeGpuSupport(GpuSupportState.Downloading, 550_000_000, 2_200_000_000, null)!;

        view.Text.Should().Be("Downloading GPU support… 0.55 of 2.20 GB");
        view.Button.Should().Be("Cancel");
        view.Percent.Should().Be(25);
    }

    [Fact]
    public void DescribeGpuSupport_Installing_SaysSo_WithoutASpeed_AndStillOffersCancel()
    {
        GpuRowView view = SettingsFormLogic.DescribeGpuSupport(
            GpuSupportState.Downloading, 2_200_000_000, 2_200_000_000, null, bytesPerSecond: 15_000_000, installing: true)!;

        view.Text.Should().Be("Installing GPU support… 2.20 of 2.20 GB downloaded");
        view.Button.Should().Be("Cancel");
        view.Percent.Should().Be(100);
    }

    [Theory]
    [InlineData(1_650_000_000, 15_000_000, "Downloading GPU support… 0.55 of 2.20 GB · 15.0 MB/s · about 2 min left")]
    [InlineData(150_000_000, 15_000_000, "Downloading GPU support… 2.05 of 2.20 GB · 15.0 MB/s · less than a minute left")]
    public void DescribeGpuSupport_Downloading_ShowsTheSpeedAndTimeLeft(long bytesLeft, long bytesPerSecond, string expected)
    {
        SettingsFormLogic.DescribeGpuSupport(
                GpuSupportState.Downloading, 2_200_000_000 - bytesLeft, 2_200_000_000, null, bytesPerSecond)!
            .Text.Should().Be(expected);
    }

    [Fact]
    public void FormatProgress_ASmallerDownload_CountsInMegabytes()
    {
        SettingsFormLogic.FormatProgress(120_000_000, 660_000_000).Should().Be("120 of 660 MB");
    }

    [Fact]
    public void DescribeGpuSupport_Downloaded_OffersTheRestart()
    {
        SettingsFormLogic.DescribeGpuSupport(GpuSupportState.Downloaded, 0, 1, null)!.Button.Should().Be("Restart now");
    }

    [Fact]
    public void DescribeGpuSupport_Failed_SaysWhy_AndOffersARetry()
    {
        GpuRowView view = SettingsFormLogic.DescribeGpuSupport(GpuSupportState.Failed, 0, 1, "No connection")!;

        view.Text.Should().EndWith("No connection");
        view.Button.Should().Be("Try again");
    }

    [Fact]
    public void RequiresRestart_StartWithWindowsAndUpdateChecksAreLive_IsFalse()
    {
        SettingsFormLogic.RequiresRestart(Saved, Saved with { StartWithWindows = false, CheckForUpdates = false })
            .Should().BeFalse();
    }

    [Fact]
    public void RequiresRestart_TheUseGlossaryAndUseReplacementsTogglesAreLive_IsFalse()
    {
        SettingsFormLogic.RequiresRestart(Saved, Saved with { GlossaryEnabled = false, ReplacementsEnabled = false })
            .Should().BeFalse();
    }

    [Fact]
    public void RequiresRestart_ClipSavingIsLive_IsFalse()
    {
        SettingsFormLogic.RequiresRestart(Saved, Saved with { SaveClips = true }).Should().BeFalse();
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
            "model" => Saved with { Model = ParakeetModel.Gpu.Id },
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
    [InlineData("")]                  // unset: the model the default resolved to is showing
    [InlineData("large-v3-turbo")]    // retired Whisper id: likewise
    public void RequiresRestart_SavedIdResolvingToTheShownModel_IsFalse(string savedModel)
    {
        AppSettings saved = Saved with { Model = savedModel };

        SettingsFormLogic.RequiresRestart(saved, saved with { Model = SpeechModels.FromId(savedModel).Id })
            .Should().BeFalse();
    }

    [Fact]
    public void DescribeRunningStatus_PrefixesTheBackendWithReady()
    {
        SettingsFormLogic.DescribeRunningStatus("NVIDIA GPU (CUDA)").Should().Be("Ready · NVIDIA GPU (CUDA)");
    }

    [Fact]
    public void DescribeModel_SaysWhereTheModelRunsAndItsSize()
    {
        foreach (ParakeetModel model in new[] { ParakeetModel.Cpu, ParakeetModel.Gpu })
        {
            string description = SettingsFormLogic.DescribeModel(model);

            description.Should().EndWith($" {SettingsFormLogic.FormatDownloadSize(model.SizeBytes)} download.");
        }

        SettingsFormLogic.DescribeModel(ParakeetModel.Cpu).Should().StartWith("Works on any machine.");
        SettingsFormLogic.DescribeModel(ParakeetModel.Gpu).Should().StartWith("Several times faster");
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
