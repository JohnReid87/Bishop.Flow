using System.IO;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using Bishop.Flow.Audio;
using Bishop.Flow.Infrastructure;
using Bishop.Flow.Settings;
using Bishop.Flow.Startup;
using Bishop.Flow.Transcription;
using Bishop.Flow.Tray;

namespace Bishop.Flow.Tests.Transcription;

public sealed class ParakeetTranscriptionServiceTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "bishop-flow-tests", Guid.NewGuid().ToString("N"));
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
    public void VerifyDownload_AcceptsAMatchingFile()
    {
        var file = new ParakeetModelFile("a.onnx", 3, Sha256Hex("abc"));

        FluentActions.Invoking(() => ParakeetTranscriptionService.VerifyDownload(file, 3, Sha256Hex("abc")))
            .Should().NotThrow();
    }

    [Fact]
    public void VerifyDownload_RejectsASizeMismatch()
    {
        var file = new ParakeetModelFile("tokens.txt", 10, null);

        FluentActions.Invoking(() => ParakeetTranscriptionService.VerifyDownload(file, 9, Sha256Hex("x")))
            .Should().Throw<InvalidDataException>().WithMessage("*tokens.txt*");
    }

    [Fact]
    public void VerifyDownload_RejectsAHashMismatch()
    {
        var file = new ParakeetModelFile("a.onnx", 3, Sha256Hex("abc"));

        FluentActions.Invoking(() => ParakeetTranscriptionService.VerifyDownload(file, 3, Sha256Hex("abd")))
            .Should().Throw<InvalidDataException>().WithMessage("*SHA-256*");
    }

    [Fact]
    public async Task DownloadModelAsync_WritesAndVerifiesEveryFile()
    {
        var (model, files) = FakeModel();
        using var http = new HttpClient(new FakeHandler(files));
        using var service = new ParakeetTranscriptionService(new RecordingStatusReporter(), _paths, model, 1, http: http);
        string directory = ParakeetTranscriptionService.ResolveModelDirectory(_paths, model);

        await service.DownloadModelAsync(directory);

        ParakeetTranscriptionService.IsDownloaded(directory, model).Should().BeTrue();
        File.ReadAllText(Path.Combine(directory, "encoder.int8.onnx")).Should().Be("encoder-bytes");
        Directory.GetFiles(directory, "*.download").Should().BeEmpty();
    }

    [Fact]
    public async Task DownloadModelAsync_TamperedFile_ThrowsAndLeavesNothingBehind()
    {
        var (model, files) = FakeModel();
        files["encoder.int8.onnx"] = "encoder-bytez"; // same length, different hash
        using var http = new HttpClient(new FakeHandler(files));
        using var service = new ParakeetTranscriptionService(new RecordingStatusReporter(), _paths, model, 1, http: http);
        string directory = ParakeetTranscriptionService.ResolveModelDirectory(_paths, model);

        await FluentActions.Awaiting(() => service.DownloadModelAsync(directory))
            .Should().ThrowAsync<InvalidDataException>();

        File.Exists(Path.Combine(directory, "encoder.int8.onnx")).Should().BeFalse();
        Directory.GetFiles(directory, "*.download").Should().BeEmpty();
    }

    [Fact]
    public async Task WarmUpAsync_OfflineFirstRun_RaisesDownloadFailedAndFaultsTheBackendTask()
    {
        var (model, _) = FakeModel();
        using var http = new HttpClient(new FakeHandler([])); // every request 404s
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
        status.Reported.Should().StartWith(TrayIconState.Downloading).And.EndWith(TrayIconState.Idle);
    }

    [Fact]
    public void IsDownloaded_WrongSizeFile_IsFalse()
    {
        var (model, files) = FakeModel();
        string directory = ParakeetTranscriptionService.ResolveModelDirectory(_paths, model);
        Directory.CreateDirectory(directory);
        foreach (var (name, content) in files)
        {
            File.WriteAllText(Path.Combine(directory, name), content);
        }

        ParakeetTranscriptionService.IsDownloaded(directory, model).Should().BeTrue();

        File.WriteAllText(Path.Combine(directory, "tokens.txt"), "truncated");
        ParakeetTranscriptionService.IsDownloaded(directory, model).Should().BeFalse();
    }

    [Fact]
    public void RemoveDamagedFiles_IntactModel_RemovesNothing()
    {
        var (model, files) = FakeModel();
        string directory = WriteModelFiles(model, files);

        ParakeetTranscriptionService.RemoveDamagedFiles(directory, model).Should().BeEmpty();

        ParakeetTranscriptionService.IsDownloaded(directory, model).Should().BeTrue();
    }

    [Fact]
    public void RemoveDamagedFiles_SameSizeWrongHash_DeletesOnlyThatFile()
    {
        var (model, files) = FakeModel();
        string directory = WriteModelFiles(model, files);
        // Same length as "encoder-bytes", so the startup size check can't see the damage.
        File.WriteAllText(Path.Combine(directory, "encoder.int8.onnx"), "encoder-bytez");

        ParakeetTranscriptionService.RemoveDamagedFiles(directory, model).Should().Equal("encoder.int8.onnx");

        File.Exists(Path.Combine(directory, "encoder.int8.onnx")).Should().BeFalse();
        File.Exists(Path.Combine(directory, "tokens.txt")).Should().BeTrue();
    }

    [Fact]
    public void RemoveDamagedFiles_WrongSizeUnhashedFile_IsDeleted()
    {
        var (model, files) = FakeModel();
        string directory = WriteModelFiles(model, files);
        File.WriteAllText(Path.Combine(directory, "tokens.txt"), "truncated");

        ParakeetTranscriptionService.RemoveDamagedFiles(directory, model).Should().Equal("tokens.txt");
    }

    [Fact]
    public void RemoveDamagedFiles_MissingFiles_AreSkipped()
    {
        var (model, _) = FakeModel();
        string directory = ParakeetTranscriptionService.ResolveModelDirectory(_paths, model);
        Directory.CreateDirectory(directory);

        ParakeetTranscriptionService.RemoveDamagedFiles(directory, model).Should().BeEmpty();
    }

    private string WriteModelFiles(ParakeetModel model, Dictionary<string, string> files)
    {
        string directory = ParakeetTranscriptionService.ResolveModelDirectory(_paths, model);
        Directory.CreateDirectory(directory);
        foreach (var (name, content) in files)
        {
            File.WriteAllText(Path.Combine(directory, name), content);
        }

        return directory;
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
        Directory.Exists(ParakeetTranscriptionService.ResolveModelDirectory(_paths, ParakeetModel.Cpu))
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

    private static (ParakeetModel Model, Dictionary<string, string> Files) FakeModel()
    {
        var files = new Dictionary<string, string>
        {
            ["encoder.int8.onnx"] = "encoder-bytes",
            ["decoder.int8.onnx"] = "decoder-bytes",
            ["joiner.int8.onnx"] = "joiner-bytes",
            ["tokens.txt"] = "tokens",
        };
        var model = new ParakeetModel(
            "parakeet-test", "Test", UsesGpu: false, "owner/repo", new string('a', 40), "parakeet-test",
            "encoder.int8.onnx", "decoder.int8.onnx", "joiner.int8.onnx",
            [.. files.Select(f => new ParakeetModelFile(
                f.Key, f.Value.Length, f.Key.EndsWith(".onnx", StringComparison.Ordinal) ? Sha256Hex(f.Value) : null))]);
        return (model, files);
    }

    private static string Sha256Hex(string text) =>
        Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(text)));

    /// <summary>Serves each file name's content; anything else is a 404.</summary>
    private sealed class FakeHandler(Dictionary<string, string> files) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            string name = request.RequestUri!.Segments[^1];
            return Task.FromResult(files.TryGetValue(name, out string? content)
                ? new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(content) }
                : new HttpResponseMessage(HttpStatusCode.NotFound));
        }
    }

    private sealed class RecordingStatusReporter : IStatusReporter
    {
        public List<TrayIconState> Reported { get; } = [];

        public void Report(TrayIconState state) => Reported.Add(state);
    }
}
