using System.IO;
using Bishop.Flow.Tray;
using NAudio.Wave;
using Serilog;

namespace Bishop.Flow.Audio;

/// <summary>
/// Captures the microphone between a push-to-talk press and release in Whisper's native
/// format (16 kHz, mono, 16-bit PCM), buffers it, and on release builds an in-memory WAV and
/// raises <see cref="CaptureCompleted"/>. Keeping the clip in memory avoids a disk round-trip
/// on the latency-sensitive path. Recording drives the tray icon to
/// <see cref="TrayIconState.Recording"/> and back to <see cref="TrayIconState.Idle"/>.
/// </summary>
/// <remarks>
/// <para>
/// A min-duration gate discards clips shorter than <see cref="MinimumClipDuration"/>: a key
/// tap leaves nothing for the rest of the pipeline, so it is logged and dropped rather than
/// transcribed. Duration is preferred over a silence/amplitude gate because it is
/// deterministic and needs no second, easily-mis-set threshold.
/// </para>
/// <para>
/// <see cref="Start"/> and <see cref="Stop"/> are invoked on the dictation pipeline's dedicated
/// background worker, never the keyboard-hook UI thread, so the device enumeration and recorder
/// init can't stall the hook. <see cref="WaveInEvent"/> is therefore created off the UI thread and
/// raises its <c>DataAvailable</c> / <c>RecordingStopped</c> callbacks on its own thread; the tray
/// transitions consequently run off the UI thread and the tray subscribers marshal them back
/// themselves, while the completion event is consumed asynchronously by the pipeline.
/// </para>
/// </remarks>
public sealed class AudioCaptureService : IAudioCaptureService, IDisposable
{
    /// <summary>Whisper's native capture format: 16 kHz, 16-bit, mono PCM.</summary>
    internal static readonly WaveFormat CaptureFormat = new(16000, 16, 1);

    /// <summary>Default minimum clip duration; captures shorter than this are treated as taps.</summary>
    internal static readonly TimeSpan MinimumClipDuration = TimeSpan.FromMilliseconds(300);

    private readonly IStatusReporter _status;
    private readonly ICaptureDeviceFactory _deviceFactory;
    private readonly TimeSpan _minimumClipDuration;
    private readonly Func<string>? _audioDeviceProvider;

    private ICaptureDevice? _device;
    private MemoryStream? _buffer;
    private bool _disposed;

    /// <summary>Raised on release with an in-memory WAV (capture-format header) ready to transcribe.</summary>
    public event EventHandler<byte[]>? CaptureCompleted;

    /// <summary>Raised when no microphone is available — a blocking failure for capture.</summary>
    public event EventHandler? MicrophoneUnavailable;

    /// <summary>
    /// Creates the capture service. <paramref name="minimumClipDuration"/> overrides the
    /// tap-discard gate (<see cref="MinimumClipDuration"/> when not supplied).
    /// <paramref name="audioDeviceProvider"/> supplies the saved device name to capture from, read
    /// fresh on each <see cref="Start"/> so settings changes apply on the next recording without a
    /// restart; when null or empty/unresolved, capture uses device 0 (the prior behaviour).
    /// </summary>
    public AudioCaptureService(
        IStatusReporter status,
        TimeSpan? minimumClipDuration = null,
        Func<string>? audioDeviceProvider = null)
        : this(status, new WaveInCaptureDeviceFactory(), minimumClipDuration, audioDeviceProvider)
    {
    }

    /// <summary>
    /// Test seam: as the public constructor, but with the capture device behind
    /// <paramref name="deviceFactory"/> so the start/stop/finalize orchestration runs against a fake
    /// device with no real microphone.
    /// </summary>
    internal AudioCaptureService(
        IStatusReporter status,
        ICaptureDeviceFactory deviceFactory,
        TimeSpan? minimumClipDuration = null,
        Func<string>? audioDeviceProvider = null)
    {
        _status = status;
        _deviceFactory = deviceFactory;
        _minimumClipDuration = minimumClipDuration ?? MinimumClipDuration;
        _audioDeviceProvider = audioDeviceProvider;
    }

