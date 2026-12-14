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
/// <para>
/// The boost is added per word piece, so a glossary term the model already hears correctly (a common
/// word like "Claude", "Azure" or "Risk") earns a big bonus — and repeating it earns the bonus again,
/// which can outweigh the acoustics: at 3.5 a real 24-term glossary produced "Claude Claude Claude
/// Claude" and "Azure Azure Azure". Two defences: a moderate <see cref="Score"/>, and
/// <see cref="CollapseRepeats"/> on the output.
/// </para>
/// <para>
/// Benchmarked on 25 synthetic clips (jargon, names, plain sentences) with a 29-term glossary
/// (Dec 2026), word errors with repeat-collapsing: no glossary 9.0%; boost 2.0 6.8%; 2.5 6.0%;
/// 3.0 5.6%; 3.5 5.1%. But in real dictation 3.5 also inserted a glossary term after an ordinary
/// word ("Michael" became "Michael Claude"), and insertions grow with the boost, so 3.0 keeps some
/// margin. 5+ floods plain speech with glossary terms. Benchmark with real names and plain
/// sentences before changing it.
/// </para>
/// <para>
/// Terms sherpa-onnx can't encode (e.g. <c>C#</c>, accented or non-Latin text) are skipped with a
/// native log line rather than failing the load.
/// </para>
/// </remarks>
internal static partial class ParakeetHotwords
{
    /// <summary>The boost applied to every glossary term. See the remarks before changing it.</summary>
    public const float Score = 3.0f;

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

    /// <summary>
    /// Collapses a glossary term repeated back to back ("Claude Claude Claude", "Azure, Azure") to a
    /// single occurrence, keeping the first one's spelling. Hotword boosting makes exactly this
    /// repetition likely, while saying a glossary term twice in a row on purpose is rare. Matching is
    /// case-insensitive and whole-word; other text is untouched.
    /// </summary>
    internal static string CollapseRepeats(string text, IReadOnlyList<string> terms)
    {
        foreach (string term in terms.OrderByDescending(t => t.Length))
        {
            string escaped = Regex.Escape(term);
            text = Regex.Replace(
                text,
                $@"(?<!\w)({escaped})(?:[\s,]+{escaped})+(?!\w)",
                "$1",
                RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        }

        return text;
    }

    [GeneratedRegex(@"\s+")]
    private static partial Regex Whitespace();

    [GeneratedRegex(@"\s:\s*[0-9.]+$")]
    private static partial Regex TrailingBoost();
}
