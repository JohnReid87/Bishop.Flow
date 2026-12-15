using System.Text.RegularExpressions;
using Wafl.Settings;

namespace Wafl.Transcription;

/// <summary>
/// Applies the user's replacements to a finished transcript: each rule's <c>Replace</c> phrase, found
/// as whole words and ignoring case, becomes its <c>With</c> text. Built once per change of rules and
/// shared by every dictation, so the per-dictation cost is a single regex pass.
/// </summary>
/// <remarks>
/// <para>
/// The counterpart to the glossary. The glossary biases the model while it decodes, which costs beam
/// search (on the GPU, 60 s of speech goes from ~0.6 s to ~12 s) and can only spell what the model's
/// tokenizer can (no <c>C#</c>). Replacements run on the text afterwards: free, any characters, but
/// they only catch a mistake the model makes the same way every time.
/// </para>
/// <para>
/// All rules go into one alternation, longest phrase first, so at any position the longest rule wins
/// ("c sharp" over "c"), and a replacement's output is never matched again. "Whole word" means no
/// letter or digit either side, so "waffle" matches in "Waffle." but not in "waffles". Spaces in a
/// phrase match any run of whitespace.
/// </para>
/// <para>
/// A <see cref="ReplacementRule.Join"/> rule also removes the spaces either side of its match. Its
/// output is wrapped in a marker character while the rules run, then a second pass deletes each
/// marker with the spaces beside it, so it works the same next to another rule's output.
/// </para>
/// </remarks>
internal sealed class TranscriptReplacer
{
    // A literal alternation can't backtrack catastrophically; the timeout is a backstop so a
    // pathological transcript can never hang the dictation path.
    private static readonly TimeSpan MatchTimeout = TimeSpan.FromMilliseconds(250);

    private static readonly Regex Whitespace = new(@"\s+", RegexOptions.CultureInvariant);

    // Wraps a joining rule's output until the spaces beside it are removed. A control character,
    // which never appears in a transcript.
    private const char JoinMarker = '\u0001';

    private static readonly Regex JoinedSpaces = new(@"\s*\u0001\s*", RegexOptions.CultureInvariant);

    private readonly Regex? _pattern;

    // Keyed by the normalised phrase (lower case, single spaces), since the match may differ in case
    // and spacing from the rule as typed.
    private readonly Dictionary<string, (string With, bool Join)> _withByPhrase;

    /// <summary>A replacer with no rules, which leaves every transcript unchanged.</summary>
    public static TranscriptReplacer None { get; } = new([]);

    /// <summary>Compiles <paramref name="rules"/>. A rule with an empty side is skipped; for two rules
    /// with the same phrase, the first wins.</summary>
    public TranscriptReplacer(IEnumerable<ReplacementRule> rules)
    {
        _withByPhrase = new Dictionary<string, (string With, bool Join)>(StringComparer.Ordinal);
        foreach (ReplacementRule rule in rules)
        {
            // A hand-edited replacements.json can leave either side out (null).
            string phrase = Normalise(rule.Replace ?? string.Empty);
            string with = (rule.With ?? string.Empty).Trim();
            if (phrase.Length > 0 && with.Length > 0)
            {
                _withByPhrase.TryAdd(phrase, (with, rule.Join));
            }
        }

        Count = _withByPhrase.Count;
        if (Count == 0)
        {
            return;
        }

        IEnumerable<string> alternatives = _withByPhrase.Keys
            .OrderByDescending(phrase => phrase.Length)
            .Select(phrase => string.Join(@"\s+", phrase.Split(' ').Select(Regex.Escape)));
        _pattern = new Regex(
            $@"(?<![\p{{L}}\p{{N}}])(?:{string.Join('|', alternatives)})(?![\p{{L}}\p{{N}}])",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant,
            MatchTimeout);
    }

    /// <summary>How many usable rules this replacer applies.</summary>
    public int Count { get; }

    /// <summary>Returns <paramref name="transcript"/> with every rule applied; null stays null.</summary>
    public string? Apply(string? transcript) => Apply(transcript, out _);

    /// <summary>
    /// Returns <paramref name="transcript"/> with every rule applied; null stays null.
    /// <paramref name="joinsPrevious"/> says the text starts with a joining rule's output, so it should
    /// also go against the previous dictation without a space between.
    /// </summary>
    public string? Apply(string? transcript, out bool joinsPrevious)
    {
        joinsPrevious = false;
        if (_pattern is null || string.IsNullOrEmpty(transcript))
        {
            return transcript;
        }

        try
        {
            string replaced = _pattern.Replace(transcript, match =>
                _withByPhrase[Normalise(match.Value)] is var (with, join) && join ? $"{JoinMarker}{with}{JoinMarker}" : with);
            if (replaced.IndexOf(JoinMarker) < 0)
            {
                return replaced;
            }

            joinsPrevious = replaced.TrimStart()[0] == JoinMarker;
            return JoinedSpaces.Replace(replaced, string.Empty);
        }
        catch (RegexMatchTimeoutException ex)
        {
            // Better to paste the transcript unchanged than to lose it.
            Serilog.Log.Warning(ex, "Replacements timed out; pasting the transcript unchanged");
            return transcript;
        }
    }

    private static string Normalise(string phrase) =>
        Whitespace.Replace(phrase.Trim(), " ").ToLowerInvariant();
}
