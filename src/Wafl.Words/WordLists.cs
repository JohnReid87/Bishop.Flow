namespace Wafl.Words;

/// <summary>Cleans the glossary and replacements the way they're saved. Pure.</summary>
public static class WordLists
{
    /// <summary>
    /// Trims each term, drops blanks, and removes case-insensitive duplicates while keeping the first
    /// one's order and casing.
    /// </summary>
    public static List<string> CleanTerms(IEnumerable<string> terms)
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var cleaned = new List<string>();
        foreach (string term in terms)
        {
            string trimmed = term.Trim();
            if (trimmed.Length > 0 && seen.Add(trimmed))
            {
                cleaned.Add(trimmed);
            }
        }

        return cleaned;
    }

    /// <summary>
    /// Trims both sides of each rule (collapsing the spaces inside <c>Replace</c>), drops rules with
    /// either side empty, and keeps only the first of rules whose <c>Replace</c> matches another ignoring
    /// case and spacing (the one the replacer would use anyway).
    /// </summary>
    public static List<ReplacementRule> CleanRules(IEnumerable<ReplacementRule> rules)
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var cleaned = new List<ReplacementRule>();
        foreach (ReplacementRule rule in rules)
        {
            string replace = CollapseSpaces(rule.Replace);
            string with = rule.With.Trim();
            if (replace.Length > 0 && with.Length > 0 && seen.Add(replace))
            {
                cleaned.Add(new ReplacementRule(replace, with, rule.Join));
            }
        }

        return cleaned;
    }

    private static string CollapseSpaces(string text) =>
        string.Join(' ', text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
}
