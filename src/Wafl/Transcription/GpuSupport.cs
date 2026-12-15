using System.IO;
using Serilog;

namespace Wafl.Transcription;

/// <summary>Where this PC stands on GPU acceleration, as the settings window shows it.</summary>
internal enum GpuSupportState
{
    /// <summary>Not yet known: looking for an NVIDIA card.</summary>
    Checking,

    /// <summary>No NVIDIA card (or no working driver), so there's nothing to offer.</summary>
    NoNvidiaGpu,

    /// <summary>The GPU runtime is in use this run.</summary>
    Active,

    /// <summary>An NVIDIA card is present and the runtime can be downloaded.</summary>
    Available,

    /// <summary>The runtime is downloading.</summary>
    Downloading,

    /// <summary>The runtime is installed but only takes effect after a restart.</summary>
    Downloaded,

    /// <summary>The last download failed; it can be tried again.</summary>
    Failed,
}

/// <summary>
/// Offers the GPU runtime on a PC with an NVIDIA card, downloads it on request, and reports progress.
/// Lives for the app's lifetime, so a download carries on if the settings window is closed.
/// </summary>
internal sealed class GpuSupport
{
    private readonly string _runtimeDirectory;
    private readonly Func<bool> _isActive;
    private readonly Func<bool> _hasNvidiaGpu;
    private readonly Func<string, IProgress<GpuRuntimeProgress>, CancellationToken, Task> _install;
    private readonly TimeProvider _clock;
    private readonly object _lock = new();
    private readonly Queue<(long Timestamp, long Bytes)> _samples = new();
    private CancellationTokenSource? _download;
    private int _lastReportedPercent = -1;
    private long _lastRaisedAt;

    /// <summary>The speed is averaged over this long, so it doesn't jump with every buffer.</summary>
    private static readonly TimeSpan SpeedWindow = TimeSpan.FromSeconds(5);

    /// <summary>While downloading, Changed is raised at least this often, so the speed stays current.</summary>
    private static readonly TimeSpan RaiseInterval = TimeSpan.FromSeconds(1);

    /// <param name="runtimeDirectory">Where the runtime is installed (<see cref="GpuRuntime.DirectoryFor"/>).</param>
    /// <param name="isActive">Whether the runtime is in use this run (<see cref="GpuRuntime.IsAvailable"/>).</param>
    /// <param name="hasNvidiaGpu">Looks for an NVIDIA card; slow, so it's run off the calling thread.</param>
    /// <param name="install">Downloads the runtime into a folder (<see cref="GpuRuntimeDownloader.InstallAsync"/>).</param>
    /// <param name="downloadBytes">The download's total size.</param>
    /// <param name="clock">Times the download speed; the system clock unless a test supplies one.</param>
    public GpuSupport(
        string runtimeDirectory,
        Func<bool> isActive,
        Func<bool> hasNvidiaGpu,
        Func<string, IProgress<GpuRuntimeProgress>, CancellationToken, Task> install,
        long downloadBytes,
        TimeProvider? clock = null)
    {
        _runtimeDirectory = runtimeDirectory;
        _isActive = isActive;
        _hasNvidiaGpu = hasNvidiaGpu;
        _install = install;
        DownloadBytes = downloadBytes;
        _clock = clock ?? TimeProvider.System;
    }

    /// <summary>Raised on any change of state or download progress, on a background thread.</summary>
    public event EventHandler? Changed;

    public GpuSupportState State { get; private set; } = GpuSupportState.Checking;

    /// <summary>Bytes downloaded so far, while <see cref="State"/> is <see cref="GpuSupportState.Downloading"/>.</summary>
    public long BytesDownloaded { get; private set; }

    public long DownloadBytes { get; }

    /// <summary>
    /// The download's recent speed, while <see cref="State"/> is <see cref="GpuSupportState.Downloading"/>;
    /// 0 until there's a second's worth to measure.
    /// </summary>
    public long BytesPerSecond { get; private set; }

    /// <summary>
    /// Whether a downloaded archive is being unpacked, while <see cref="State"/> is
    /// <see cref="GpuSupportState.Downloading"/>: no bytes move then, so the speed isn't shown.
    /// </summary>
    public bool Installing { get; private set; }

    /// <summary>Why the last download failed, while <see cref="State"/> is <see cref="GpuSupportState.Failed"/>.</summary>
    public string? Error { get; private set; }

