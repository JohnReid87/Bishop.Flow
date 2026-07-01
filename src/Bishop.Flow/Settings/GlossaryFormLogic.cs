using Bishop.Flow.Transcription;

namespace Bishop.Flow.Settings;

/// <summary>
/// View-independent glossary logic backing <see cref="SettingsWindow"/>: parses the glossary text box
/// into a clean term list and describes that list against the prompt budget for the live hint. Split out
/// of <see cref="SettingsFormLogic"/> so each stays small and focused; both are pure and unit-testable.
/// </summary>
internal static class GlossaryFormLogic
{
    /// <summary>
    /// Turns the glossary text box (one term per line) into a clean term list: trims each line, drops
    /// blanks, and removes case-insensitive duplicates while preserving the first occurrence's order and
    /// casing.
    /// </summary>
    internal static List<string> Parse(string text)
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var terms = new List<string>();
        foreach (string line in text.Split('\n'))
        {
            string trimmed = line.Trim();
            if (trimmed.Length > 0 && seen.Add(trimmed))
            {
                terms.Add(trimmed);
            }
        }

        return terms;
    }

    /// <summary>
    /// Describes the glossary box's term count against the prompt budget for the live hint. Reuses
    /// <see cref="GlossaryPrompt.Curate"/> so the UI and the transcriber agree on what "fits": when every
    /// term survives curation the hint reassures, and when the tail would be dropped it names how many
    /// terms will actually prime decoding.
    /// </summary>
    internal static string DescribeBudget(string text)
    {
        List<string> terms = Parse(text);
        if (terms.Count == 0)
        {
            return "No glossary terms.";
        }

        int kept = GlossaryPrompt.Curate(terms).Count;
        string plural = terms.Count == 1 ? "term" : "terms";
        return kept < terms.Count
            ? $"{terms.Count} {plural} — only the first {kept} will be used."
            : $"{terms.Count} {plural} — well within budget.";
    }
}
