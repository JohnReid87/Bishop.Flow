using System.IO;
using NAudio.Wave;
using Serilog;

namespace Bishop.Flow.Audio;

/// <summary>
/// Pure rules for turning a finished push-to-talk PCM buffer into a deliverable WAV: the
/// byte-count→duration conversion, the in-memory WAV build, and the post-recording policy
/// (error and min-duration tap gates). Split out of <see cref="AudioCaptureService"/> so the
/// recorder lifecycle (start/stop/teardown) stays separate from the clip-finalization rules and
/// each is independently testable.
/// </summary>
internal static class CaptureClip
{
    /// <summary>The real-time duration of <paramref name="byteCount"/> bytes at the capture format.</summary>
    internal static TimeSpan DurationOf(long byteCount) =>
        TimeSpan.FromSeconds(byteCount / (double)AudioCaptureService.CaptureFormat.AverageBytesPerSecond);

    /// <summary>
    /// Wraps raw PCM in an in-memory WAV (capture-format header) for the transcriber, avoiding
    /// a disk write-then-reopen on the latency path.
    /// </summary>
    internal static byte[] BuildWav(byte[] pcm)
    {
        using var memory = new MemoryStream();

        // WaveFileWriter back-fills the RIFF chunk sizes on dispose, so close it before reading
        // the buffer. MemoryStream.ToArray works after close, so the bytes survive the dispose.
        using (var writer = new WaveFileWriter(memory, AudioCaptureService.CaptureFormat))
        {
            writer.Write(pcm, 0, pcm.Length);
        }

        return memory.ToArray();
    }

    /// <summary>
    /// Applies the post-recording policy to <paramref name="pcm"/>: returns the deliverable WAV, or
    /// <c>null</c> when the recording errored or fell short of <paramref name="minimumClipDuration"/>
    /// (logging the reason in either case).
    /// </summary>
    internal static byte[]? FromRecording(byte[] pcm, Exception? error, TimeSpan minimumClipDuration)
    {
        if (error is not null)
        {
            Log.Error(error, "Recording stopped with an error");
            return null;
        }

        TimeSpan duration = DurationOf(pcm.LongLength);
        if (duration < minimumClipDuration)
        {
            Log.Information("Clip too short ({Milliseconds:F0} ms); skipping", duration.TotalMilliseconds);
            return null;
        }

        byte[] wav = BuildWav(pcm);
        Log.Information("Captured {Milliseconds:F0} ms ({Bytes} bytes WAV)", duration.TotalMilliseconds, wav.Length);
        return wav;
    }
}
