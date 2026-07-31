namespace Bishop.Flow.Transcription;

/// <summary>
/// Rewrites a finished transcript to the lowercase, casual-chat style that reads naturally in chat:
/// every character is lowercased, and a single trailing <c>.</c> is dropped so a one-line message
/// doesn't end on a formal full stop. All internal <c>.</c> and <c>,</c> are kept, so multi-sentence
/// dictation stays readable and numbers like <c>3.5</c> and <c>1,000</c> survive intact. <c>?</c> and
/// <c>!</c> are left alone since they carry tone the chat style keeps.
/// </summary>
/// <remarks>
/// A deterministic on-device transform rather than an LLM rewrite: the dictation path today is
/// <c>Whisper → inject</c> with no model in the loop, and adding one would put network latency, cost,
/// and privacy on the hot path. See card 60.
/// </remarks>
internal static class DiscordModeFormatter
{
    /// <summary>
    /// Returns <paramref name="text"/> lowercased, with a single trailing <c>.</c> removed when it is
    /// the last non-whitespace character. All internal punctuation and every <c>?</c>/<c>!</c> are
    /// kept. An empty string passes through unchanged.
    /// </summary>
    public static string Apply(string text)
    {
        string lowered = text.ToLowerInvariant();

        int end = lowered.Length;
        while (end > 0 && char.IsWhiteSpace(lowered[end - 1]))
        {
            end--;
        }

        if (end > 0 && lowered[end - 1] == '.')
        {
            return lowered.Remove(end - 1, 1);
        }

        return lowered;
    }
}
