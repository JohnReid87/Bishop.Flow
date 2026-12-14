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
    /// <summary>
    /// The amplitude at or above which a 16-bit sample counts as speech, as an absolute magnitude on
    /// the signed 16-bit range (±32768). ~1.5% of full scale — low enough to keep quiet speech, high
    /// enough to clear mic self-noise and room tone.
    /// </summary>
    private const int SilenceThreshold = 500;

    /// <summary>
    /// Padding kept either side of the detected speech span so the trim never clips the first or last
    /// word. Restored back toward the clip edges after the amplitude scan finds the speech boundaries.
    /// </summary>
    private static readonly TimeSpan GuardBand = TimeSpan.FromMilliseconds(100);

    /// <summary>
    /// Digital silence added before and after a speech clip once it has been trimmed. Whisper decodes a
    /// clip that starts mid-syllable badly — it drops or garbles the first word and is more prone to
    /// stray leading punctuation (a subtitle-style "- ") — so a short lead-in of true silence gives the
    /// first word a clean onset. Trailing padding does the same for the last word.
    /// </summary>
    internal static readonly TimeSpan SilencePadding = TimeSpan.FromMilliseconds(200);

    /// <summary>
    /// The peak amplitude quiet speech is normalised up to: ~-3 dBFS, loud enough that mumbled or
    /// far-from-the-mic speech reaches Whisper at a healthy level, with headroom so nothing clips.
    /// </summary>
    internal const int NormalizationTargetPeak = 23_000;

    /// <summary>
    /// The most a clip is ever amplified. Caps the boost for very quiet clips so room noise isn't
    /// dragged up to speech level along with the voice.
    /// </summary>
    internal const double MaxNormalizationGain = 8.0;

    /// <summary>The real-time duration of <paramref name="byteCount"/> bytes at the capture format.</summary>
    internal static TimeSpan DurationOf(long byteCount) =>
        TimeSpan.FromSeconds(byteCount / (double)AudioCaptureService.CaptureFormat.AverageBytesPerSecond);

    /// <summary>
    /// Trims leading and trailing silence from <paramref name="pcm"/> (16-bit mono little-endian) using
    /// an absolute amplitude threshold, keeping a <see cref="GuardBand"/> of padding either side of the
    /// detected speech so word boundaries survive. Returns the buffer unchanged when it is silent
    /// throughout, or when there is no dead air to remove past the guard band.
    /// </summary>
    internal static byte[] TrimSilence(byte[] pcm)
    {
        const int bytesPerSample = 2;

        int firstLoud = -1;
        int lastLoud = -1;
        for (int offset = 0; offset + bytesPerSample <= pcm.Length; offset += bytesPerSample)
        {
            short sample = (short)(pcm[offset] | (pcm[offset + 1] << 8));
            // Widen to int before taking the magnitude: Math.Abs on a short throws OverflowException
            // for short.MinValue (-32768), whose magnitude (+32768) has no short representation.
            if (Math.Abs((int)sample) < SilenceThreshold)
            {
                continue;
            }

            if (firstLoud < 0)
            {
                firstLoud = offset;
            }

            lastLoud = offset;
        }

        if (firstLoud < 0)
        {
            // Silent throughout — leave the buffer for the caller's gates to judge.
            return pcm;
        }

        int guardBytes = ByteCountFor(GuardBand);
        int start = Math.Max(0, firstLoud - guardBytes);
        int end = Math.Min(pcm.Length, lastLoud + bytesPerSample + guardBytes);

        if (start == 0 && end == pcm.Length)
        {
            return pcm;
        }

        return pcm[start..end];
    }

    /// <summary>
    /// Prepares trimmed speech for Whisper: peak-normalises quiet speech up to
    /// <see cref="NormalizationTargetPeak"/> (never by more than <see cref="MaxNormalizationGain"/>,
    /// never attenuating), then wraps it in <see cref="SilencePadding"/> of digital silence either side.
    /// A clip with no sample over the silence threshold is returned unchanged — there is no speech to
    /// condition, and amplifying it would only raise the noise floor.
    /// </summary>
    internal static byte[] Condition(byte[] pcm)
    {
        const int bytesPerSample = 2;

        int peak = 0;
        for (int offset = 0; offset + bytesPerSample <= pcm.Length; offset += bytesPerSample)
        {
            peak = Math.Max(peak, Math.Abs((int)ReadSample(pcm, offset)));
        }

        if (peak < SilenceThreshold)
        {
            return pcm;
        }

        double gain = Math.Min(MaxNormalizationGain, NormalizationTargetPeak / (double)peak);
        int padBytes = ByteCountFor(SilencePadding);
        byte[] conditioned = new byte[padBytes + pcm.Length + padBytes];

        for (int offset = 0; offset + bytesPerSample <= pcm.Length; offset += bytesPerSample)
        {
            short sample = ReadSample(pcm, offset);
            short scaled = gain > 1.0
                ? (short)Math.Clamp((int)Math.Round(sample * gain), short.MinValue, short.MaxValue)
                : sample;
            conditioned[padBytes + offset] = (byte)(scaled & 0xFF);
            conditioned[padBytes + offset + 1] = (byte)((scaled >> 8) & 0xFF);
        }

        return conditioned;
    }

    private static short ReadSample(byte[] pcm, int offset) => (short)(pcm[offset] | (pcm[offset + 1] << 8));

    /// <summary>The sample-aligned byte count spanning <paramref name="duration"/> at the capture format.</summary>
    private static int ByteCountFor(TimeSpan duration)
    {
        int bytes = (int)(duration.TotalSeconds * AudioCaptureService.CaptureFormat.AverageBytesPerSecond);
        return bytes - (bytes % AudioCaptureService.CaptureFormat.BlockAlign);
    }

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

        byte[] trimmed = TrimSilence(pcm);
        if (trimmed.Length < pcm.Length)
        {
            Log.Debug(
                "Trimmed silence: {OriginalMs:F0} ms → {TrimmedMs:F0} ms",
                duration.TotalMilliseconds,
                DurationOf(trimmed.LongLength).TotalMilliseconds);
        }

        byte[] conditioned = Condition(trimmed);
        byte[] wav = BuildWav(conditioned);
        Log.Information(
            "Captured {Milliseconds:F0} ms ({Bytes} bytes WAV)",
            DurationOf(conditioned.LongLength).TotalMilliseconds,
            wav.Length);
        return wav;
    }
}
