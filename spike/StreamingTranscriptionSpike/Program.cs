// THROWAWAY spike harness — card #14: streaming transcription while recording.
//
// Goal: measure perceived latency (key-release -> transcript ready) for two strategies
// over the SAME captured audio, so the comparison is apples-to-apples:
//
//   1. Baseline (what the app does today): on release, transcribe the whole clip in one shot.
//   2. Streaming: while "recording", repeatedly re-transcribe the audio-so-far and commit a
//      stable prefix (LocalAgreement-2). On release, only the short uncommitted TAIL is
//      transcribed -- that tail time is the perceived release->inject latency.
//
// Whisper.net 1.9.1 has no online/partial-decode API: every Process* call decodes a complete
// buffer to the end. So "streaming" is necessarily repeated re-transcription of a growing
// buffer, exactly like the whisper.cpp `stream` example. This harness exists to find out
// whether that repetition buys a meaningful release->inject win, and at what CPU cost.
//
// This is a measurement script, not production code. It mirrors the app's capture format
// (16 kHz / 16-bit / mono) and model (small.en) and reuses the app's already-downloaded model.

using System.Diagnostics;
using System.IO;
using NAudio.Wave;
using Whisper.net;
using Whisper.net.LibraryLoader;

const int SampleRate = 16_000;
const double StepSeconds = 0.75; // how often the streaming loop re-transcribes while recording

Console.WriteLine("=== Streaming transcription spike (card #14) ===\n");

string modelPath = ResolveModelPath();
if (!File.Exists(modelPath))
{
    Console.WriteLine($"Model not found at:\n  {modelPath}\n");
    Console.WriteLine("Launch Bishop.Flow once (it downloads ggml-small.en on first run), then re-run this harness.");
    return 1;
}

Console.WriteLine($"Loading model: {modelPath}");
using WhisperFactory factory = WhisperFactory.FromPath(modelPath);
Console.WriteLine($"Backend: {DescribeBackend(RuntimeOptions.LoadedLibrary)}\n");

// One processor reused for the baseline (mirrors the app's warm, context-on processor).
using WhisperProcessor baseline = factory.CreateBuilder()
    .WithLanguage("en")
    .WithGreedySamplingStrategy()
    .Build();

// A separate processor for the streaming passes. WithNoContext keeps each re-transcription of
// the overlapping window independent, so a bad partial can't prime the next pass.
using WhisperProcessor streaming = factory.CreateBuilder()
    .WithLanguage("en")
    .WithGreedySamplingStrategy()
    .WithNoContext()
    .Build();

float[] samples = args.Length > 0 ? LoadWav(args[0]) : CaptureFromMic();
double clipSeconds = samples.Length / (double)SampleRate;
if (samples.Length < SampleRate / 2)
{
    Console.WriteLine($"Clip too short ({clipSeconds:F2}s) to be meaningful. Aborting.");
    return 1;
}
Console.WriteLine($"\nClip: {clipSeconds:F2}s ({samples.Length:N0} samples)\n");

// Warm the native path once (first-ever Process pays JIT + kernel warmup) so neither
// measured strategy is unfairly charged for it -- the app's processor is already warm in use.
Console.WriteLine("Warming native inference...");
_ = Transcribe(baseline, samples.AsSpan(0, Math.Min(samples.Length, SampleRate)));

// --- Strategy 1: one-shot baseline ---------------------------------------------------------
Console.WriteLine("Running baseline (one-shot on release)...");
var sw = Stopwatch.StartNew();
List<Seg> baselineSegs = Transcribe(baseline, samples);
double baselineReleaseMs = sw.Elapsed.TotalMilliseconds;
string baselineText = JoinText(baselineSegs);

// --- Strategy 2: streaming with committed prefix -------------------------------------------
Console.WriteLine("Running streaming (commit-while-recording, tail on release)...\n");
StreamingResult stream = RunStreaming(streaming, samples, StepSeconds);

