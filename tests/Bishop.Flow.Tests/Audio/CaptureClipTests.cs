using System.IO;
using Bishop.Flow.Audio;
using NAudio.Wave;

namespace Bishop.Flow.Tests.Audio;

public class CaptureClipTests
{
    [Theory]
    [InlineData(32000, 1000)] // one second of 16k mono 16-bit
    [InlineData(16000, 500)]
    [InlineData(9600, 300)]   // the gate boundary
    [InlineData(0, 0)]
    public void DurationOf_ConvertsBytesToRealTime(long byteCount, double expectedMs)
    {
        Assert.Equal(expectedMs, CaptureClip.DurationOf(byteCount).TotalMilliseconds, precision: 3);
    }

    [Fact]
    public void DurationOf_BelowThreshold_FailsTheMinDurationGate()
    {
        // 9599 bytes is a hair under 300 ms; 9600 lands exactly on it.
        Assert.True(CaptureClip.DurationOf(9599) < AudioCaptureService.MinimumClipDuration);
        Assert.False(CaptureClip.DurationOf(9600) < AudioCaptureService.MinimumClipDuration);
    }

    [Fact]
    public void BuildWav_ProducesAPlayableInMemoryWavWithCaptureFormatAndPayload()
    {
        // One second of silence: 16000 samples * 2 bytes.
        byte[] pcm = new byte[32000];

        byte[] wav = CaptureClip.BuildWav(pcm);

        using var reader = new WaveFileReader(new MemoryStream(wav));
        Assert.Equal(16000, reader.WaveFormat.SampleRate);
        Assert.Equal(1, reader.WaveFormat.Channels);
        Assert.Equal(16, reader.WaveFormat.BitsPerSample);
        Assert.Equal(pcm.Length, reader.Length);
        Assert.Equal(1, reader.TotalTime.TotalSeconds, precision: 3);
    }

    [Fact]
    public void FromRecording_AboveMinDuration_ReturnsTheWavWithCaptureFormat()
    {
        byte[] pcm = new byte[32000]; // one second — well above the 300 ms gate

        byte[]? wav = CaptureClip.FromRecording(pcm, error: null, TimeSpan.FromMilliseconds(300));

        Assert.NotNull(wav);
        using var reader = new WaveFileReader(new MemoryStream(wav!));
        Assert.Equal(pcm.Length, reader.Length);
    }

    [Fact]
    public void FromRecording_BelowMinDuration_ReturnsNull()
    {
        byte[] pcm = new byte[100]; // a tap — under the 300 ms / 9600-byte gate

        byte[]? wav = CaptureClip.FromRecording(pcm, error: null, TimeSpan.FromMilliseconds(300));

        Assert.Null(wav);
    }

    [Fact]
    public void FromRecording_AtTheGateBoundary_ReturnsTheWav()
    {
        byte[] pcm = new byte[9600]; // exactly 300 ms — the gate is inclusive of the minimum

        byte[]? wav = CaptureClip.FromRecording(pcm, error: null, TimeSpan.FromMilliseconds(300));

        Assert.NotNull(wav);
    }

    [Fact]
    public void FromRecording_WithError_ReturnsNullEvenWhenLongEnough()
    {
        byte[] pcm = new byte[32000]; // long enough, but the device faulted

        byte[]? wav = CaptureClip.FromRecording(
            pcm, new InvalidOperationException("device fault"), TimeSpan.FromMilliseconds(300));

        Assert.Null(wav);
    }
}
