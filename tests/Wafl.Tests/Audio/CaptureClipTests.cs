using System.IO;
using Wafl.Audio;
using NAudio.Wave;

namespace Wafl.Tests.Audio;

public class CaptureClipTests
{
    [Theory]
    [InlineData(32000, 1000)] // one second of 16k mono 16-bit
    [InlineData(16000, 500)]
    [InlineData(9600, 300)]   // the gate boundary
    [InlineData(0, 0)]
    public void DurationOf_ConvertsBytesToRealTime(long byteCount, double expectedMs)
    {
        CaptureClip.DurationOf(byteCount).TotalMilliseconds.Should().BeApproximately(expectedMs, 0.001);
    }

    [Fact]
    public void DurationOf_BelowThreshold_FailsTheMinDurationGate()
    {
        // 9599 bytes is a hair under 300 ms; 9600 lands exactly on it.
        (CaptureClip.DurationOf(9599) < AudioCaptureService.MinimumClipDuration).Should().BeTrue();
        (CaptureClip.DurationOf(9600) < AudioCaptureService.MinimumClipDuration).Should().BeFalse();
    }

    [Fact]
    public void BuildWav_ProducesAPlayableInMemoryWavWithCaptureFormatAndPayload()
    {
        // One second of silence: 16000 samples * 2 bytes.
        byte[] pcm = new byte[32000];

        byte[] wav = CaptureClip.BuildWav(pcm);

        using var reader = new WaveFileReader(new MemoryStream(wav));
        reader.WaveFormat.SampleRate.Should().Be(16000);
        reader.WaveFormat.Channels.Should().Be(1);
        reader.WaveFormat.BitsPerSample.Should().Be(16);
        reader.Length.Should().Be(pcm.Length);
        reader.TotalTime.TotalSeconds.Should().BeApproximately(1, 0.001);
    }

    [Fact]
    public void FromRecording_AboveMinDuration_ReturnsTheWavWithCaptureFormat()
    {
        byte[] pcm = PcmWithSpeech(32000, 0, 32000); // one second — well above the 300 ms gate

        byte[]? wav = CaptureClip.FromRecording(pcm, error: null, TimeSpan.FromMilliseconds(300)).Wav;

        wav.Should().NotBeNull();
        using var reader = new WaveFileReader(new MemoryStream(wav!));
        reader.Length.Should().Be(pcm.Length + (2 * 6_400)); // padded with 200 ms of silence either side
    }

    [Fact]
    public void FromRecording_BelowMinDuration_ReturnsNull()
    {
        byte[] pcm = PcmWithSpeech(100, 0, 100); // a tap — under the 300 ms / 9600-byte gate

        CaptureOutcome outcome = CaptureClip.FromRecording(pcm, error: null, TimeSpan.FromMilliseconds(300));

        outcome.Wav.Should().BeNull();
        outcome.Silent.Should().BeFalse();
    }

    [Fact]
    public void FromRecording_AtTheGateBoundary_ReturnsTheWav()
    {
        byte[] pcm = PcmWithSpeech(9600, 0, 9600); // exactly 300 ms — the gate is inclusive of the minimum

        byte[]? wav = CaptureClip.FromRecording(pcm, error: null, TimeSpan.FromMilliseconds(300)).Wav;

        wav.Should().NotBeNull();
    }

    [Fact]
    public void FromRecording_WithError_ReturnsNullEvenWhenLongEnough()
    {
        byte[] pcm = new byte[32000]; // long enough, but the device faulted

        CaptureOutcome outcome = CaptureClip.FromRecording(
            pcm, new InvalidOperationException("device fault"), TimeSpan.FromMilliseconds(300));

        outcome.Wav.Should().BeNull();
        outcome.Silent.Should().BeFalse(); // a device fault isn't blamed on a muted mic
    }

