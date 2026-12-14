using System.IO;
using Bishop.Flow.Transcription;

namespace Bishop.Flow.Tests.Transcription;

public sealed class GpuSupportTests : IDisposable
{
    private readonly string _dir = Path.Combine(Directory.CreateTempSubdirectory("bishop-flow-gpu-support-").FullName, "build");
    private bool _active;
    private bool _nvidia = true;
    private Func<string, IProgress<long>, CancellationToken, Task> _install = (_, _, _) => Task.CompletedTask;

    public void Dispose() => Directory.Delete(Path.GetDirectoryName(_dir)!, recursive: true);

    [Fact]
    public async Task Detect_RuntimeInUse_IsActive()
    {
        _active = true;
        GpuSupport gpu = Create();

        await gpu.DetectAsync();

        gpu.State.Should().Be(GpuSupportState.Active);
    }

    [Fact]
    public async Task Detect_InstalledButNotLoaded_IsDownloaded()
    {
        Directory.CreateDirectory(_dir);
        foreach (string file in GpuRuntime.RequiredFiles)
        {
            File.WriteAllText(Path.Combine(_dir, file), "");
        }

        GpuSupport gpu = Create();

        await gpu.DetectAsync();

        gpu.State.Should().Be(GpuSupportState.Downloaded);
    }

    [Theory]
    [InlineData(true, "Available")]
    [InlineData(false, "NoNvidiaGpu")]
    public async Task Detect_NotInstalled_OffersItOnlyWithAnNvidiaCard(bool nvidia, string expected)
    {
        _nvidia = nvidia;
        GpuSupport gpu = Create();

        await gpu.DetectAsync();

        gpu.State.Should().Be(Enum.Parse<GpuSupportState>(expected));
    }

    [Fact]
    public async Task Download_Succeeds_IsDownloaded_IntoTheRuntimeFolder()
    {
        string? installedTo = null;
        _install = (dir, _, _) =>
        {
            installedTo = dir;
            return Task.CompletedTask;
        };
        GpuSupport gpu = await DetectedAvailable();

        await gpu.DownloadAsync();

        gpu.State.Should().Be(GpuSupportState.Downloaded);
        installedTo.Should().Be(_dir);
    }

    [Fact]
    public async Task Download_Fails_IsFailed_WithTheReason_AndCanBeRetried()
    {
        _install = (_, _, _) => throw new System.Net.Http.HttpRequestException("No connection");
        GpuSupport gpu = await DetectedAvailable();

        await gpu.DownloadAsync();

        gpu.State.Should().Be(GpuSupportState.Failed);
        gpu.Error.Should().Be("No connection");

        _install = (_, _, _) => Task.CompletedTask;
        await gpu.DownloadAsync();
        gpu.State.Should().Be(GpuSupportState.Downloaded);
        gpu.Error.Should().BeNull();
    }

    [Fact]
    public async Task Download_ABadArchive_ExplainsItWithoutTheDetail()
    {
        _install = (_, _, _) => throw new InvalidDataException("x.zip: SHA-256 mismatch (got 00)");
        GpuSupport gpu = await DetectedAvailable();

        await gpu.DownloadAsync();

        gpu.Error.Should().Be("The download didn't match what was expected.");
    }

    [Fact]
    public async Task Cancel_DuringADownload_OffersItAgain()
    {
        var started = new TaskCompletionSource();
        _install = async (_, _, token) =>
        {
            started.SetResult();
            // Waits until cancelled, like a download in progress.
            var cancelled = new TaskCompletionSource();
            await using (token.Register(() => cancelled.SetResult()))
            {
                await cancelled.Task;
            }

            token.ThrowIfCancellationRequested();
        };
        GpuSupport gpu = await DetectedAvailable();

        Task download = gpu.DownloadAsync();
        await started.Task;
        gpu.State.Should().Be(GpuSupportState.Downloading);
        gpu.Cancel();
        await download;

        gpu.State.Should().Be(GpuSupportState.Available);
    }

    [Fact]
    public async Task Download_WhenNotOffered_DoesNothing()
    {
        _nvidia = false;
        bool installed = false;
        _install = (_, _, _) =>
        {
            installed = true;
            return Task.CompletedTask;
        };
        GpuSupport gpu = Create();
        await gpu.DetectAsync();

        await gpu.DownloadAsync();

        installed.Should().BeFalse();
        gpu.State.Should().Be(GpuSupportState.NoNvidiaGpu);
    }

    [Fact]
    public async Task Download_RaisesChangedOncePerPercent_AndTracksBytes()
    {
        _install = (_, progress, _) =>
        {
            for (long bytes = 1; bytes <= 1000; bytes++)
            {
                progress.Report(bytes);
            }

            return Task.CompletedTask;
        };
        GpuSupport gpu = await DetectedAvailable();
        int changes = 0;
        gpu.Changed += (_, _) => changes++;

        await gpu.DownloadAsync();

        gpu.BytesDownloaded.Should().Be(1000);
        // Downloading, then 0%…100%, then Downloaded.
        changes.Should().Be(103);
    }

    private GpuSupport Create() => new(_dir, () => _active, () => _nvidia, (d, p, c) => _install(d, p, c), downloadBytes: 1000);

    private async Task<GpuSupport> DetectedAvailable()
    {
        GpuSupport gpu = Create();
        await gpu.DetectAsync();
        gpu.State.Should().Be(GpuSupportState.Available);
        return gpu;
    }
}