// --- Report --------------------------------------------------------------------------------
double committedPct = clipSeconds <= 0 ? 0 : 100.0 * (stream.CommittedSeconds / clipSeconds);
Console.WriteLine("================ RESULTS ================");
Console.WriteLine($"Backend                     : {DescribeBackend(RuntimeOptions.LoadedLibrary)}");
Console.WriteLine($"Clip length                 : {clipSeconds:F2}s");
Console.WriteLine();
Console.WriteLine($"BASELINE  release->ready    : {baselineReleaseMs,8:F0} ms   (whole clip, one shot)");
Console.WriteLine($"STREAMING release->ready    : {stream.ReleaseMs,8:F0} ms   (uncommitted tail only)");
double delta = baselineReleaseMs - stream.ReleaseMs;
Console.WriteLine($"Perceived latency saved     : {delta,8:F0} ms   ({(baselineReleaseMs > 0 ? 100 * delta / baselineReleaseMs : 0):F0}%)");
Console.WriteLine();
Console.WriteLine($"Committed before release    : {stream.CommittedSeconds:F2}s of {clipSeconds:F2}s ({committedPct:F0}%)");
Console.WriteLine($"Re-transcription passes      : {stream.Passes}  (every {StepSeconds:F2}s while recording)");
Console.WriteLine($"CPU spent DURING recording  : {stream.RecordingInferenceMs,8:F0} ms total inference (the cost of streaming)");
Console.WriteLine($"Avg pass time               : {(stream.Passes > 0 ? stream.RecordingInferenceMs / stream.Passes : 0),8:F0} ms  (must be < {StepSeconds * 1000:F0} ms to keep up real-time)");
Console.WriteLine();
Console.WriteLine("---- Baseline transcript ----");
Console.WriteLine(baselineText);
Console.WriteLine("\n---- Streaming transcript (committed + tail) ----");
Console.WriteLine(stream.FinalText);
Console.WriteLine("\n(Eyeball the two transcripts: do they match? streaming may differ at chunk seams.)");
Console.WriteLine("=========================================");
return 0;

// ------------------------------------------------------------------------------------------

StreamingResult RunStreaming(WhisperProcessor proc, float[] all, double stepSeconds)
{
    int stepSamples = (int)(stepSeconds * SampleRate);
    int committedSegs = 0;       // how many leading segments are locked in
    int committedIndex = 0;      // sample index up to which audio is committed
    double committedSeconds = 0;
    var committedText = new List<string>();
    List<Seg> prev = [];
    int passes = 0;
    double recordingInferenceMs = 0;

    // Reveal the clip in real-time-ish steps, re-transcribing the audio-so-far each step.
    for (int visibleEnd = stepSamples; visibleEnd < all.Length; visibleEnd += stepSamples)
    {
        Thread.Sleep((int)(stepSeconds * 1000)); // simulate audio arriving at wall-clock speed

        var psw = Stopwatch.StartNew();
        List<Seg> cur = Transcribe(proc, all.AsSpan(0, visibleEnd));
        recordingInferenceMs += psw.Elapsed.TotalMilliseconds;
        passes++;

        // LocalAgreement-2: a segment is stable once two consecutive passes agree on it.
        // Never trust the final segment of a pass -- it is still growing as audio arrives.
        int comparable = Math.Min(prev.Count, cur.Count - 1);
        int agreed = 0;
        while (agreed < comparable && Normalize(prev[agreed].Text) == Normalize(cur[agreed].Text))
        {
            agreed++;
        }

        if (agreed > committedSegs)
        {
            for (int i = committedSegs; i < agreed; i++)
            {
                committedText.Add(cur[i].Text);
            }
            committedSegs = agreed;
            committedSeconds = cur[agreed - 1].End;
            committedIndex = Math.Min(all.Length, (int)(committedSeconds * SampleRate));
            Console.WriteLine($"  [t={visibleEnd / (double)SampleRate:F2}s] committed {committedSegs} seg(s), up to {committedSeconds:F2}s");
        }

        prev = cur;
    }

    // RELEASE: everything after the last committed point is the tail. Only it must be
    // transcribed now -- this is the latency the user actually perceives.
    var rsw = Stopwatch.StartNew();
    List<Seg> tail = Transcribe(proc, all.AsSpan(committedIndex, all.Length - committedIndex));
    double releaseMs = rsw.Elapsed.TotalMilliseconds;

    string final = JoinText(committedText.Select(t => new Seg(t, 0, 0)).ToList());
    string tailText = JoinText(tail);
    final = (final + " " + tailText).Trim();

    return new StreamingResult(releaseMs, committedSeconds, committedSegs, passes, recordingInferenceMs, final);
}