    [Fact]
    public void FromRecording_WhenSilent_ReturnsNoWavAndSaysSo()
    {
        byte[] pcm = PcmWithSpeech(32000, 0, 32000, loud: 499); // a second just under the threshold

        CaptureOutcome outcome = CaptureClip.FromRecording(pcm, error: null, TimeSpan.FromMilliseconds(300));

        outcome.Wav.Should().BeNull();
        outcome.Silent.Should().BeTrue();
    }

    [Theory]
    [InlineData(0, true)]
    [InlineData(499, true)]
    [InlineData(500, false)] // the threshold itself counts as speech
    [InlineData(-500, false)]
    [InlineData(short.MinValue, false)]
    public void IsSilent_ComparesThePeakWithTheThreshold(short amplitude, bool expected)
    {
        byte[] pcm = PcmWithSpeech(3200, 1600, 1602, loud: amplitude); // one sample at the amplitude

        CaptureClip.IsSilent(pcm).Should().Be(expected);
    }

    [Fact]
    public void TrimSilence_TrimsLeadingAndTrailingSilence_KeepingTheGuardBand()
    {
        // Speech occupies bytes 16000..20000 in a one-second (32000-byte) clip; the rest is silence.
        byte[] pcm = PcmWithSpeech(32000, speechStartByte: 16000, speechEndByte: 20000);

        byte[] trimmed = CaptureClip.TrimSilence(pcm);

        // A 100 ms guard band = 3200 bytes is retained either side of the speech span, so the trim
        // spans (16000 - 3200)..(20000 + 3200) = 12800..23200 = 10400 bytes.
        trimmed.Length.Should().Be(10400);
        trimmed.Length.Should().BeLessThan(pcm.Length);
    }

    [Fact]
    public void TrimSilence_SilentThroughout_ReturnsTheBufferUnchanged()
    {
        byte[] pcm = new byte[32000]; // all zeros — nothing clears the threshold

        CaptureClip.TrimSilence(pcm).Should().BeSameAs(pcm);
    }

    [Fact]
    public void TrimSilence_FullyClippedSample_IsTreatedAsLoudWithoutThrowing()
    {
        // A single full-scale-negative sample (short.MinValue, -32768) at the middle of an otherwise
        // silent one-second clip. Math.Abs on a short throws for -32768, so this must not crash, and the
        // sample — well above the 500 threshold — must count as speech and survive the trim.
        byte[] pcm = new byte[32000];
        const int clippedByte = 16000;
        pcm[clippedByte] = 0x00;     // low byte of -32768 (0x8000, little-endian)
        pcm[clippedByte + 1] = 0x80; // high byte

        byte[] trimmed = CaptureClip.TrimSilence(pcm);

        // The surrounding silence is trimmed away (guard band = 3200 bytes either side of the loud
        // sample), so the result is shorter than the input but still contains the clipped sample.
        trimmed.Length.Should().BeLessThan(pcm.Length);
        trimmed.Length.Should().BeGreaterThan(0);
    }

    [Fact]
    public void TrimSilence_SpeechThatStartsImmediately_IsNotClippedAtTheFront()
    {
        // Speech from the very first sample; only trailing silence to trim.
        byte[] pcm = PcmWithSpeech(32000, speechStartByte: 0, speechEndByte: 4000);

        byte[] trimmed = CaptureClip.TrimSilence(pcm);

        // firstLoud is 0, so the guard-banded start clamps to 0 — nothing is trimmed from the front,
        // leaving the speech (4000 bytes) plus a trailing 3200-byte guard band.
        trimmed.Length.Should().Be(7200);
    }

