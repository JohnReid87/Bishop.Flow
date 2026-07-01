using System.IO;
using Bishop.Flow.Audio;
using Bishop.Flow.Tray;
using NAudio.Wave;

namespace Bishop.Flow.Tests.Audio;

public class AudioCaptureServiceTests
{
    [Fact]
    public void CaptureFormat_IsWhisperNative_16kMono16Bit()
    {
        Assert.Equal(16000, AudioCaptureService.CaptureFormat.SampleRate);
        Assert.Equal(1, AudioCaptureService.CaptureFormat.Channels);
        Assert.Equal(16, AudioCaptureService.CaptureFormat.BitsPerSample);
    }

    [Fact]
    public void MinimumClipDuration_Is300Milliseconds()
    {
        Assert.Equal(300, AudioCaptureService.MinimumClipDuration.TotalMilliseconds);
    }

    [Fact]
    public void Start_NoDevices_RaisesMicrophoneUnavailableWithoutRecording()
    {
        var status = new RecordingStatusReporter();
        var factory = new FakeCaptureDeviceFactory(new FakeCaptureDevice(), deviceCount: 0);
        using var service = new AudioCaptureService(status, factory);
        bool unavailable = false;
        service.MicrophoneUnavailable += (_, _) => unavailable = true;

        service.Start();

        Assert.True(unavailable);
        Assert.Equal(0, factory.CreateCount);
        Assert.DoesNotContain(TrayIconState.Recording, status.Reported);
    }

    [Fact]
    public void Start_ResolvesSavedDeviceName_AndReportsRecording()
    {
        var status = new RecordingStatusReporter();
        var device = new FakeCaptureDevice();
        var factory = new FakeCaptureDeviceFactory(device, deviceNames: ["Mic A", "Mic B"]);
        using var service = new AudioCaptureService(status, factory, audioDeviceProvider: () => "Mic B");

        service.Start();

        Assert.Equal(1, factory.RequestedDeviceNumber); // "Mic B" is index 1
        Assert.True(device.Started);
        Assert.Equal(TrayIconState.Recording, Assert.Single(status.Reported));
    }

    [Fact]
    public void Start_NullDeviceProvider_ResolvesToDeviceZero()
    {
        var device = new FakeCaptureDevice();
        var factory = new FakeCaptureDeviceFactory(device, deviceNames: ["Mic A", "Mic B"]);
        using var service = new AudioCaptureService(new RecordingStatusReporter(), factory);

        service.Start();

        Assert.Equal(0, factory.RequestedDeviceNumber);
    }

    [Fact]
    public void Start_WhenAlreadyRecording_IsNoOp()
    {
        var factory = new FakeCaptureDeviceFactory(new FakeCaptureDevice());
        using var service = new AudioCaptureService(new RecordingStatusReporter(), factory);

        service.Start();
        service.Start();

        Assert.Equal(1, factory.CreateCount);
    }

    [Fact]
    public void Start_AfterDispose_IsNoOp()
    {
        var factory = new FakeCaptureDeviceFactory(new FakeCaptureDevice());
        var service = new AudioCaptureService(new RecordingStatusReporter(), factory);
        bool unavailable = false;
        service.MicrophoneUnavailable += (_, _) => unavailable = true;

        service.Dispose();
        service.Start();

        Assert.Equal(0, factory.CreateCount);
        Assert.False(unavailable);
    }

    [Fact]
    public void Start_WhenDeviceFailsToStart_RaisesMicrophoneUnavailableAndTearsDown()
    {
        var status = new RecordingStatusReporter();
        var device = new FakeCaptureDevice { StartException = new InvalidOperationException("boom") };
        var factory = new FakeCaptureDeviceFactory(device);
        using var service = new AudioCaptureService(status, factory);
        bool unavailable = false;
        service.MicrophoneUnavailable += (_, _) => unavailable = true;

        service.Start();

        Assert.True(unavailable);
        Assert.True(device.Disposed);
        Assert.DoesNotContain(TrayIconState.Recording, status.Reported);
    }

    [Fact]
    public void RecordingStopped_AboveMinDuration_RaisesCaptureCompletedWithWavAndReturnsToIdle()
    {
        var status = new RecordingStatusReporter();
        var device = new FakeCaptureDevice();
        var factory = new FakeCaptureDeviceFactory(device);
        using var service = new AudioCaptureService(status, factory);
        byte[]? completed = null;
        service.CaptureCompleted += (_, wav) => completed = wav;

        service.Start();
        device.EmitData(new byte[32000]); // one second — well above the 300 ms gate
        device.CompleteRecording();

        Assert.NotNull(completed);
        using var reader = new WaveFileReader(new MemoryStream(completed!));
        Assert.Equal(32000, reader.Length);
        Assert.True(device.Disposed);
        Assert.Equal(TrayIconState.Idle, status.Reported[^1]);
    }

    [Fact]
    public void RecordingStopped_BelowMinDuration_DropsClipButReturnsToIdle()
    {
        var status = new RecordingStatusReporter();
        var device = new FakeCaptureDevice();
        using var service = new AudioCaptureService(status, new FakeCaptureDeviceFactory(device));
        bool raised = false;
        service.CaptureCompleted += (_, _) => raised = true;

        service.Start();
        device.EmitData(new byte[100]); // a tap — under the 300 ms / 9600-byte gate
        device.CompleteRecording();

        Assert.False(raised);
        Assert.Equal(TrayIconState.Idle, status.Reported[^1]);
    }

