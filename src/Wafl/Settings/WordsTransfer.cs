namespace Wafl.Settings;

/// <summary>
/// The Words tab's lines for <c>Import…</c>: what a file would add, and what it added. The reading,
/// comparing and merging are <see cref="WordsDocument"/>'s, shared with the sync server. Pure, so it's
/// unit-tested.
/// </summary>
internal static class WordsTransfer
{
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