static List<Seg> Transcribe(WhisperProcessor proc, ReadOnlySpan<float> samples)
{
    // ProcessAsync is the only async entry; drive it synchronously here -- this is a script.
    float[] copy = samples.ToArray();
    var segs = new List<Seg>();
    var task = Task.Run(async () =>
    {
        await foreach (SegmentData s in proc.ProcessAsync(copy))
        {
            segs.Add(new Seg(s.Text, s.Start.TotalSeconds, s.End.TotalSeconds));
        }
    });
    task.GetAwaiter().GetResult();
    return segs;
}

static string JoinText(List<Seg> segs) => string.Concat(segs.Select(s => s.Text)).Trim();

static string Normalize(string s) => s.Trim().ToLowerInvariant();

static float[] CaptureFromMic()
{
    if (WaveInEvent.DeviceCount == 0)
    {
        Console.WriteLine("No microphone found.");
        return [];
    }

    using var buffer = new MemoryStream();
    using var waveIn = new WaveInEvent { WaveFormat = new WaveFormat(SampleRate, 16, 1) };
    waveIn.DataAvailable += (_, e) => buffer.Write(e.Buffer, 0, e.BytesRecorded);
    using var stopped = new ManualResetEventSlim(false);
    waveIn.RecordingStopped += (_, _) => stopped.Set();

    Console.WriteLine("Press ENTER to START recording (speak a sentence or two)...");
    Console.ReadLine();
    waveIn.StartRecording();
    Console.WriteLine("Recording... press ENTER to STOP.");
    Console.ReadLine();
    waveIn.StopRecording();
    stopped.Wait();

    return PcmToFloat(buffer.ToArray());
}

static float[] LoadWav(string path)
{
    Console.WriteLine($"Loading WAV: {path}");
    using var reader = new WaveFileReader(path);
    if (reader.WaveFormat.SampleRate != SampleRate || reader.WaveFormat.Channels != 1)
    {
        Console.WriteLine($"WARNING: expected 16 kHz mono, got {reader.WaveFormat.SampleRate} Hz / {reader.WaveFormat.Channels}ch. Results may be off.");
    }

    using var ms = new MemoryStream();
    reader.CopyTo(ms);
    return PcmToFloat(ms.ToArray());
}

static float[] PcmToFloat(byte[] pcm)
{
    int count = pcm.Length / 2;
    var samples = new float[count];
    for (int i = 0; i < count; i++)
    {
        short sample = (short)(pcm[i * 2] | (pcm[i * 2 + 1] << 8));
        samples[i] = sample / 32768f;
    }
    return samples;
}

static string ResolveModelPath()
{
    string localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
    return Path.Combine(localAppData, "Bishop", "Flow", "models", "ggml-small.en.bin");
}

static string DescribeBackend(RuntimeLibrary? library) => library switch
{
    RuntimeLibrary.Cuda12 => "GPU (CUDA)",
    RuntimeLibrary.Vulkan => "GPU (Vulkan)",
    RuntimeLibrary.CoreML => "GPU (CoreML)",
    RuntimeLibrary.OpenVino => "OpenVINO",
    RuntimeLibrary.Cpu => "CPU",
    RuntimeLibrary.CpuNoAvx => "CPU (no AVX)",
    _ => "unknown",
};

internal readonly record struct Seg(string Text, double Start, double End);

internal readonly record struct StreamingResult(
    double ReleaseMs,
    double CommittedSeconds,
    int CommittedSegments,
    int Passes,
    double RecordingInferenceMs,
    string FinalText);
