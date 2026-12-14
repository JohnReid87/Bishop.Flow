using System.IO;
using System.Text.RegularExpressions;

namespace Bishop.Flow.Transcription;

/// <summary>
/// Turns the glossary into sherpa-onnx hotwords for Parakeet: contextual biasing applied during
/// beam-search decoding, so a glossary term the acoustics nearly support ("Meditar", "Roslin", "new
/// get") wins over the everyday spelling. Writes the two files the recognizer loads at startup: the
/// hotword list, and a <c>bpe.vocab</c> derived from the model's <c>tokens.txt</c> that sherpa-onnx
/// uses to split each term into the model's word pieces.
/// </summary>
/// <remarks>
/// Benchmarked on Parakeet Unified with a 19-term .NET glossary (Dec 2026): a boost of 3–4 fixed most
/// misheard terms with no false insertions in control sentences ("mediator", "polish", "parrot" stayed
/// put); 5 began repeating terms ("Blazor Blazor Blazor") and 6+ flooded plain speech with glossary
/// terms. Hence a fixed <see cref="Score"/> mid-way in the safe band, not a user setting. Terms
/// sherpa-onnx can't encode (e.g. <c>C#</c>, accented or non-Latin text) are skipped with a native
/// log line rather than failing the load.
/// </remarks>
internal static partial class ParakeetHotwords
{
    /// <summary>The boost applied to every glossary term. See the remarks before changing it.</summary>
    public const float Score = 3.5f;

    /// <summary>File name of the generated hotword list, written beside the model.</summary>
    public const string HotwordsFileName = "hotwords.txt";

    /// <summary>File name of the generated SentencePiece vocabulary, written beside the model.</summary>
    public const string BpeVocabFileName = "bpe.vocab";

    /// <summary>
    /// Cleans glossary terms into hotword lines: collapses whitespace and strips a trailing
    /// <c>" :2.0"</c>-style suffix, which sherpa-onnx would otherwise read as a per-term boost that
    /// bypasses <see cref="Score"/>. Blank and duplicate (case-insensitive) results are dropped.
    /// </summary>
    internal static List<string> FormatTerms(IEnumerable<string> terms) =>
        terms
            .Select(term => TrailingBoost().Replace(Whitespace().Replace(term, " ").Trim(), string.Empty).Trim())
            .Where(term => term.Length > 0)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

    /// <summary>
    /// Converts <c>tokens.txt</c> lines (<c>"piece id"</c>) into <c>bpe.vocab</c> lines
    /// (<c>"piece\tscore"</c>). Parakeet ships no vocab file, but its tokenizer is a BPE SentencePiece
    /// model whose ids follow merge order, so <c>-id</c> reproduces the piece ranking the encoder needs.
    /// </summary>
    internal static IEnumerable<string> BuildBpeVocab(IEnumerable<string> tokenLines)
    {
        foreach (string line in tokenLines)
        {
            int space = line.LastIndexOf(' ');
            if (space > 0 && int.TryParse(line.AsSpan(space + 1), out int id))
            {
                yield return $"{line[..space]}\t{-id}";
            }
        }
    }

    /// <summary>
    /// Writes the hotword list and <c>bpe.vocab</c> into the model <paramref name="directory"/> and
    /// returns the hotword file path, or <c>null</c> (and writes nothing) when there are no usable
    /// terms — the caller then keeps the faster greedy decoder.
    /// </summary>
    internal static string? Prepare(string directory, IEnumerable<string> terms)
    {
        List<string> lines = FormatTerms(terms);
        if (lines.Count == 0)
        {
            return null;
        }

        File.WriteAllLines(
            Path.Combine(directory, BpeVocabFileName),
            BuildBpeVocab(File.ReadLines(Path.Combine(directory, "tokens.txt"))));

        string hotwordsFile = Path.Combine(directory, HotwordsFileName);
        File.WriteAllLines(hotwordsFile, lines);
        return hotwordsFile;
    }

    [GeneratedRegex(@"\s+")]
    private static partial Regex Whitespace();

    [GeneratedRegex(@"\s:\s*[0-9.]+$")]
    private static partial Regex TrailingBoost();
}
