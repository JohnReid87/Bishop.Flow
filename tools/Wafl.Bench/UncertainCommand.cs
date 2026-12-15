using Wafl.Clips;
using Wafl.Infrastructure;
using Wafl.Suggestions;
using Wafl.Transcription;

namespace Wafl.Bench;

/// <summary>
/// <c>uncertain</c>: transcribes every clip, scoring how sure the model was of each word, then shows the
/// words the replacement-suggestion rule would offer (<see cref="UncertainWords"/>) and, over reviewed
/// clips, how well low confidence picks out real mistakes, threshold by threshold, and the mistakes it
/// can't see because the model was sure of them.
/// </summary>
internal static class UncertainCommand
{
    private static readonly double[] Thresholds = [0.5, 0.6, 0.7, 0.8, 0.9];

    public static async Task<int> RunAsync(ClipLibrary library, AppPaths paths, BenchOptions options)
    {
        IReadOnlyList<(string Id, SavedClip Clip)> clips = library.List();
        if (clips.Count == 0)
        {
            Console.WriteLine($"No clips in {library.DirectoryPath}.");
            return 1;
        }

        (ParakeetTranscriptionService? loaded, ParakeetModel model, _) = await RunCommand.LoadAsync(paths, options);
        if (loaded is null)
        {
            return 1;
        }

        using ParakeetTranscriptionService service = loaded;
        Console.WriteLine($"Scoring {clips.Count} clips on {await service.BackendDescription}…");

        var scored = new List<ScoredClip>();
        foreach ((string id, SavedClip clip) in clips)
        {
            if (await service.TranscribeScoredAsync(library.ReadAudio(id)) is not { } result || result.Words.Count == 0)
            {
                continue;
            }

            bool[]? wrong = clip.ScoredReference() is not { } reference
                ? null
                : WordErrors.WrongWords(reference, [.. result.Words.Select(w => w.Text)]);
            scored.Add(new ScoredClip(id, result.Words, wrong));
        }

        double below = options.Below / 100.0;
        int words = scored.Sum(c => c.Words.Count);
        Console.WriteLine(
            $"{scored.Count} clips with speech, {words} words; " +
            $"{scored.Sum(c => c.Words.Count(w => w.Confidence < below))} under {options.Below}% confidence.");

        IReadOnlyList<UncertainWord> suggestions = UncertainWords.Suggest(scored, below, options.MinClips, minShare: 0.5);
        using (WindowsDictionary? dictionary = WindowsDictionary.Open())
        {
            if (dictionary is null)
            {
                Console.WriteLine("(The Windows spell checker isn't available, so real words aren't left out.)");
                PrintSuggestions("Would suggest", suggestions, options);
            }
            else
            {
                (IReadOnlyList<UncertainWord> kept, IReadOnlyList<UncertainWord> leftOut) =
                    UncertainWords.LeaveOutRealWords(suggestions, dictionary.IsWord);
                PrintSuggestions("Would suggest", kept, options);
                PrintSuggestions($"Left out as real words ({dictionary.Language} spell checker) or single letters", leftOut, options);
            }
        }

        int reviewed = scored.Count(c => c.Wrong is not null);
        if (reviewed == 0)
        {
            Console.WriteLine();
            Console.WriteLine("No clips reviewed, so there's nothing to say which words were really wrong. Run: bench.ps1 review");
            return 0;
        }

        PrintScores(UncertainWords.Score(scored, Thresholds), reviewed);
        PrintConfidentMistakes(UncertainWords.ConfidentMistakes(scored, below), options.Below);
        return 0;
    }

    private static void PrintSuggestions(string heading, IReadOnlyList<UncertainWord> suggestions, BenchOptions options)
    {
        Console.WriteLine();
        Console.WriteLine(
            $"{heading} ({suggestions.Count}): under {options.Below}% in {options.MinClips}+ clips and in half or more of their uses");
        if (suggestions.Count == 0)
        {
            Console.WriteLine("  (none)");
            return;
        }

        Console.WriteLine($"  {"Word",-20} {"Unsure",8} {"Clips",6} {"Avg",5}  {"Really wrong",-13} Written as");
        foreach (UncertainWord s in suggestions)
        {
            string wrong = s.ReviewedLow == 0 ? "not reviewed" : $"{s.ReviewedLowWrong}/{s.ReviewedLow}";
            Console.WriteLine(
                $"  {Cut(s.Word, 20),-20} {$"{s.Low}/{s.Total}",8} {s.Clips,6} {s.AverageConfidence,5:P0}  {wrong,-13} " +
                string.Join(", ", s.Spellings.Take(4)));
        }
    }

    private static void PrintScores(IReadOnlyList<ThresholdScore> scores, int reviewed)
    {
        Console.WriteLine();
        Console.WriteLine($"On the {reviewed} reviewed clips, every word under each threshold:");
        Console.WriteLine($"  {"Under",6} {"Flagged",8} {"Really wrong",13} {"Mistakes caught",16}");
        foreach (ThresholdScore s in scores)
        {
            Console.WriteLine(
                $"  {s.Below,6:P0} {s.Flagged,8} {Share(s.FlaggedWrong, s.Precision),13} {Share(s.FlaggedWrong, s.Recall, s.Wrong),16}");
        }
    }

    private static void PrintConfidentMistakes(IReadOnlyList<(string Word, int Count, double AverageConfidence)> mistakes, int below)
    {
        Console.WriteLine();
        Console.WriteLine($"Mistakes the model was sure of ({below}% or more), which confidence can't catch:");
        if (mistakes.Count == 0)
        {
            Console.WriteLine("  (none)");
            return;
        }

        foreach ((string word, int count, double confidence) in mistakes.Take(15))
        {
            Console.WriteLine($"  {Cut(word, 20),-20} {count,3}x  {confidence,5:P0}");
        }
    }

    private static string Share(int count, double? share, int? of = null) =>
        share is double s ? $"{count}{(of is int total ? $"/{total}" : "")} ({s:P0})" : "—";

    private static string Cut(string text, int width) => text.Length <= width ? text : text[..(width - 1)] + "…";
}
