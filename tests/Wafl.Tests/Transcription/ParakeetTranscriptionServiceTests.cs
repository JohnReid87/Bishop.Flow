using System.IO;
using System.Net;
using System.Net.Http;
using Wafl.Audio;
using Wafl.Infrastructure;
using Wafl.Settings;
using Wafl.Startup;
using Wafl.Transcription;
using Wafl.Status;

namespace Wafl.Tests.Transcription;

public sealed class ParakeetTranscriptionServiceTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "wafl-tests", Guid.NewGuid().ToString("N"));
    private readonly AppPaths _paths;

    public ParakeetTranscriptionServiceTests()
    {
        _paths = new AppPaths(_root, _root);
        _paths.EnsureDirectoriesExist();
    }

    public void Dispose()
    {
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, recursive: true);
        }
    }

    [Fact]
    public async Task TranscribeAsync_BeforeWarmUp_ReturnsNull()
    {
        using var service = new ParakeetTranscriptionService(new RecordingStatusReporter(), _paths, ParakeetModel.Cpu, 1);

        service.IsReady.Should().BeFalse();
        (await service.TranscribeAsync(CaptureClip.BuildWav(new byte[3200]))).Should().BeNull();
    }

    [Fact]
    public void ReadSamples_DecodesTheCaptureWavToNormalisedFloats()
    {
        // Three 16-bit samples: +16384 (0.5), -16384 (-0.5), 0.
        byte[] pcm = [0x00, 0x40, 0x00, 0xC0, 0x00, 0x00];

        float[] samples = ParakeetTranscriptionService.ReadSamples(CaptureClip.BuildWav(pcm));

        samples.Should().Equal([0.5f, -0.5f, 0f], (a, b) => Math.Abs(a - b) < 1e-4);
    }

    [Fact]
    public async Task WarmUpAsync_OfflineFirstRun_RaisesDownloadFailedAndFaultsTheBackendTask()
    {
        var (model, _) = FakeParakeetModel.Create();
        using var http = new HttpClient(new FakeParakeetModel.Handler([])); // every request 404s
        var status = new RecordingStatusReporter();
        using var service = new ParakeetTranscriptionService(status, _paths, model, 1, http: http);
        bool started = false, failed = false;
        service.DownloadStarted += (_, _) => started = true;
        service.ModelDownloadFailed += (_, _) => failed = true;

        await service.WarmUpAsync();

        started.Should().BeTrue();
        failed.Should().BeTrue();
        service.IsReady.Should().BeFalse();
        service.BackendDescription.IsFaulted.Should().BeTrue();
        status.Reported.Should().StartWith(AppStatus.Downloading).And.EndWith(AppStatus.Idle);
    }

    [Fact]
    public async Task SetGlossaryAsync_CalledRepeatedly_NeverDeadlocks()
    {
        // Each change takes the reload lock; one that failed to release it would hang the next
        // tray toggle forever.
        using var service = new ParakeetTranscriptionService(new RecordingStatusReporter(), _paths, ParakeetModel.Cpu, 1);

        for (int i = 0; i < 3; i++)
        {
            (await service.SetGlossaryAsync(i % 2 == 0 ? ["MediatR"] : []).WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken))
                .Should().BeTrue();
        }
    }

    [Fact]
    public async Task SetGlossaryAsync_BeforeWarmUp_OnlyRecordsTheTerms()
    {
        using var service = new ParakeetTranscriptionService(new RecordingStatusReporter(), _paths, ParakeetModel.Cpu, 1);

        (await service.SetGlossaryAsync(["MediatR"])).Should().BeTrue();

        // Nothing is built or written until warm-up runs.
        Directory.Exists(ParakeetModelDownloader.DirectoryFor(_paths, ParakeetModel.Cpu))
            .Should().BeFalse();
    }

    [Theory]
    [InlineData("parakeet-unified")]
    [InlineData("large-v3-turbo")] // dropped Whisper model → the default
    [InlineData("")]
    public void CreateTranscription_AlwaysBuildsParakeet(string modelId)
    {
        var settings = new AppSettings { Model = modelId };

        using ILocalTranscriptionService service = AppBootstrapper.CreateTranscription(
            new RecordingStatusReporter(), _paths, settings, ["MediatR"], 1);

        service.Should().BeOfType<ParakeetTranscriptionService>();
    }

    [Fact]
    public void BuildConfig_CpuModel_LoadsTheInt8FilesOnTheCpu()
    {
        var config = ParakeetTranscriptionService.BuildConfig(_root, ParakeetModel.Cpu, 6);

        config.ModelConfig.Provider.Should().Be("cpu");
        config.ModelConfig.NumThreads.Should().Be(6);
        config.ModelConfig.Transducer.Encoder.Should().Be(Path.Combine(_root, "encoder.int8.onnx"));
        config.ModelConfig.Tokens.Should().Be(Path.Combine(_root, "tokens.txt"));
    }

    [Fact]
    public void BuildConfig_GpuModel_LoadsTheFullPrecisionFilesOnCudaWithItsOptionsFile()
    {
        var config = ParakeetTranscriptionService.BuildConfig(_root, ParakeetModel.Gpu, 6);

        // sherpa-onnx splits "provider:path" at the first colon, so a drive letter in the path is fine.
        config.ModelConfig.Provider.Should().Be(
            "cuda:" + Path.Combine(_root, ParakeetTranscriptionService.CudaOptionsFileName));
        config.ModelConfig.Transducer.Encoder.Should().Be(Path.Combine(_root, "encoder.onnx"));
        config.ModelConfig.Transducer.Decoder.Should().Be(Path.Combine(_root, "decoder.onnx"));
        config.ModelConfig.Transducer.Joiner.Should().Be(Path.Combine(_root, "joiner.onnx"));
    }

    [Fact]
    public void CudaOptions_PadsOneDimensionalConvolutions_AndGrowsTheArenaOnlyAsNeeded()
    {
        // Without the first every clip costs ~1.4 s on the GPU, whatever its length.
        ParakeetTranscriptionService.CudaOptions.Should().Contain("cudnn_conv1d_pad_to_nc1d=1\n")
            .And.Contain("arena_extend_strategy=kSameAsRequested\n");
    }

    [Theory]
    [InlineData(4, 8, 4)]    // an explicit positive override wins over any detected value
    [InlineData(1, 8, 1)]    // a minimal override is honoured verbatim
    [InlineData(0, 8, 8)]    // auto: the detected performance-core count
    public void ResolveInferenceThreads_OverrideOrDetectedCores(int configured, int? detected, int expected)
    {
        ParakeetTranscriptionService.ResolveInferenceThreads(configured, detected).Should().Be(expected);
    }

    [Theory]
    [InlineData(null)]  // detection failed
    [InlineData(0)]     // detection returned a nonsensical value
    [InlineData(-1)]
    public void ResolveInferenceThreads_AutoWithoutUsableDetection_FallsBackToProcessorCount(int? detected)
    {
        ParakeetTranscriptionService.ResolveInferenceThreads(0, detected)
            .Should().Be(Math.Max(1, Environment.ProcessorCount));
    }

    private sealed class RecordingStatusReporter : IStatusReporter
    {
        public List<AppStatus> Reported { get; } = [];

        public void Report(AppStatus state) => Reported.Add(state);
    }
}
