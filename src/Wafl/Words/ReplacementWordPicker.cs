namespace Wafl.Words;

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

