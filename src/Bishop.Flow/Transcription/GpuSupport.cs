using System.IO;
using Serilog;

namespace Bishop.Flow.Transcription;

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
    private readonly Func<string, IProgress<long>, CancellationToken, Task> _install;
    private readonly object _lock = new();
    private CancellationTokenSource? _download;
    private int _lastReportedPercent = -1;

    /// <param name="runtimeDirectory">Where the runtime is installed (<see cref="GpuRuntime.DirectoryFor"/>).</param>
    /// <param name="isActive">Whether the runtime is in use this run (<see cref="GpuRuntime.IsAvailable"/>).</param>
    /// <param name="hasNvidiaGpu">Looks for an NVIDIA card; slow, so it's run off the calling thread.</param>
    /// <param name="install">Downloads the runtime into a folder (<see cref="GpuRuntimeDownloader.InstallAsync"/>).</param>
    /// <param name="downloadBytes">The download's total size.</param>
    public GpuSupport(
        string runtimeDirectory,
        Func<bool> isActive,
        Func<bool> hasNvidiaGpu,
        Func<string, IProgress<long>, CancellationToken, Task> install,
        long downloadBytes)
    {
        _runtimeDirectory = runtimeDirectory;
        _isActive = isActive;
        _hasNvidiaGpu = hasNvidiaGpu;
        _install = install;
        DownloadBytes = downloadBytes;
    }

    /// <summary>Raised on any change of state or download progress, on a background thread.</summary>
    public event EventHandler? Changed;

    public GpuSupportState State { get; private set; } = GpuSupportState.Checking;

    /// <summary>Bytes downloaded so far, while <see cref="State"/> is <see cref="GpuSupportState.Downloading"/>.</summary>
    public long BytesDownloaded { get; private set; }

    public long DownloadBytes { get; }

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
            Error = null;
            _lastReportedPercent = -1;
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

    // Raises Changed once per whole percent, not for every buffer.
    private sealed class Progress(GpuSupport owner) : IProgress<long>
    {
        public void Report(long value)
        {
            owner.BytesDownloaded = value;
            int percent = owner.DownloadBytes == 0 ? 100 : (int)(value * 100 / owner.DownloadBytes);
            if (percent != owner._lastReportedPercent)
            {
                owner._lastReportedPercent = percent;
                owner.Raise();
            }
        }
    }
}