    [Fact]
    public void FromRecording_WithTrailingSilence_DeliversAShorterBufferWithTheSpeech()
    {
        // Three seconds captured, speech only in the first second — the rest is release-lag dead air.
        byte[] pcm = PcmWithSpeech(96000, speechStartByte: 0, speechEndByte: 32000);

        byte[]? wav = CaptureClip.FromRecording(pcm, error: null, TimeSpan.FromMilliseconds(300)).Wav;

        wav.Should().NotBeNull();
        using var reader = new WaveFileReader(new MemoryStream(wav!));
        reader.Length.Should().BeLessThan(pcm.Length); // trailing dead air removed
        reader.Length.Should().BeGreaterThan(0);
    }

    [Fact]
    public void Condition_SilentThroughout_ReturnsTheBufferUnchanged()
    {
        byte[] pcm = new byte[32000];

        CaptureClip.Condition(pcm).Should().BeSameAs(pcm);
    }

    [Fact]
    public void Condition_PadsSpeechWithSilenceEitherSide()
    {
        byte[] pcm = PcmWithSpeech(3200, speechStartByte: 0, speechEndByte: 3200, loud: 23000);

        byte[] conditioned = CaptureClip.Condition(pcm);

        // 200 ms of padding at 32000 bytes/s = 6400 bytes each side.
        conditioned.Length.Should().Be(6400 + 3200 + 6400);
        conditioned[..6400].Should().OnlyContain(b => b == 0);
        conditioned[^6400..].Should().OnlyContain(b => b == 0);
        PeakOf(conditioned).Should().Be(23000); // already at target: left alone
    }

    [Fact]
    public void Condition_QuietSpeech_IsNormalisedUpToTheTargetPeak()
    {
        byte[] pcm = PcmWithSpeech(3200, speechStartByte: 0, speechEndByte: 3200, loud: 5750);

        PeakOf(CaptureClip.Condition(pcm)).Should().Be(CaptureClip.NormalizationTargetPeak); // x4
    }

    [Fact]
    public void Condition_VeryQuietSpeech_GainIsCapped()
    {
        byte[] pcm = PcmWithSpeech(3200, speechStartByte: 0, speechEndByte: 3200, loud: 1000);

        PeakOf(CaptureClip.Condition(pcm)).Should().Be((int)(1000 * CaptureClip.MaxNormalizationGain));
    }

    [Fact]
    public void Condition_LoudSpeech_IsNeverAttenuated()
    {
        byte[] pcm = PcmWithSpeech(3200, speechStartByte: 0, speechEndByte: 3200, loud: 30000);

        PeakOf(CaptureClip.Condition(pcm)).Should().Be(30000);
    }

    [Fact]
    public void Condition_NegativeSamples_ScaleSymmetrically()
    {
        byte[] pcm = PcmWithSpeech(3200, speechStartByte: 0, speechEndByte: 3200, loud: -5750);

        byte[] conditioned = CaptureClip.Condition(pcm);

        short first = (short)(conditioned[6400] | (conditioned[6401] << 8));
        first.Should().Be((short)-CaptureClip.NormalizationTargetPeak);
    }

    private static int PeakOf(byte[] pcm)
    {
        int peak = 0;
        for (int offset = 0; offset + 2 <= pcm.Length; offset += 2)
        {
            peak = Math.Max(peak, Math.Abs((int)(short)(pcm[offset] | (pcm[offset + 1] << 8))));
        }

        return peak;
    }

    /// <summary>
    /// Builds a <paramref name="totalBytes"/>-long 16-bit mono PCM buffer that is silent except for a
    /// loud (above-threshold) span over <paramref name="speechStartByte"/>..<paramref name="speechEndByte"/>.
    /// </summary>
    private static byte[] PcmWithSpeech(
        int totalBytes, int speechStartByte, int speechEndByte, short loud = 5000) // default: well above the 500 silence threshold
    {
        byte[] pcm = new byte[totalBytes];
        for (int offset = speechStartByte; offset + 2 <= speechEndByte; offset += 2)
        {
            pcm[offset] = (byte)(loud & 0xFF);
            pcm[offset + 1] = (byte)((loud >> 8) & 0xFF);
        }

        return pcm;
    }
}
