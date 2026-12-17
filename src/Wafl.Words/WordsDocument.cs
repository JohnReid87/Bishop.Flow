using System.Text.Json;

namespace Wafl.Words;

/// <summary>
/// Which side keeps its replacement when both have one for the same words but write something
/// different: <see cref="Current"/> (the lists being added to) or <see cref="Incoming"/> (the lists
/// being brought in).
/// </summary>
public enum MergeWinner
{
    Current,
    Incoming,
}

/// <summary>
/// What bringing one set of words into another would do: what's new to add, how many there were, and
/// where both have a replacement for the same words that writes something different. Nothing is
/// removed; <see cref="ChangedRules"/> holds the incoming rules that take over from current ones, and is
/// empty when the current side wins.
/// </summary>
public sealed record WordsImport(
    List<string> NewTerms,
    int TermCount,
    List<ReplacementRule> NewRules,
    int RuleCount,
    int DifferingRules,
    List<ReplacementRule> ChangedRules);

/// <summary>
/// Reads, writes, compares and merges <see cref="SharedWords"/> documents, the format the app and the
/// sync server share; sync merges with <see cref="Compare"/> and <see cref="Merge"/>. Pure, so it's
/// unit-tested.
/// </summary>
public static class WordsDocument
{
    /// <summary>
    /// The largest document the sync server accepts, in bytes. Thousands of terms and rules fit; it's
    /// there so an account can't be used to store anything else.
    /// </summary>
    public const int MaxBytes = 256 * 1024;

    private static readonly JsonSerializerOptions WriteOptions = new() { WriteIndented = true };
    private static readonly JsonSerializerOptions ReadOptions = new() { PropertyNameCaseInsensitive = true };

    /// <summary>The document's text: both lists, cleaned as they would be on save.</summary>
    public static string Write(IEnumerable<string> glossary, IEnumerable<ReplacementRule> replacements) =>
        JsonSerializer.Serialize(
            new SharedWords(WordLists.CleanTerms(glossary), WordLists.CleanRules(replacements)),
            WriteOptions);

    /// <summary>The document's lists, or <c>null</c> if it isn't JSON in this shape or has neither list in it.</summary>
    public static SharedWords? Read(string json)
    {
        try
        {
            SharedWords? words = JsonSerializer.Deserialize<SharedWords>(json, ReadOptions);
            return words is null or { Glossary: null, Replacements: null } || HasNulls(words) ? null : words;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    /// <summary>
    /// Compares <paramref name="incoming"/> with the current lists. A term is new unless the current
    /// glossary has it in any case; a replacement is new unless one replaces the same words (ignoring
    /// case and spacing), and it differs when that one writes something else or joins differently.
    /// <paramref name="winner"/> says whose differing replacement is kept.
    /// </summary>
    public static WordsImport Compare(
        SharedWords incoming,
        IEnumerable<string> glossary,
        IEnumerable<ReplacementRule> replacements,
        MergeWinner winner = MergeWinner.Current)
    {
        var known = new HashSet<string>(WordLists.CleanTerms(glossary), StringComparer.OrdinalIgnoreCase);
        List<string> incomingTerms = WordLists.CleanTerms(incoming.Glossary ?? []);
        List<string> newTerms = [.. incomingTerms.Where(term => !known.Contains(term))];

        Dictionary<string, ReplacementRule> current = WordLists.CleanRules(replacements)
            .ToDictionary(rule => rule.Replace, StringComparer.OrdinalIgnoreCase);
        List<ReplacementRule> incomingRules = WordLists.CleanRules(incoming.Replacements ?? []);
        List<ReplacementRule> newRules = [.. incomingRules.Where(rule => !current.ContainsKey(rule.Replace))];
        List<ReplacementRule> differing = [.. incomingRules.Where(rule =>
            current.TryGetValue(rule.Replace, out ReplacementRule? mine) && (mine.With != rule.With || mine.Join != rule.Join))];

        return new WordsImport(
            newTerms,
            incomingTerms.Count,
            newRules,
            incomingRules.Count,
            differing.Count,
            winner == MergeWinner.Incoming ? differing : []);
    }

    /// <summary>
    /// The current lists with <paramref name="import"/> applied: its new terms and rules added after
    /// the current ones, and its changed rules put in place of the ones they take over from.
    /// </summary>
    public static SharedWords Merge(
        IEnumerable<string> glossary, IEnumerable<ReplacementRule> replacements, WordsImport import)
    {
        Dictionary<string, ReplacementRule> changed = import.ChangedRules
            .ToDictionary(rule => rule.Replace, StringComparer.OrdinalIgnoreCase);
        List<ReplacementRule> rules = [.. WordLists.CleanRules(replacements)
            .Select(rule => changed.GetValueOrDefault(rule.Replace, rule)), .. import.NewRules];
        return new SharedWords([.. WordLists.CleanTerms(glossary), .. import.NewTerms], rules);
    }

    // System.Text.Json fills a list with nulls from "[null]" and a rule with null sides from "{}", which
    // the rest of the app would trip over, so such a document isn't one.
    private static bool HasNulls(SharedWords words) =>
        words.Glossary?.Any(term => term is null) == true
        || words.Replacements?.Any(rule => rule is null || rule.Replace is null || rule.With is null) == true;
}