    /// <summary>
    /// Begins capturing. A no-op if already recording. With no input device, logs the
    /// blocking failure and raises <see cref="MicrophoneUnavailable"/> without recording.
    /// </summary>
    public void Start()
    {
        if (_disposed || _device is not null)
        {
            return;
        }

        if (_deviceFactory.DeviceCount == 0)
        {
            Log.Error("No microphone available; cannot capture audio");
            MicrophoneUnavailable?.Invoke(this, EventArgs.Empty);
            return;
        }

        // Resolve the saved device name → index fresh per capture: indices shift on plug/unplug, and
        // re-reading here means a settings change (or a reconnected mic) takes effect on the next press.
        int deviceNumber = AudioDeviceEnumerator.ResolveDeviceNumber(
            _audioDeviceProvider?.Invoke() ?? string.Empty, _deviceFactory.DeviceNames());

        _buffer = new MemoryStream();
        _device = _deviceFactory.Create(deviceNumber);
        _device.DataAvailable += OnDataAvailable;
        _device.RecordingStopped += OnRecordingStopped;

        try
        {
            _device.Start();
        }
        catch (Exception ex)
        {
            Log.Error(ex, "Failed to start microphone capture");
            TeardownRecorder();
            MicrophoneUnavailable?.Invoke(this, EventArgs.Empty);
            return;
        }

        _status.Report(TrayIconState.Recording);
        Log.Information("Recording started");
    }

    /// <summary>
    /// Stops capturing. The buffered audio is finalized in <see cref="OnRecordingStopped"/>
    /// once the device flushes. A no-op if not currently recording.
    /// </summary>
    public void Stop() => _device?.Stop();

    private void OnDataAvailable(byte[] chunk) => _buffer?.Write(chunk, 0, chunk.Length);

    private void OnRecordingStopped(Exception? error)
    {
        byte[] pcm = _buffer?.ToArray() ?? [];
        TeardownRecorder();
        _status.Report(TrayIconState.Idle);

        if (error is not null)
        {
            Log.Error(error, "Recording stopped with an error");
            return;
        }

        TimeSpan duration = DurationOf(pcm.LongLength);
        if (duration < _minimumClipDuration)
        {
            Log.Information("Clip too short ({Milliseconds:F0} ms); skipping", duration.TotalMilliseconds);
            return;
        }

        byte[] wav = BuildWav(pcm);
        Log.Information("Captured {Milliseconds:F0} ms ({Bytes} bytes WAV)", duration.TotalMilliseconds, wav.Length);
        CaptureCompleted?.Invoke(this, wav);
    }

    /// <summary>The real-time duration of <paramref name="byteCount"/> bytes at the capture format.</summary>
    internal static TimeSpan DurationOf(long byteCount) =>
        TimeSpan.FromSeconds(byteCount / (double)CaptureFormat.AverageBytesPerSecond);

    /// <summary>
    /// Wraps raw PCM in an in-memory WAV (capture-format header) for the transcriber, avoiding
    /// a disk write-then-reopen on the latency path.
    /// </summary>
    internal static byte[] BuildWav(byte[] pcm)
    {
        using var memory = new MemoryStream();

        // WaveFileWriter back-fills the RIFF chunk sizes on dispose, so close it before reading
        // the buffer. MemoryStream.ToArray works after close, so the bytes survive the dispose.
        using (var writer = new WaveFileWriter(memory, CaptureFormat))
        {
            writer.Write(pcm, 0, pcm.Length);
        }

        return memory.ToArray();
    }

    private void TeardownRecorder()
    {
        if (_device is not null)
        {
            _device.DataAvailable -= OnDataAvailable;
            _device.RecordingStopped -= OnRecordingStopped;
            _device.Dispose();
            _device = null;
        }

        _buffer?.Dispose();
        _buffer = null;
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        TeardownRecorder();
    }
}
