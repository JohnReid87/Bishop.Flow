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
        AudioCaptureService.CaptureFormat.SampleRate.Should().Be(16000);
        AudioCaptureService.CaptureFormat.Channels.Should().Be(1);
        AudioCaptureService.CaptureFormat.BitsPerSample.Should().Be(16);
    }

    [Fact]
    public void MinimumClipDuration_Is300Milliseconds()
    {
        AudioCaptureService.MinimumClipDuration.TotalMilliseconds.Should().Be(300);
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

        unavailable.Should().BeTrue();
        factory.CreateCount.Should().Be(0);
        status.Reported.Should().NotContain(TrayIconState.Recording);
    }

    [Fact]
    public void Start_ResolvesSavedDeviceName_AndReportsRecording()
    {
        var status = new RecordingStatusReporter();
        var device = new FakeCaptureDevice();
        var factory = new FakeCaptureDeviceFactory(device, deviceNames: ["Mic A", "Mic B"]);
        using var service = new AudioCaptureService(status, factory, audioDeviceProvider: () => "Mic B");

        service.Start();

        factory.RequestedDeviceNumber.Should().Be(1); // "Mic B" is index 1
        device.Started.Should().BeTrue();
        Assert.Single(status.Reported).Should().Be(TrayIconState.Recording);
    }

    [Fact]
    public void Start_NullDeviceProvider_ResolvesToDeviceZero()
    {
        var device = new FakeCaptureDevice();
        var factory = new FakeCaptureDeviceFactory(device, deviceNames: ["Mic A", "Mic B"]);
        using var service = new AudioCaptureService(new RecordingStatusReporter(), factory);

        service.Start();

        factory.RequestedDeviceNumber.Should().Be(0);
    }

    [Fact]
    public void Start_WhenAlreadyRecording_IsNoOp()
    {
        var factory = new FakeCaptureDeviceFactory(new FakeCaptureDevice());
        using var service = new AudioCaptureService(new RecordingStatusReporter(), factory);

        service.Start();
        service.Start();

        factory.CreateCount.Should().Be(1);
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

        factory.CreateCount.Should().Be(0);
        unavailable.Should().BeFalse();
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

        unavailable.Should().BeTrue();
        device.Disposed.Should().BeTrue();
        status.Reported.Should().NotContain(TrayIconState.Recording);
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

        completed.Should().NotBeNull();
        using var reader = new WaveFileReader(new MemoryStream(completed!));
        reader.Length.Should().Be(32000);
        device.Disposed.Should().BeTrue();
        status.Reported[^1].Should().Be(TrayIconState.Idle);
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

        raised.Should().BeFalse();
        status.Reported[^1].Should().Be(TrayIconState.Idle);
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

        raised.Should().BeFalse();
        status.Reported[^1].Should().Be(TrayIconState.Idle);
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
        reader.Length.Should().Be(40000);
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

        completed.Should().NotBeNull(); // only passes if the custom duration replaced the 300 ms default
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
        reader.Length.Should().Be(32000);
        status.Reported.Count(s => s == TrayIconState.Idle).Should().Be(2);
    }

    [Fact]
    public void Stop_ForwardsToTheDevice()
    {
        var device = new FakeCaptureDevice();
        using var service = new AudioCaptureService(new RecordingStatusReporter(), new FakeCaptureDeviceFactory(device));

        service.Start();
        service.Stop();

        device.Stopped.Should().BeTrue();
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

        device.Disposed.Should().BeTrue();
    }

    private sealed class RecordingStatusReporter : IStatusReporter
    {
        public List<TrayIconState> Reported { get; } = [];

        public void Report(TrayIconState state) => Reported.Add(state);
    }

    [Fact]
    public void DataAvailable_ReachingMaximumDuration_StopsDeviceAndRaisesOnce()
    {
        var device = new FakeCaptureDevice();
        // 100 ms at 16 kHz 16-bit mono = 3,200 bytes.
        using var service = new AudioCaptureService(
            new RecordingStatusReporter(),
            new FakeCaptureDeviceFactory(device),
            maximumClipDuration: TimeSpan.FromMilliseconds(100));
        int reached = 0;
        service.MaximumDurationReached += (_, _) => reached++;
        service.Start();

        device.EmitData(new byte[3_000]);
        device.Stopped.Should().BeFalse();

        device.EmitData(new byte[3_000]);
        device.EmitData(new byte[3_000]);

        device.Stopped.Should().BeTrue();
        reached.Should().Be(1);
    }

    [Fact]
    public void MaximumDuration_CapturedAudioIsStillTranscribed_AndLaterChunksAreDropped()
    {
        var device = new FakeCaptureDevice();
        using var service = new AudioCaptureService(
            new RecordingStatusReporter(),
            new FakeCaptureDeviceFactory(device),
            minimumClipDuration: TimeSpan.Zero,
            maximumClipDuration: TimeSpan.FromMilliseconds(100));
        byte[]? wav = null;
        service.CaptureCompleted += (_, w) => wav = w;
        service.Start();

        // Loud enough to be speech, so the silence trim leaves it whole.
        byte[] speech = Enumerable.Range(0, 4_000).Select(i => (byte)(i % 2 == 0 ? 0x00 : 0x40)).ToArray();
        device.EmitData(speech);
        device.EmitData(speech); // arrives after the stop request; must not be buffered
        device.CompleteRecording();

        wav.Should().NotBeNull();
        // The first chunk only, plus the 200 ms of padding either side (6,400 bytes each).
        using var reader = new NAudio.Wave.WaveFileReader(new MemoryStream(wav!));
        reader.Length.Should().Be(4_000 + (2 * 6_400));
    }

    [Fact]
    public void MaximumDuration_ResetsForTheNextRecording()
    {
        var device = new FakeCaptureDevice();
        var factory = new FakeCaptureDeviceFactory(device);
        using var service = new AudioCaptureService(
            new RecordingStatusReporter(), factory, maximumClipDuration: TimeSpan.FromMilliseconds(100));
        int reached = 0;
        service.MaximumDurationReached += (_, _) => reached++;

        service.Start();
        device.EmitData(new byte[4_000]);
        device.CompleteRecording();

        device.Stopped = false;
        service.Start();
        device.EmitData(new byte[4_000]);

        reached.Should().Be(2);
        device.Stopped.Should().BeTrue();
    }

    private sealed class FakeCaptureDevice : ICaptureDevice
    {
        public event Action<byte[]>? DataAvailable;
        public event Action<Exception?>? RecordingStopped;

        public bool Started { get; private set; }
        public bool Stopped { get; set; }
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
