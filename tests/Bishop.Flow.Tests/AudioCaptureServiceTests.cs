using System.IO;
using Bishop.Flow.Audio;
using NAudio.Wave;

namespace Bishop.Flow.Tests;

public class AudioCaptureServiceTests : IDisposable
{
    private readonly string _dir;

    public AudioCaptureServiceTests()
    {
        _dir = Path.Combine(Path.GetTempPath(), "bishop-flow-tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_dir);
    }

    [Fact]
    public void CaptureFormat_IsWhisperNative_16kMono16Bit()
    {
        Assert.Equal(16000, AudioCaptureService.CaptureFormat.SampleRate);
        Assert.Equal(1, AudioCaptureService.CaptureFormat.Channels);
        Assert.Equal(16, AudioCaptureService.CaptureFormat.BitsPerSample);
    }

    [Theory]
    [InlineData(32000, 1000)] // one second of 16k mono 16-bit
    [InlineData(16000, 500)]
    [InlineData(9600, 300)]   // the gate boundary
    [InlineData(0, 0)]
    public void DurationOf_ConvertsBytesToRealTime(long byteCount, double expectedMs)
    {
        Assert.Equal(expectedMs, AudioCaptureService.DurationOf(byteCount).TotalMilliseconds, precision: 3);
    }

    [Fact]
    public void DurationOf_BelowThreshold_FailsTheMinDurationGate()
    {
        // 9599 bytes is a hair under 300 ms; 9600 lands exactly on it.
        Assert.True(AudioCaptureService.DurationOf(9599) < AudioCaptureService.MinimumClipDuration);
        Assert.False(AudioCaptureService.DurationOf(9600) < AudioCaptureService.MinimumClipDuration);
    }

    [Fact]
    public void MinimumClipDuration_Is300Milliseconds()
    {
        Assert.Equal(300, AudioCaptureService.MinimumClipDuration.TotalMilliseconds);
    }

    [Fact]
    public void WriteWav_ProducesAPlayableWavWithCaptureFormatAndPayload()
    {
        // One second of silence: 16000 samples * 2 bytes.
        byte[] pcm = new byte[32000];
        string path = Path.Combine(_dir, "clip.wav");

        AudioCaptureService.WriteWav(path, pcm);

        using var reader = new WaveFileReader(path);
        Assert.Equal(16000, reader.WaveFormat.SampleRate);
        Assert.Equal(1, reader.WaveFormat.Channels);
        Assert.Equal(16, reader.WaveFormat.BitsPerSample);
        Assert.Equal(pcm.Length, reader.Length);
        Assert.Equal(1, reader.TotalTime.TotalSeconds, precision: 3);
    }

    public void Dispose()
    {
        if (Directory.Exists(_dir))
        {
            Directory.Delete(_dir, recursive: true);
        }
    }
}
