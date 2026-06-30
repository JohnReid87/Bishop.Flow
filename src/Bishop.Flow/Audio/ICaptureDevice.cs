namespace Bishop.Flow.Audio;

/// <summary>
/// The low-level recorder seam <see cref="AudioCaptureService"/> orchestrates: a single capture
/// device that streams PCM chunks while running and signals when it has stopped. Abstracting the
/// concrete <c>NAudio.Wave.WaveInEvent</c> behind this interface lets the start/stop/finalize
/// orchestration be exercised with a fake device and no real microphone.
/// </summary>
internal interface ICaptureDevice : IDisposable
{
    /// <summary>Raised on the device's own thread with a copy of the bytes captured since the last chunk.</summary>
    event Action<byte[]>? DataAvailable;

    /// <summary>
    /// Raised once the device has flushed and stopped, carrying the terminating exception
    /// (<see langword="null"/> on a clean stop).
    /// </summary>
    event Action<Exception?>? RecordingStopped;

    /// <summary>Begins recording; chunks then flow via <see cref="DataAvailable"/>.</summary>
    void Start();

    /// <summary>Requests a stop; the device flushes and then raises <see cref="RecordingStopped"/>.</summary>
    void Stop();
}

/// <summary>
/// Creates <see cref="ICaptureDevice"/> instances and reports the connected input devices. The seam
/// covers device <em>enumeration</em> as well as construction so <see cref="AudioCaptureService.Start"/>'s
/// no-device and name-resolution branches can be driven without touching hardware.
/// </summary>
internal interface ICaptureDeviceFactory
{
    /// <summary>The number of connected input devices; zero means capture is impossible.</summary>
    int DeviceCount { get; }

    /// <summary>Product names of the connected input devices, in capture-index order.</summary>
    IReadOnlyList<string> DeviceNames();

    /// <summary>Creates a recorder for <paramref name="deviceNumber"/> in the capture format.</summary>
    ICaptureDevice Create(int deviceNumber);
}
