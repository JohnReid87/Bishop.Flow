namespace Bishop.Flow.Settings;

/// <summary>
/// View-independent glossary logic backing <see cref="SettingsWindow"/>: parses the glossary text box
/// into a clean term list and describes it, with its speed cost, for the live hint. Split out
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
    /// The hint under the glossary box: when the glossary is switched off, how to switch it on;
    /// otherwise the term count and its speed cost, which is far higher with the GPU model on long
    /// dictation (sherpa-onnx only applies hotwords in beam search).
    /// </summary>
    internal static string DescribeHint(string text, bool gpu, bool enabled)
    {
        if (!enabled)
        {
            return "The glossary is off. Turn it on with Use Glossary in the tray menu.";
        }

        int count = Parse(text).Count;
        if (count == 0)
        {
            return "Add terms, one per line, to bias dictation toward their spellings.";
        }

        string terms = count == 1 ? "1 term" : $"{count} terms";
        string cost = gpu
            ? "On the GPU a glossary makes long dictation much slower"
            : "Dictation is slightly slower with a glossary";
        return $"{terms}. {cost}; Use Glossary in the tray menu turns it off.";
    }
}
