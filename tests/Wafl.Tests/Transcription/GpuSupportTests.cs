using System.IO;
using Wafl.Transcription;

namespace Wafl.Tests.Transcription;

public sealed class GpuSupportTests : IDisposable
{
    private readonly string _dir = Path.Combine(Directory.CreateTempSubdirectory("wafl-gpu-support-").FullName, "build");
    private bool _active;
    private bool _nvidia = true;
    private Func<string, IProgress<GpuRuntimeProgress>, CancellationToken, Task> _install = (_, _, _) => Task.CompletedTask;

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
                progress.Report(new(bytes, false));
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

    [Fact]
    public async Task Download_MeasuresTheSpeed_AndRaisesChangedEachSecondBetweenPercents()
    {
        var clock = new ManualClock();
        int changesAfterFirstReport = 0;
        GpuSupport? gpu = null;
        _install = (_, progress, _) =>
        {
            progress.Report(new(10_000, false));
            changesAfterFirstReport = _changes;
            clock.Advance(TimeSpan.FromSeconds(2));
            progress.Report(new(10_400, false)); // the same whole percent of 1,000,000 bytes
            return Task.CompletedTask;
        };
        gpu = new GpuSupport(_dir, () => _active, () => _nvidia, (d, p, c) => _install(d, p, c), 1_000_000, clock);
        await gpu.DetectAsync();
        gpu.Changed += (_, _) => _changes++;
        long speed = 0;
        gpu.Changed += (_, _) => speed = gpu.State == GpuSupportState.Downloading ? gpu.BytesPerSecond : speed;

        await gpu.DownloadAsync();

        _changes.Should().Be(changesAfterFirstReport + 2, "a second passed, then the download finished");
        speed.Should().Be(200);
    }

    [Fact]
    public async Task Download_Unpacking_SaysSoAtOnce_AndMeasuresTheSpeedAfresh()
    {
        var clock = new ManualClock();
        GpuSupport? gpu = null;
        var seen = new List<(bool Installing, long Speed)>();
        _install = (_, progress, _) =>
        {
            progress.Report(new(10_000, false));
            clock.Advance(TimeSpan.FromSeconds(2));
            progress.Report(new(10_400, false));
            progress.Report(new(10_400, true)); // the same percent: raised for the change of phase
            clock.Advance(TimeSpan.FromSeconds(30));
            progress.Report(new(10_400, false)); // the next archive starts
            return Task.CompletedTask;
        };
        gpu = new GpuSupport(_dir, () => _active, () => _nvidia, (d, p, c) => _install(d, p, c), 1_000_000, clock);
        await gpu.DetectAsync();
        gpu.Changed += (_, _) =>
        {
            if (gpu.State == GpuSupportState.Downloading)
            {
                seen.Add((gpu.Installing, gpu.BytesPerSecond));
            }
        };

        await gpu.DownloadAsync();

        // Started, the first bytes, a second passed, unpacking began, downloading resumed (no speed yet:
        // the pause doesn't count).
        seen.Should().Equal((false, 0), (false, 0), (false, 200), (true, 0), (false, 0));
        gpu.Installing.Should().BeFalse();
    }

    private int _changes;

    private GpuSupport Create() => new(_dir, () => _active, () => _nvidia, (d, p, c) => _install(d, p, c), downloadBytes: 1000);

    private sealed class ManualClock : TimeProvider
    {
        private long _ticks;

        public override long TimestampFrequency => TimeSpan.TicksPerSecond;

        public override long GetTimestamp() => _ticks;

        public void Advance(TimeSpan by) => _ticks += by.Ticks;
    }

    private async Task<GpuSupport> DetectedAvailable()
    {
        GpuSupport gpu = Create();
        await gpu.DetectAsync();
        gpu.State.Should().Be(GpuSupportState.Available);
        return gpu;
    }
}
