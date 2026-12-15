using System.Text.Json;

namespace Wafl.Settings;

/// <summary>
/// The glossary and replacements as one file, for <c>Export…</c> on the Words tab and to bring into
/// another PC's Wafl with <c>Import…</c>. Either list may be missing from a file someone writes by hand.
/// </summary>
internal sealed record SharedWords(List<string>? Glossary, List<ReplacementRule>? Replacements);

/// <summary>
/// What importing a <see cref="SharedWords"/> file would do to the lists in the form: what's new to add,
/// and what's already there. Nothing of the user's is changed or removed, so a replacement for the same
/// words with a different fix keeps the user's own and is only counted in <see cref="DifferingRules"/>.
/// </summary>
internal sealed record WordsImport(
    List<string> NewTerms,
    int TermCount,
    List<ReplacementRule> NewRules,
    int RuleCount,
    int DifferingRules);

/// <summary>Reads, writes and merges <see cref="SharedWords"/> files. Pure, so it's unit-tested.</summary>
internal static class WordsTransfer
{
    private static readonly JsonSerializerOptions SerializerOptions = new() { WriteIndented = true };

    /// <summary>The file's text: both lists, cleaned as they would be on save.</summary>
    public static string Write(IEnumerable<string> glossary, IEnumerable<ReplacementRule> replacements) =>
        JsonSerializer.Serialize(
            new SharedWords(
                GlossaryFormLogic.Parse(string.Join('\n', glossary)),
                ReplacementsFormLogic.Parse(replacements)),
            SerializerOptions);

    /// <summary>The file's lists, or <c>null</c> if it isn't JSON or has neither list in it.</summary>
    public static SharedWords? Read(string json)
    {
        try
        {
            SharedWords? words = JsonSerializer.Deserialize<SharedWords>(
                json, new JsonSerializerOptions { PropertyNameCaseInsensitive = true });
            return words is { Glossary: null, Replacements: null } ? null : words;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    /// <summary>
    /// Compares <paramref name="imported"/> with the form's current lists. A term is new unless the
    /// glossary has it in any case; a replacement is new unless one replaces the same words (ignoring
    /// case and spacing), and it differs when that one writes something else or joins differently.
    /// </summary>
    public static WordsImport Compare(SharedWords imported, string glossaryText, IEnumerable<ReplacementRule> rows)
    {
        List<string> glossary = GlossaryFormLogic.Parse(glossaryText);
        List<string> importedTerms = GlossaryFormLogic.Parse(string.Join('\n', imported.Glossary ?? []));
        var known = new HashSet<string>(glossary, StringComparer.OrdinalIgnoreCase);
        List<string> newTerms = [.. importedTerms.Where(term => !known.Contains(term))];

        Dictionary<string, ReplacementRule> current = ReplacementsFormLogic.Parse(rows)
            .ToDictionary(rule => rule.Replace, StringComparer.OrdinalIgnoreCase);
        List<ReplacementRule> importedRules = ReplacementsFormLogic.Parse(imported.Replacements ?? []);
        List<ReplacementRule> newRules = [.. importedRules.Where(rule => !current.ContainsKey(rule.Replace))];
        int differing = importedRules.Count(rule =>
            current.TryGetValue(rule.Replace, out ReplacementRule? mine) && (mine.With != rule.With || mine.Join != rule.Join));

        return new WordsImport(newTerms, importedTerms.Count, newRules, importedRules.Count, differing);
    }

    /// <summary>The Glossary checkbox's label: "Glossary: 12 terms, 4 new to you".</summary>
    public static string DescribeGlossary(WordsImport import) =>
        $"Glossary: {Plural(import.TermCount, "term")}{NewOf(import.NewTerms.Count, import.TermCount)}";

    /// <summary>
    /// The Replacements checkbox's label: "Replacements: 8, 3 new to you; 1 is different in yours, which is
    /// kept".
    /// </summary>
    public static string DescribeReplacements(WordsImport import)
    {
        string text = $"Replacements: {import.RuleCount}{NewOf(import.NewRules.Count, import.RuleCount)}";
        return import.DifferingRules switch
        {
            0 => text,
            1 => $"{text}; 1 is different in yours, which is kept",
            int n => $"{text}; {n} are different in yours, which are kept",
        };
    }

    /// <summary>The line after importing: what was added, and that Save keeps it.</summary>
    public static string DescribeImported(int terms, int rules)
    {
        if (terms == 0 && rules == 0)
        {
            return "Nothing new to add.";
        }

        string added = (terms, rules) switch
        {
            (0, _) => Plural(rules, "replacement"),
            (_, 0) => Plural(terms, "glossary term"),
            _ => $"{Plural(terms, "glossary term")} and {Plural(rules, "replacement")}",
        };
        return $"Added {added}. Save to keep them.";
    }

    private static string NewOf(int added, int total) =>
        total == 0 ? string.Empty
        : added == 0 ? ", all already in yours"
        : added == total ? ", all new to you"
        : $", {added} new to you";

    private static string Plural(int count, string noun) => count == 1 ? $"1 {noun}" : $"{count} {noun}s";
}
