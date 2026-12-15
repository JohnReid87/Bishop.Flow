using Wafl.Transcription;

namespace Wafl.Bench;

/// <summary>One clip's words as the model scored them, and which are wrong (null if not reviewed).</summary>
internal sealed record ScoredClip(string Id, IReadOnlyList<ScoredWord> Words, bool[]? Wrong);

/// <summary>
/// A word the model keeps being unsure of: how often it was below the threshold, in how many clips, out
/// of how often it appeared, and, among reviewed clips, how many of those unsure times it was really wrong.
/// </summary>
internal sealed record UncertainWord(
    string Word, IReadOnlyList<string> Spellings, int Low, int Total, int Clips, double AverageConfidence,
    int ReviewedLow, int ReviewedLowWrong);

/// <summary>How well "under this confidence" picks out real mistakes, over the reviewed clips.</summary>
internal sealed record ThresholdScore(double Below, int Flagged, int FlaggedWrong, int Wrong)
{
    /// <summary>Of the words flagged, the share really wrong; null with none flagged.</summary>
    public double? Precision => Flagged == 0 ? null : (double)FlaggedWrong / Flagged;

    /// <summary>Of the real mistakes, the share flagged; null with none.</summary>
    public double? Recall => Wrong == 0 ? null : (double)FlaggedWrong / Wrong;
}

/// <summary>
/// The rule the app's replacement suggestions would use, run over saved clips: a word is suggested once
/// it's been under the confidence threshold in at least <c>minClips</c> different clips and in at least
/// <c>minShare</c> of the times it appears. Words are compared ignoring case and surrounding punctuation.
/// </summary>
internal static class UncertainWords
{
    private static readonly char[] EdgePunctuation = ['.', ',', '?', '!', ';', ':', '"', '\'', '(', ')', '…'];

    /// <summary>The comparison key for a word: lower-cased, surrounding punctuation trimmed.</summary>
    public static string Key(string word) => word.Trim(EdgePunctuation).ToLowerInvariant();

    /// <summary>The words the rule would suggest, most often unsure first.</summary>
    public static IReadOnlyList<UncertainWord> Suggest(
        IReadOnlyList<ScoredClip> clips, double below, int minClips, double minShare)
    {
        var uses = clips
            .SelectMany(clip => clip.Words.Select((word, i) => (
                Clip: clip.Id,
                Word: word,
                Wrong: clip.Wrong is { } wrong ? wrong[i] : (bool?)null)))
            .Where(use => Key(use.Word.Text).Length > 0)
            .GroupBy(use => Key(use.Word.Text));

        var suggestions = new List<UncertainWord>();
        foreach (var group in uses)
        {
            var low = group.Where(use => use.Word.Confidence < below).ToList();
            int lowClips = low.Select(use => use.Clip).Distinct().Count();
            int total = group.Count();
            if (lowClips < minClips || low.Count < minShare * total)
            {
                continue;
            }

            suggestions.Add(new UncertainWord(
                group.Key,
                [.. low.Select(use => use.Word.Text.Trim(EdgePunctuation)).Distinct()],
                low.Count,
                total,
                lowClips,
                low.Average(use => use.Word.Confidence),
                low.Count(use => use.Wrong is not null),
                low.Count(use => use.Wrong == true)));
        }

        return [.. suggestions.OrderByDescending(s => s.Low).ThenBy(s => s.AverageConfidence)];
    }

    /// <summary>
    /// Splits <paramref name="suggestions"/> into those kept and those left out for being a real word as
    /// written (by <paramref name="isWord"/>, any of its spellings) or a single letter: a replacement is
    /// for the model's invented spellings of the user's own words, not for words it spelled right.
    /// </summary>
    public static (IReadOnlyList<UncertainWord> Kept, IReadOnlyList<UncertainWord> LeftOut) LeaveOutRealWords(
        IReadOnlyList<UncertainWord> suggestions, Func<string, bool> isWord)
    {
        var kept = new List<UncertainWord>();
        var leftOut = new List<UncertainWord>();
        foreach (UncertainWord suggestion in suggestions)
        {
            bool real = suggestion.Word.Length == 1 || suggestion.Spellings.Any(isWord);
            (real ? leftOut : kept).Add(suggestion);
        }

        return (kept, leftOut);
    }

    /// <summary>For each threshold, how many reviewed words it flags, how many of those are wrong, and
    /// how many reviewed words are wrong in all.</summary>
    public static IReadOnlyList<ThresholdScore> Score(IReadOnlyList<ScoredClip> clips, IReadOnlyList<double> thresholds)
    {
        var reviewed = clips
            .Where(clip => clip.Wrong is not null)
            .SelectMany(clip => clip.Words.Select((word, i) => (word.Confidence, Wrong: clip.Wrong![i])))
            .ToList();
        int wrong = reviewed.Count(w => w.Wrong);

        return [.. thresholds.Select(t => new ThresholdScore(
            t,
            reviewed.Count(w => w.Confidence < t),
            reviewed.Count(w => w.Confidence < t && w.Wrong),
            wrong))];
    }

    /// <summary>Mistakes the model was sure of (at or over <paramref name="below"/>), most frequent first:
    /// what confidence can't catch, and Add replacement… is for.</summary>
    public static IReadOnlyList<(string Word, int Count, double AverageConfidence)> ConfidentMistakes(
        IReadOnlyList<ScoredClip> clips, double below) =>
        [.. clips
            .Where(clip => clip.Wrong is not null)
            .SelectMany(clip => clip.Words.Where((word, i) => clip.Wrong![i] && word.Confidence >= below))
            .GroupBy(word => Key(word.Text))
            .Where(group => group.Key.Length > 0)
            .Select(group => (group.Key, group.Count(), group.Average(word => word.Confidence)))
            .OrderByDescending(m => m.Item2)
            .ThenBy(m => m.Key, StringComparer.Ordinal)];
}