    [Fact]
    public void RecordingStopped_WithError_DropsClipButReturnsToIdle()
    {
        var status = new RecordingStatusReporter();
        var device = new FakeCaptureDevice();
        using var service = new AudioCaptureService(status, new FakeCaptureDeviceFactory(device));
        bool raised = false;
        service.CaptureCompleted += (_, _) => raised = true;

        service.Start();
        device.EmitData(new byte[32000]);
        device.CompleteRecording(new InvalidOperationException("device fault"));

        Assert.False(raised);
        Assert.Equal(TrayIconState.Idle, status.Reported[^1]);
    }

    [Fact]
    public void DataAvailable_AccumulatesChunksAcrossCallbacks()
    {
        var device = new FakeCaptureDevice();
        using var service = new AudioCaptureService(new RecordingStatusReporter(), new FakeCaptureDeviceFactory(device));
        byte[]? completed = null;
        service.CaptureCompleted += (_, wav) => completed = wav;

        service.Start();
        device.EmitData(new byte[20000]);
        device.EmitData(new byte[20000]);
        device.CompleteRecording();

        using var reader = new WaveFileReader(new MemoryStream(completed!));
        Assert.Equal(40000, reader.Length);
    }

    [Fact]
    public void RecordingStopped_CustomMinDuration_HonoursOverrideBelowDefaultGate()
    {
        var device = new FakeCaptureDevice();
        using var service = new AudioCaptureService(
            new RecordingStatusReporter(),
            new FakeCaptureDeviceFactory(device),
            minimumClipDuration: TimeSpan.FromMilliseconds(50));
        byte[]? completed = null;
        service.CaptureCompleted += (_, wav) => completed = wav;

        service.Start();
        device.EmitData(new byte[2000]); // ~62 ms: above the 50 ms override, below the 300 ms default gate
        device.CompleteRecording();

        Assert.NotNull(completed); // only passes if the custom duration replaced the 300 ms default
    }

    [Fact]
    public void SecondCaptureCycle_OnSameDevice_DoesNotLeakDeviceSubscriptions()
    {
        var status = new RecordingStatusReporter();
        var device = new FakeCaptureDevice();
        using var service = new AudioCaptureService(status, new FakeCaptureDeviceFactory(device));
        byte[]? completed = null;
        service.CaptureCompleted += (_, wav) => completed = wav;

        service.Start();
        device.EmitData(new byte[32000]);
        device.CompleteRecording();

        service.Start();
        device.EmitData(new byte[32000]);
        device.CompleteRecording();

        // A leaked/duplicated handler would re-write the chunk and re-report Idle: assert on the
        // outcome (one cycle's bytes, one Idle per cycle), not on whether teardown called -=.
        using var reader = new WaveFileReader(new MemoryStream(completed!));
        Assert.Equal(32000, reader.Length);
        Assert.Equal(2, status.Reported.Count(s => s == TrayIconState.Idle));
    }

    [Fact]
    public void Stop_ForwardsToTheDevice()
    {
        var device = new FakeCaptureDevice();
        using var service = new AudioCaptureService(new RecordingStatusReporter(), new FakeCaptureDeviceFactory(device));

        service.Start();
        service.Stop();

        Assert.True(device.Stopped);
    }

    [Fact]
    public void Stop_WhenNotRecording_IsNoOp()
    {
        using var service = new AudioCaptureService(new RecordingStatusReporter(), new FakeCaptureDeviceFactory(new FakeCaptureDevice()));

        service.Stop(); // must not throw with no active device
    }

    [Fact]
    public void Dispose_TearsDownTheActiveDevice()
    {
        var device = new FakeCaptureDevice();
        var service = new AudioCaptureService(new RecordingStatusReporter(), new FakeCaptureDeviceFactory(device));

        service.Start();
        service.Dispose();

        Assert.True(device.Disposed);
    }

    private sealed class RecordingStatusReporter : IStatusReporter
    {
        public List<TrayIconState> Reported { get; } = [];

        public void Report(TrayIconState state) => Reported.Add(state);
    }

    private sealed class FakeCaptureDevice : ICaptureDevice
    {
        public event Action<byte[]>? DataAvailable;
        public event Action<Exception?>? RecordingStopped;

        public bool Started { get; private set; }
        public bool Stopped { get; private set; }
        public bool Disposed { get; private set; }

        /// <summary>When set, <see cref="Start"/> throws it — mirrors a device that won't open.</summary>
        public Exception? StartException { get; set; }

        public void Start()
        {
            if (StartException is not null)
            {
                throw StartException;
            }

            Started = true;
        }

        public void Stop() => Stopped = true;

        public void EmitData(byte[] chunk) => DataAvailable?.Invoke(chunk);

        public void CompleteRecording(Exception? error = null) => RecordingStopped?.Invoke(error);

        public void Dispose() => Disposed = true;
    }

    private sealed class FakeCaptureDeviceFactory : ICaptureDeviceFactory
    {
        private readonly IReadOnlyList<string> _deviceNames;
        private readonly ICaptureDevice _device;

        public FakeCaptureDeviceFactory(
            FakeCaptureDevice device,
            IReadOnlyList<string>? deviceNames = null,
            int? deviceCount = null)
        {
            _device = device;
            _deviceNames = deviceNames ?? ["Default Mic"];
            DeviceCount = deviceCount ?? _deviceNames.Count;
        }

        public int DeviceCount { get; }

        public int CreateCount { get; private set; }

        public int RequestedDeviceNumber { get; private set; } = -1;

        public IReadOnlyList<string> DeviceNames() => _deviceNames;

        public ICaptureDevice Create(int deviceNumber)
        {
            RequestedDeviceNumber = deviceNumber;
            CreateCount++;
            return _device;
        }
    }
}
