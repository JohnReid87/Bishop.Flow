using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using SherpaOnnx;
using Wafl.Clips;
using Wafl.Transcription;

namespace Wafl.Bench;

/// <summary>
/// <c>compare</c>: runs the other speech engines (<see cref="OtherEngine.All"/>) over every saved clip
/// they haven't transcribed yet, keeping their text as second opinions for the review window, then
/// scores every engine, the app's included, against the reviewed clips.
/// </summary>
[ExcludeFromCodeCoverage]
internal static class CompareCommand
{
    public static async Task<int> RunAsync(ClipLibrary library, string benchFolder, BenchOptions options)
    {
        List<OtherEngine> engines = options.Engine is null
            ? [.. OtherEngine.All]
            : OtherEngine.Find(options.Engine) is { } one
                ? [one]
                : throw new BenchUsageException(
                    $"Unknown engine: {options.Engine}. Try {string.Join(", ", OtherEngine.All.Select(e => e.Id))}.");

        IReadOnlyList<(string Id, SavedClip Clip)> clips = library.List();
        var opinions = new SecondOpinions(Path.Combine(benchFolder, "compare"));
        int threads = options.Threads > 0 ? options.Threads : 8;

        foreach (OtherEngine engine in engines)
        {
            var pending = clips.Where(c => !opinions.Of(engine).ContainsKey(c.Id)).ToList();
            if (pending.Count == 0)
            {
                Console.WriteLine($"{engine.Name}: every clip already transcribed.");
                continue;
            }

            string folder = await OtherEngineModels.EnsureAsync(engine, Path.Combine(benchFolder, "models"));
            Console.WriteLine($"{engine.Name}: transcribing {pending.Count} clips on the {(options.Gpu ? "GPU" : $"CPU ({threads} threads)")}…");
            using OfflineRecognizer recognizer = OtherEngineModels.Load(engine, folder, threads, options.Gpu);
            int done = 0;
            foreach ((string id, _) in pending)
            {
                float[] samples = ParakeetTranscriptionService.ReadSamples(library.ReadAudio(id));
                var stopwatch = Stopwatch.StartNew();
                string text = OtherEngineModels.Transcribe(recognizer, samples);
                opinions.Set(engine, id, new OtherTranscript(text, stopwatch.Elapsed.TotalMilliseconds));
                if (++done % 20 == 0)
                {
                    opinions.Save(engine); // so an interrupted run keeps its progress
                    Console.WriteLine($"  {done} of {pending.Count}");
                }
            }

            opinions.Save(engine);
        }

        Report(clips, opinions);
        return 0;
    }

    /// <summary>Accuracy and speed per engine over the reviewed clips, and how many clips they disagree on.</summary>
    private static void Report(IReadOnlyList<(string Id, SavedClip Clip)> clips, SecondOpinions opinions)
    {
        var scored = clips.Where(c => c.Clip.ScoredReference() is not null).ToList();
        int unclear = clips.Count(c => c.Clip.Unclear);
        Console.WriteLine();
        Console.WriteLine($"Scored on {scored.Count} reviewed clips ({unclear} unclear left out).");
        Console.WriteLine($"{"Engine",-22} {"Clips",5} {"WER",8} {"Median",9}");

        Row("Wafl (as dictated)", scored.Select(c => (c.Clip.Transcript ?? "", c.Clip.Reference!, c.Clip.TranscribeMilliseconds)));
        foreach (OtherEngine engine in OtherEngine.All)
        {
            IReadOnlyDictionary<string, OtherTranscript> texts = opinions.Of(engine);
            Row(engine.Name, scored
                .Where(c => texts.ContainsKey(c.Id))
                .Select(c => (texts[c.Id].Text, c.Clip.Reference!, texts[c.Id].Milliseconds)));
        }

        int disagreed = clips.Count(c => !c.Clip.Unclear
            && opinions.For(c.Id, ReviewSession.StartingText(c.Clip)).Any(o => o.Differs));
        Console.WriteLine();
        Console.WriteLine($"{disagreed} of {clips.Count} clips have an engine that disagrees with their text.");
        Console.WriteLine("Review them with: bench.ps1 review --disagreements");
    }

    private static void Row(string name, IEnumerable<(string Text, string Reference, double Ms)> results)
    {
        var list = results.ToList();
        if (list.Count == 0)
        {
            Console.WriteLine($"{name,-22} {0,5} {"—",8} {"—",9}");
            return;
        }

        int errors = 0, words = 0;
        foreach ((string text, string reference, _) in list)
        {
            (int e, int w) = WordErrors.Count(reference, text);
            errors += e;
            words += w;
        }

        double median = list.Select(r => r.Ms).Order().ElementAt(list.Count / 2);
        string wer = words == 0 ? "—" : $"{100.0 * errors / words:F2}%";
        Console.WriteLine($"{name,-22} {list.Count,5} {wer,8} {median,7:F0}ms");
    }
}
