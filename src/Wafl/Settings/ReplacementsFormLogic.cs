using System.ComponentModel;

namespace Wafl.Settings;

/// <summary>
/// One editable row of the replacements table in <see cref="SettingsWindow"/>. Mutable so the row's two
/// text boxes can bind to it; turned into <see cref="ReplacementRule"/>s on save. Raises
/// <see cref="PropertyChanged"/> so a word picked from the last dictation shows in its Replace box.
/// </summary>
internal sealed class ReplacementRow : INotifyPropertyChanged
{
    private string _replace = string.Empty;
    private string _with = string.Empty;

    public event PropertyChangedEventHandler? PropertyChanged;

    public string Replace
    {
        get => _replace;
        set => Set(ref _replace, value, nameof(Replace));
    }

    public string With
    {
        get => _with;
        set => Set(ref _with, value, nameof(With));
    }

    private void Set(ref string field, string value, string name)
    {
        if (field != value)
        {
            field = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
        }
    }
}

/// <summary>One clickable word of the last dictation on the Words tab, by its position in it.</summary>
internal sealed record PickableWord(int Index, string Text);

/// <summary>
/// The words of the last dictation offered on the Words tab by the tray's <c>Add replacement…</c>, and the
/// phrase being built from them. Clicking a word starts a new replacement with it; clicking the word right
/// after the last one picked adds it to the same replacement, so a phrase the model splits ("new get" for
/// NuGet) takes one click a word. Editing the Replace box in between ends the phrase.
/// </summary>
internal sealed class ReplacementWordPicker
{
    // Trimmed off each end of a word: sentence punctuation and quotes. What's inside a word is kept, so
    // "much.NET", "C#" and "don't" survive as written.
    private static readonly char[] EdgePunctuation = ['.', ',', '?', '!', ';', ':', '"', '\'', '(', ')', '…'];

    private int _lastIndex = -1;
    private string? _phrase;

    public ReplacementWordPicker(string? transcript)
    {
        Words = Split(transcript);
    }

    /// <summary>The transcript's words, in order, with surrounding punctuation trimmed off.</summary>
    public IReadOnlyList<string> Words { get; }

    /// <summary>
    /// Picks the word at <paramref name="index"/>. It extends the phrase being built when it is the next
    /// word after the last pick and <paramref name="currentReplace"/> (the Replace box of the row being
    /// built, or <c>null</c> if that row is gone) still holds that phrase; otherwise it starts a new one.
    /// </summary>
    /// <returns>The Replace text to show, and whether it continues the same row.</returns>
    public (string Replace, bool Extends) Pick(int index, string? currentReplace)
    {
        string word = Words[index];
        bool extends = _phrase is not null
            && index == _lastIndex + 1
            && string.Equals(currentReplace?.Trim(), _phrase, StringComparison.OrdinalIgnoreCase);

        _phrase = extends ? $"{_phrase} {word}" : word;
        _lastIndex = index;
        return (_phrase, extends);
    }

    private static List<string> Split(string? transcript) =>
        [.. (transcript ?? string.Empty)
            .Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)
            .Select(word => word.Trim(EdgePunctuation))
            .Where(word => word.Length > 0)];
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

    /// <summary>The status line under the suggestions: off, nothing yet, or how many.</summary>
    internal static string DescribeSuggestions(int count, bool enabled) =>
        !enabled ? "Suggestions are off."
        : count == 0 ? "Nothing to suggest yet."
        : count == 1 ? "1 suggestion."
        : $"{count} suggestions.";

    private static string CollapseSpaces(string text) =>
        string.Join(' ', text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
}
