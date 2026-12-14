namespace Bishop.Flow.Transcription;

/// <summary>
/// Turns a list of glossary terms into the initial prompt Whisper decodes against, e.g.
/// <c>"Glossary: MediatR, CQRS, EF Core."</c>. Priming the decoder this way biases it toward the
/// glossary's spellings without any post-hoc find/replace, staying fully on-device.
/// </summary>
/// <remarks>
/// Whisper's initial-prompt window is only ~224 tokens (<c>n_text_ctx / 2</c>); feed it more and the
/// excess is silently dropped. Terms are therefore added in order until a conservative token
/// estimate hits <see cref="MaxPromptTokens"/>, curating an over-long list down rather than letting
/// it overrun. Order-based curation is all that's possible at MVP — relevance ranking needs the
/// foreground-app context provider, which is out of scope.
/// </remarks>
internal static class GlossaryPrompt
{
    /// <summary>
    /// Token ceiling for the assembled prompt, kept under Whisper's ~224-token window with a margin
    /// so the final term is never half-truncated.
    /// </summary>
    internal const int MaxPromptTokens = 200;

    /// <summary>
    /// The prompt used when the glossary is empty. Whisper treats its prompt as the text preceding the
    /// clip, so a short, ordinary, well-punctuated sentence nudges it toward the same style: sentence
    /// case and normal punctuation, not subtitle dashes or ALL-CAPS captions. Deliberately bland, so on
    /// the rare occasion Whisper echoes its prompt into a near-silent clip the damage is small.
    /// </summary>
    internal const string StylePrompt = "Okay, so here's what I was thinking.";

    private const string Prefix = "Glossary: ";
    private const string Separator = ", ";
    private const string Suffix = ".";

    /// <summary>
    /// Builds the initial-prompt string from <paramref name="terms"/>, skipping blank entries and
    /// stopping once the token budget is reached. Returns <c>null</c> when no usable terms remain,
    /// so callers can leave Whisper's prompt unset.
    /// </summary>
    public static string? Build(IEnumerable<string>? terms)
    {
        IReadOnlyList<string> kept = Curate(terms);
        return kept.Count == 0 ? null : Compose(kept);
    }

    /// <summary>
    /// Returns the subset of <paramref name="terms"/> that fits the prompt budget — the same terms
    /// <see cref="Build"/> actually sends. Blank entries are skipped and terms are kept in order
    /// until the next one would tip the estimate past <see cref="MaxPromptTokens"/>, at which point
    /// curation stops (earliest kept, latest dropped). Callers such as the settings UI use this to
    /// report how many terms will prime decoding rather than re-deriving the cap.
    /// </summary>
    public static IReadOnlyList<string> Curate(IEnumerable<string>? terms)
    {
        var kept = new List<string>();
        if (terms is null)
        {
            return kept;
        }

        // Track the composed prompt's length incrementally rather than recomposing the whole
        // "Glossary: a, b, c." string each iteration (O(n^2) on a per-keystroke hot path). The
        // composed form is the prefix plus the trailing suffix; each kept term adds its own length,
        // and every term after the first also adds a separator.
        int composedLength = Prefix.Length + Suffix.Length;

        foreach (string? term in terms)
        {
            string trimmed = term?.Trim() ?? string.Empty;
            if (trimmed.Length == 0)
            {
                continue;
            }

            int marginal = trimmed.Length + (kept.Count > 0 ? Separator.Length : 0);
            if (EstimateTokens(composedLength + marginal) > MaxPromptTokens)
            {
                // This term would tip the prompt over budget: stop without adding it — the curated
                // subset is whatever fit before it (earliest kept, latest dropped).
                break;
            }

            kept.Add(trimmed);
            composedLength += marginal;
        }

        return kept;
    }

    private static string Compose(IReadOnlyCollection<string> terms) =>
        $"{Prefix}{string.Join(", ", terms)}.";

    /// <summary>
    /// A deliberately conservative token estimate: Whisper's BPE splits technical jargon into
    /// several sub-word tokens, so ~3 chars/token errs high and stops the curation early rather than
    /// overrunning the prompt window.
    /// </summary>
    internal static int EstimateTokens(string text) => EstimateTokens(text.Length);

    private static int EstimateTokens(int length) => (length + 2) / 3;
}
