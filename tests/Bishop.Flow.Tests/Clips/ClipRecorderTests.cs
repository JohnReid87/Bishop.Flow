using System.IO;
using System.Text.Json;
using Bishop.Flow.Audio;
using Bishop.Flow.Clips;

namespace Bishop.Flow.Tests.Clips;

public class ClipRecorderTests : IDisposable
{
    private static readonly DateTimeOffset Now = new(2026, 12, 14, 21, 30, 0, TimeSpan.Zero);

    private readonly string _dir = Path.Combine(Path.GetTempPath(), "bishop-flow-tests", Guid.NewGuid().ToString("N"), "clips");

    // One second of silence at the capture format, as a real WAV.
    private static readonly byte[] OneSecondWav =
        CaptureClip.BuildWav(new byte[AudioCaptureService.CaptureFormat.AverageBytesPerSecond]);

    [Fact]
    public async Task RecordAsync_WhenSwitchedOff_SavesNothing()
    {
        var recorder = Recorder(enabled: false);

        await recorder.RecordAsync(OneSecondWav, "hello", TimeSpan.FromMilliseconds(120));

        Directory.Exists(_dir).Should().BeFalse();
    }

    [Fact]
    public async Task RecordAsync_WhenSwitchedOn_SavesTheClipWithItsDetails()
    {
        var recorder = Recorder(enabled: true, glossary: true);

        await recorder.RecordAsync(OneSecondWav, "hello world", TimeSpan.FromMilliseconds(120));

        string stem = Path.Combine(_dir, "20261214-213000-000");
        File.ReadAllBytes(stem + ".wav").Should().Equal(OneSecondWav);
        SavedClip saved = JsonSerializer.Deserialize<SavedClip>(
            File.ReadAllText(stem + ".json"), new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.CamelCase })!;
        saved.Should().BeEquivalentTo(new SavedClip
        {
            RecordedAt = Now,
            Model = "parakeet-unified-gpu",
            Backend = "NVIDIA GPU (CUDA)",
            GlossaryEnabled = true,
            AudioSeconds = 1.0,
            TranscribeMilliseconds = 120,
            Transcript = "hello world",
            Reference = null,
        });
    }

    [Fact]
    public async Task RecordAsync_ReadsTheSettingLive()
    {
        bool enabled = false;
        var recorder = Recorder(isEnabled: () => enabled);

        await recorder.RecordAsync(OneSecondWav, "first", TimeSpan.Zero);
        enabled = true;
        await recorder.RecordAsync(OneSecondWav, "second", TimeSpan.Zero);

        new ClipLibrary(_dir).Measure().Clips.Should().Be(1);
    }

    [Fact]
    public async Task RecordAsync_WhenTheBackendIsUnresolved_SavesWithoutIt()
    {
        var recorder = new ClipRecorder(
            new ClipLibrary(_dir), () => true, "parakeet-unified", new TaskCompletionSource<string>().Task,
            () => false, new FixedClock(Now));

        await recorder.RecordAsync(OneSecondWav, "text", TimeSpan.Zero);

        File.ReadAllText(Path.Combine(_dir, "20261214-213000-000.json")).Should().Contain("\"backend\": null");
    }

    [Fact]
    public async Task RecordAsync_WhenTheAudioCannotBeRead_DoesNotThrow_AndSavesNothing()
    {
        var recorder = Recorder(enabled: true);

        Func<Task> act = () => recorder.RecordAsync([1, 2, 3], "text", TimeSpan.Zero);

        await act.Should().NotThrowAsync();
        new ClipLibrary(_dir).Measure().Clips.Should().Be(0);
    }

    private ClipRecorder Recorder(bool enabled = true, bool glossary = false, Func<bool>? isEnabled = null) =>
        new(new ClipLibrary(_dir), isEnabled ?? (() => enabled), "parakeet-unified-gpu",
            Task.FromResult("NVIDIA GPU (CUDA)"), () => glossary, new FixedClock(Now));

    private sealed class FixedClock(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }

    public void Dispose()
    {
        string root = Path.GetDirectoryName(_dir)!;
        if (Directory.Exists(root))
        {
            Directory.Delete(root, recursive: true);
        }
    }
}
