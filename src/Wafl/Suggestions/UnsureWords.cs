using Wafl.Transcription;

namespace Wafl.Suggestions;

/// <summary>
/// The words the speech model has been unsure of, by <see cref="UnsureWordRules.Key"/>: what's kept on
/// disk for replacement suggestions. Only flagged words and their counts, never transcripts: a word is
/// only counted at all once the model has been unsure of it.
/// </summary>
internal sealed class UnsureWords
{
    public Dictionary<string, UnsureWord> Words { get; set; } = new(StringComparer.Ordinal);
}

/// <summary>One word the model has been unsure of, and what's been decided about it.</summary>
internal sealed record UnsureWord
{
    /// <summary>How the model last wrote it when unsure, e.g. <c>UberP</c>.</summary>
    public string Spelling { get; init; } = "";

    /// <summary>Times it's appeared since it was first unsure (sure or not).</summary>
    public int Uses { get; init; }

    /// <summary>Times the model was unsure of it.</summary>
    public int Unsure { get; init; }

    /// <summary>Dictations it was unsure of it in.</summary>
    public int UnsureDictations { get; init; }

    /// <summary>Whether the Windows spell checker accepts <see cref="Spelling"/>, once checked (null
    /// before). A real word is never suggested: replacements are for the model's invented spellings.</summary>
    public bool? RealWord { get; init; }

    /// <summary>Whether the user has been told about it as a suggestion.</summary>
    public bool Notified { get; init; }

    /// <summary>Whether the user dismissed the suggestion; it's never offered again.</summary>
    public bool Dismissed { get; init; }

    /// <summary>When it last appeared, so the oldest can be dropped past <see cref="UnsureWordRules.MaxWords"/>.</summary>
    public DateTimeOffset LastSeen { get; init; }
}

/// <summary>A word offered on the Words tab as a replacement to add.</summary>
internal sealed record ReplacementSuggestion(string Key, string Spelling, int Unsure, int Uses)
{
    /// <summary>"Unsure 3 of 4 times", under the word.</summary>
    public string Detail => $"Unsure {Unsure} of {Uses} {(Uses == 1 ? "time" : "times")}";
}

/// <summary>
/// The rule behind replacement suggestions, measured with <c>bench.ps1 uncertain</c> (Dec 2026): a word
/// is suggested once the model has been under <see cref="Below"/> sure of it in at least
/// <see cref="MinDictations"/> dictations and in at least half the times it's appeared since, and it isn't
/// a real word, a single letter, or already a replacement or glossary term.
/// </summary>
internal static class UnsureWordRules
{
    /// <summary>Under this confidence the model counts as unsure of a word.</summary>
    public const double Below = 0.7;

    /// <summary>Dictations a word must be unsure in: one-offs (a mumble, a made-up word) aren't suggested.</summary>
    public const int MinDictations = 2;

    /// <summary>The most words kept; past it the least recently seen undecided ones are dropped.</summary>
    public const int MaxWords = 1000;

    private static readonly char[] EdgePunctuation = ['.', ',', '?', '!', ';', ':', '"', '\'', '(', ')', '…'];

    /// <summary>The comparison key for a word: lower-cased, surrounding punctuation trimmed.</summary>
    public static string Key(string word) => word.Trim(EdgePunctuation).ToLowerInvariant();

    /// <summary>
    /// Counts one dictation's <paramref name="words"/> into <paramref name="log"/>: every unsure word,
    /// and every use of a word already being counted. A word the model was sure of and hasn't been
    /// unsure of before isn't recorded.
    /// </summary>
    public static void Record(UnsureWords log, IReadOnlyList<ScoredWord> words, DateTimeOffset now)
    {
        foreach (var group in words.GroupBy(word => Key(word.Text)).Where(group => group.Key.Length > 0))
        {
            var unsure = group.Where(word => word.Confidence < Below).ToList();
            log.Words.TryGetValue(group.Key, out UnsureWord? entry);
            if (entry is null && unsure.Count == 0)
            {
                continue;
            }

            entry ??= new UnsureWord();
            log.Words[group.Key] = entry with
            {
                Spelling = unsure.Count > 0 ? unsure[^1].Text.Trim(EdgePunctuation) : entry.Spelling,
                Uses = entry.Uses + group.Count(),
                Unsure = entry.Unsure + unsure.Count,
                UnsureDictations = entry.UnsureDictations + (unsure.Count > 0 ? 1 : 0),
                LastSeen = now,
            };
        }

        Prune(log);
    }

    /// <summary>Whether <paramref name="word"/>'s counts meet the rule (the filters aside).</summary>
    public static bool MeetsCounts(UnsureWord word) =>
        word.UnsureDictations >= MinDictations && word.Unsure * 2 >= word.Uses;

    /// <summary>
    /// Whether <paramref name="word"/> is offered: its counts meet the rule, it's checked and isn't a real
    /// word, it isn't dismissed or a single letter, and no replacement or glossary term already covers it.
    /// </summary>
    public static bool IsSuggested(string key, UnsureWord word, ISet<string> covered) =>
        MeetsCounts(word) && word.RealWord == false && !word.Dismissed && key.Length > 1 && !covered.Contains(key);

    /// <summary>The words a replacement's Replace side or a glossary term already covers, as keys.</summary>
    public static HashSet<string> Covered(IEnumerable<string> replaceSides, IEnumerable<string> glossaryTerms) =>
        [.. replaceSides.Concat(glossaryTerms).Select(Key)];

    // Dismissed and decided words are kept (so a dismissal sticks); the rest go oldest first.
    private static void Prune(UnsureWords log)
    {
        int excess = log.Words.Count - MaxWords;
        if (excess <= 0)
        {
            return;
        }

        foreach (string key in log.Words
                     .Where(pair => !pair.Value.Dismissed && !pair.Value.Notified)
                     .OrderBy(pair => pair.Value.LastSeen)
                     .Take(excess)
                     .Select(pair => pair.Key)
                     .ToList())
        {
            log.Words.Remove(key);
        }
    }
}