    /// <summary>Works out the starting state. Call once, at startup.</summary>
    public async Task DetectAsync()
    {
        GpuSupportState state;
        if (_isActive())
        {
            state = GpuSupportState.Active;
        }
        else if (GpuRuntime.IsInstalledIn(_runtimeDirectory))
        {
            // Installed but not loaded: downloaded in an earlier run that hasn't restarted since, or a
            // runtime that failed to load (logged by GpuRuntime.Activate).
            state = GpuSupportState.Downloaded;
        }
        else
        {
            state = await Task.Run(_hasNvidiaGpu) ? GpuSupportState.Available : GpuSupportState.NoNvidiaGpu;
        }

        lock (_lock)
        {
            if (State == GpuSupportState.Checking)
            {
                State = state;
            }
        }

        Raise();
    }

    /// <summary>Downloads and installs the runtime. Does nothing unless it's available or failed before.</summary>
    public async Task DownloadAsync()
    {
        CancellationTokenSource cancel;
        lock (_lock)
        {
            if (State is not (GpuSupportState.Available or GpuSupportState.Failed))
            {
                return;
            }

            State = GpuSupportState.Downloading;
            BytesDownloaded = 0;
            BytesPerSecond = 0;
            Installing = false;
            Error = null;
            _lastReportedPercent = -1;
            _samples.Clear();
            _lastRaisedAt = _clock.GetTimestamp();
            cancel = _download = new CancellationTokenSource();
        }

        Raise();
        Log.Information("Downloading the GPU runtime ({Bytes} bytes)", DownloadBytes);
        GpuSupportState outcome;
        try
        {
            await Task.Run(() => _install(_runtimeDirectory, new Progress(this), cancel.Token));
            outcome = GpuSupportState.Downloaded;
        }
        catch (OperationCanceledException)
        {
            Log.Information("GPU runtime download cancelled");
            outcome = GpuSupportState.Available;
        }
        catch (Exception ex)
        {
            Log.Error(ex, "GPU runtime download failed");
            Error = ex is System.Net.Http.HttpRequestException or IOException
                ? ex.Message
                : "The download didn't match what was expected.";
            outcome = GpuSupportState.Failed;
        }
        finally
        {
            cancel.Dispose();
        }

        lock (_lock)
        {
            _download = null;
            State = outcome;
        }

        Raise();
    }

    /// <summary>Stops a download in progress.</summary>
    public void Cancel()
    {
        lock (_lock)
        {
            _download?.Cancel();
        }
    }

    private void Raise() => Changed?.Invoke(this, EventArgs.Empty);

    private void UpdateSpeed(long now, long bytes)
    {
        _samples.Enqueue((now, bytes));
        while (_samples.Count > 1 && _clock.GetElapsedTime(_samples.Peek().Timestamp, now) > SpeedWindow)
        {
            _samples.Dequeue();
        }

        (long since, long bytesThen) = _samples.Peek();
        TimeSpan elapsed = _clock.GetElapsedTime(since, now);
        if (elapsed >= TimeSpan.FromSeconds(1))
        {
            BytesPerSecond = (long)((bytes - bytesThen) / elapsed.TotalSeconds);
        }
    }

    // Raises Changed once per whole percent, at least once a second, and whenever unpacking starts or
    // stops, not for every buffer.
    private sealed class Progress(GpuSupport owner) : IProgress<GpuRuntimeProgress>
    {
        public void Report(GpuRuntimeProgress value)
        {
            long now = owner._clock.GetTimestamp();
            owner.BytesDownloaded = value.Bytes;
            bool phaseChanged = value.Installing != owner.Installing;
            if (phaseChanged)
            {
                // Measure afresh either side of an unpack, so the pause doesn't drag the speed down.
                owner.Installing = value.Installing;
                owner._samples.Clear();
                owner.BytesPerSecond = 0;
            }

            if (!value.Installing)
            {
                owner.UpdateSpeed(now, value.Bytes);
            }

            int percent = owner.DownloadBytes == 0 ? 100 : (int)(value.Bytes * 100 / owner.DownloadBytes);
            if (phaseChanged ||
                percent != owner._lastReportedPercent ||
                owner._clock.GetElapsedTime(owner._lastRaisedAt, now) >= RaiseInterval)
            {
                owner._lastReportedPercent = percent;
                owner._lastRaisedAt = now;
                owner.Raise();
            }
        }
    }
}
