// AsrBench — spike harness comparing local ASR engines for Bishop.Flow.
//
//   AsrBench <engine> --data <LibriSpeech test-other dir> --models <sherpa models dir>
//            [--whisper-models <ggml dir>] [--threads N] [--per-speaker N] [--out results]
//
// Each engine runs in its own process (Whisper.net's runtime choice is process-global). For every
// utterance it transcribes three conditions — clean, fast (1.3x speed) and noisy (10 dB SNR white
// noise) — padded with 200 ms of silence either side, as Bishop.Flow now does. It writes one JSON
// line per transcription plus a summary line with WER and latency per condition.

using System.Diagnostics;
using System.Text.Json;
using AsrBench;

var opts = Options.Parse(args);
var utterances = Corpus.Load(opts.DataDir, opts.PerSpeaker);
Console.Error.WriteLine($"{utterances.Count} utterances, engine {opts.Engine}, threads {opts.Threads}");

using IEngine engine = Engines.Create(opts);

// Warm-up: first inference pays graph/kernel set-up costs that a warm app never sees.
engine.Transcribe(Conditions.Pad(utterances[0].Samples));

Directory.CreateDirectory(opts.OutDir);
string outPath = Path.Combine(opts.OutDir, $"{opts.Engine}.jsonl");
await using var output = new StreamWriter(outPath);

var stats = new Dictionary<string, (int Errors, int Words, List<double> Ms, double AudioSec)>();
foreach (string condition in Conditions.Names)
{
    stats[condition] = (0, 0, [], 0);
}

int n = 0;
foreach (Utterance u in utterances)
{
    foreach (string condition in Conditions.Names)
    {
        float[] audio = Conditions.Pad(Conditions.Apply(condition, u.Samples, u.Id));
        var sw = Stopwatch.StartNew();
        EngineResult result = engine.Transcribe(audio);
        sw.Stop();

        double latencyMs = result.LatencyMs ?? sw.Elapsed.TotalMilliseconds;
        var (errors, words) = Wer.Count(u.Reference, result.Text);
        var s = stats[condition];
        s.Ms.Add(latencyMs);
        stats[condition] = (s.Errors + errors, s.Words + words, s.Ms, s.AudioSec + audio.Length / 16000.0);

        await output.WriteLineAsync(JsonSerializer.Serialize(new
        {
            engine = opts.Engine, id = u.Id, condition, reference = u.Reference, hypothesis = result.Text,
            errors, words, latencyMs, audioSec = audio.Length / 16000.0,
        }));
    }

    if (++n % 20 == 0)
    {
        Console.Error.WriteLine($"  {n}/{utterances.Count}");
    }
}

foreach (var (condition, s) in stats)
{
    var sorted = s.Ms.Order().ToList();
    var summary = new
    {
        summary = true, engine = opts.Engine, condition, threads = opts.Threads,
        wer = Math.Round(100.0 * s.Errors / s.Words, 2),
        meanMs = Math.Round(sorted.Average()), p90Ms = Math.Round(sorted[(int)(sorted.Count * 0.9)]),
        rtf = Math.Round(sorted.Sum() / 1000 / s.AudioSec, 3), clips = sorted.Count,
    };
    string line = JsonSerializer.Serialize(summary);
    await output.WriteLineAsync(line);
    Console.WriteLine(line);
}
