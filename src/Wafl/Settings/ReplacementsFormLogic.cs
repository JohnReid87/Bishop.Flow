namespace Wafl.Settings;

/// <summary>
/// One editable row of the replacements table in <see cref="SettingsWindow"/>. Mutable so the row's two
/// text boxes can bind to it; turned into <see cref="ReplacementRule"/>s on save.
/// </summary>
internal sealed class ReplacementRow
{
    public string Replace { get; set; } = string.Empty;

    public string With { get; set; } = string.Empty;
}

/// <summary>
/// View-independent replacements logic backing <see cref="SettingsWindow"/>: turns the table's rows
/// into clean rules and describes them for the live hint. Pure and unit-testable, like
/// <see cref="GlossaryFormLogic"/>.
/// </summary>
internal static class ReplacementsFormLogic
{
    /// <summary>
    /// Turns the table into rules: trims both sides, drops rows with either side empty, and keeps only
    /// the first of rows whose <c>Replace</c> matches another ignoring case and spacing (the one the
    /// replacer would use anyway).
    /// </summary>
    internal static List<ReplacementRule> Parse(IEnumerable<ReplacementRule> rows)
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var rules = new List<ReplacementRule>();
        foreach (ReplacementRule row in rows)
        {
            string replace = CollapseSpaces(row.Replace);
            string with = row.With.Trim();
            if (replace.Length > 0 && with.Length > 0 && seen.Add(replace))
            {
                rules.Add(new ReplacementRule(replace, with));
            }
        }

        return rules;
    }

    /// <summary>
    /// The status line under the table: whether replacements are off, how many are in use, and, so a
    /// half-filled row isn't silently lost, how many rows are ignored for having an empty side.
    /// </summary>
    internal static string DescribeHint(IReadOnlyList<ReplacementRule> rows, bool enabled)
    {
        if (!enabled)
        {
            return "Replacements are off.";
        }

        int count = Parse(rows).Count;
        int incomplete = rows.Count(row => (row.Replace.Trim().Length == 0) != (row.With.Trim().Length == 0));
        string ignored = incomplete switch
        {
            0 => string.Empty,
            1 => " 1 row is missing a side and is ignored.",
            _ => $" {incomplete} rows are missing a side and are ignored.",
        };

        if (count == 0)
        {
            return $"Add a word as Wafl writes it, and what to write instead.{ignored}";
        }

        string rules = count == 1 ? "1 replacement" : $"{count} replacements";
        return $"{rules}. They cost no time.{ignored}";
    }

    private static string CollapseSpaces(string text) =>
        string.Join(' ', text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
}
