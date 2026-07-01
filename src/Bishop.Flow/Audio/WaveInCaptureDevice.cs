using System.Diagnostics.CodeAnalysis;
using NAudio.Wave;

namespace Bishop.Flow.Audio;

/// <summary>
/// The production <see cref="ICaptureDevice"/>: a thin adapter over <see cref="WaveInEvent"/> that
/// re-raises its <c>DataAvailable</c> / <c>RecordingStopped</c> callbacks as the seam's events. Each
/// chunk is copied down to the recorded length so subscribers never see the device's reused buffer
/// or its trailing slack.
/// </summary>
[ExcludeFromCodeCoverage]
internal sealed class WaveInCaptureDevice : ICaptureDevice
{
    private readonly WaveInEvent _waveIn;

    public event Action<byte[]>? DataAvailable;
    public event Action<Exception?>? RecordingStopped;

    public WaveInCaptureDevice(int deviceNumber)
    {
        _waveIn = new WaveInEvent { WaveFormat = AudioCaptureService.CaptureFormat, DeviceNumber = deviceNumber };
        _waveIn.DataAvailable += OnDataAvailable;
        _waveIn.RecordingStopped += OnRecordingStopped;
    }

    public void Start() => _waveIn.StartRecording();

    public void Stop() => _waveIn.StopRecording();

    private void OnDataAvailable(object? sender, WaveInEventArgs e)
    {
        byte[] chunk = new byte[e.BytesRecorded];
        Array.Copy(e.Buffer, chunk, e.BytesRecorded);
        DataAvailable?.Invoke(chunk);
    }

    private void OnRecordingStopped(object? sender, StoppedEventArgs e) => RecordingStopped?.Invoke(e.Exception);

    public void Dispose()
    {
        _waveIn.DataAvailable -= OnDataAvailable;
        _waveIn.RecordingStopped -= OnRecordingStopped;
        _waveIn.Dispose();
    }
}

/// <summary>
/// The production <see cref="ICaptureDeviceFactory"/>: device counts and names come straight from
/// <see cref="WaveInEvent"/> / <see cref="AudioDeviceEnumerator"/>, and <see cref="Create"/> builds a
/// real <see cref="WaveInCaptureDevice"/>.
/// </summary>
[ExcludeFromCodeCoverage]
internal sealed class WaveInCaptureDeviceFactory : ICaptureDeviceFactory
{
    public int DeviceCount => WaveInEvent.DeviceCount;

    public IReadOnlyList<string> DeviceNames() => AudioDeviceEnumerator.DeviceNames();

    public ICaptureDevice Create(int deviceNumber) => new WaveInCaptureDevice(deviceNumber);
}
