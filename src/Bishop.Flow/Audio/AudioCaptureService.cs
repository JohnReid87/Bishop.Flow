using System.IO;
using Bishop.Flow.Infrastructure;
using Bishop.Flow.Tray;
using NAudio.Wave;
using Serilog;

namespace Bishop.Flow.Audio;

/// <summary>
/// Captures the microphone between a push-to-talk press and release in Whisper's native
/// format (16 kHz, mono, 16-bit PCM), buffers it, and on release writes a playable WAV and
/// raises <see cref="CaptureCompleted"/>. Recording drives the tray icon to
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
/// Constructed on the WPF UI thread so <see cref="WaveInEvent"/> marshals its
/// <c>DataAvailable</c> / <c>RecordingStopped</c> callbacks back onto that thread's
/// synchronization context; the tray transitions and the completion event therefore run on
/// the UI thread without extra dispatching.
/// </para>
/// </remarks>
public sealed class AudioCaptureService : IDisposable
{
    /// <summary>Whisper's native capture format: 16 kHz, 16-bit, mono PCM.</summary>
    internal static readonly WaveFormat CaptureFormat = new(16000, 16, 1);

    /// <summary>Captures shorter than this are treated as accidental taps and discarded.</summary>
    internal static readonly TimeSpan MinimumClipDuration = TimeSpan.FromMilliseconds(300);

    private readonly TrayIconStateMachine _trayState;
    private readonly AppPaths _paths;

    private WaveInEvent? _waveIn;
    private MemoryStream? _buffer;
    private bool _disposed;

    /// <summary>Raised on release with the path to a freshly written WAV ready to transcribe.</summary>
    public event EventHandler<string>? CaptureCompleted;

    /// <summary>Raised when no microphone is available — a blocking failure for capture.</summary>
    public event EventHandler? MicrophoneUnavailable;

    public AudioCaptureService(TrayIconStateMachine trayState, AppPaths paths)
    {
        _trayState = trayState;
        _paths = paths;
    }

    /// <summary>
    /// Begins capturing. A no-op if already recording. With no input device, logs the
    /// blocking failure and raises <see cref="MicrophoneUnavailable"/> without recording.
    /// </summary>
    public void Start()
    {
        if (_disposed || _waveIn is not null)
        {
            return;
        }

        if (WaveInEvent.DeviceCount == 0)
        {
            Log.Error("No microphone available; cannot capture audio");
            MicrophoneUnavailable?.Invoke(this, EventArgs.Empty);
            return;
        }

        _buffer = new MemoryStream();
        _waveIn = new WaveInEvent { WaveFormat = CaptureFormat };
        _waveIn.DataAvailable += OnDataAvailable;
        _waveIn.RecordingStopped += OnRecordingStopped;

        try
        {
            _waveIn.StartRecording();
        }
        catch (Exception ex)
        {
            Log.Error(ex, "Failed to start microphone capture");
            TeardownRecorder();
            MicrophoneUnavailable?.Invoke(this, EventArgs.Empty);
            return;
        }

        _trayState.TransitionTo(TrayIconState.Recording);
        Log.Information("Recording started");
    }

    /// <summary>
    /// Stops capturing. The buffered audio is finalized in <see cref="OnRecordingStopped"/>
    /// once the device flushes. A no-op if not currently recording.
    /// </summary>
    public void Stop() => _waveIn?.StopRecording();

    private void OnDataAvailable(object? sender, WaveInEventArgs e) =>
        _buffer?.Write(e.Buffer, 0, e.BytesRecorded);

    private void OnRecordingStopped(object? sender, StoppedEventArgs e)
    {
        byte[] pcm = _buffer?.ToArray() ?? [];
        TeardownRecorder();
        _trayState.TransitionTo(TrayIconState.Idle);

        if (e.Exception is not null)
        {
            Log.Error(e.Exception, "Recording stopped with an error");
            return;
        }

        TimeSpan duration = DurationOf(pcm.LongLength);
        if (duration < MinimumClipDuration)
        {
            Log.Information("Clip too short ({Milliseconds:F0} ms); skipping", duration.TotalMilliseconds);
            return;
        }

        string path = Path.Combine(_paths.CaptureDirectory, $"capture-{DateTime.Now:yyyyMMdd-HHmmss-fff}.wav");
        WriteWav(path, pcm);
        Log.Information("Captured {Milliseconds:F0} ms to {Path}", duration.TotalMilliseconds, path);
        CaptureCompleted?.Invoke(this, path);
    }

    /// <summary>The real-time duration of <paramref name="byteCount"/> bytes at the capture format.</summary>
    internal static TimeSpan DurationOf(long byteCount) =>
        TimeSpan.FromSeconds(byteCount / (double)CaptureFormat.AverageBytesPerSecond);

    /// <summary>Writes raw PCM bytes to a WAV file with the capture format's header.</summary>
    internal static void WriteWav(string path, byte[] pcm)
    {
        using var writer = new WaveFileWriter(path, CaptureFormat);
        writer.Write(pcm, 0, pcm.Length);
    }

    private void TeardownRecorder()
    {
        if (_waveIn is not null)
        {
            _waveIn.DataAvailable -= OnDataAvailable;
            _waveIn.RecordingStopped -= OnRecordingStopped;
            _waveIn.Dispose();
            _waveIn = null;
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
