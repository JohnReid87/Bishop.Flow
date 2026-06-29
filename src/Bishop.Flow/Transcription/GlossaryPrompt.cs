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
public static class GlossaryPrompt
{
    /// <summary>
    /// Token ceiling for the assembled prompt, kept under Whisper's ~224-token window with a margin
    /// so the final term is never half-truncated.
    /// </summary>
    internal const int MaxPromptTokens = 200;

    private const string Prefix = "Glossary: ";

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

        foreach (string? term in terms)
        {
            string trimmed = term?.Trim() ?? string.Empty;
            if (trimmed.Length == 0)
            {
                continue;
            }

            kept.Add(trimmed);
            if (EstimateTokens(Compose(kept)) > MaxPromptTokens)
            {
                // This term tipped the prompt over budget: drop it and stop — the curated subset
                // is whatever fit before it.
                kept.RemoveAt(kept.Count - 1);
                break;
            }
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
    internal static int EstimateTokens(string text) => (text.Length + 2) / 3;
}
