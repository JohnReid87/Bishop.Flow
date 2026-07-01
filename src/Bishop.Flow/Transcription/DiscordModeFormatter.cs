using System.Text;

namespace Bishop.Flow.Transcription;

/// <summary>
/// Rewrites a finished transcript to the lowercase, punctuation-light style that reads naturally in
/// casual chat: every character is lowercased, and every <c>.</c> and <c>,</c> is stripped — except a
/// decimal point or thousands separator sitting between two digits, so <c>3.5</c> and <c>1,000</c>
/// survive intact. <c>?</c> and <c>!</c> are left alone since they carry tone the chat style keeps.
/// </summary>
/// <remarks>
/// A deterministic on-device transform rather than an LLM rewrite: the dictation path today is
/// <c>Whisper → inject</c> with no model in the loop, and adding one would put network latency, cost,
/// and privacy on the hot path. See card 60.
/// </remarks>
internal static class DiscordModeFormatter
{
    /// <summary>
    /// Returns <paramref name="text"/> lowercased with <c>.</c>/<c>,</c> removed, keeping any
    /// digit-sandwiched separator and all <c>?</c>/<c>!</c>. An empty string passes through unchanged.
    /// </summary>
    public static string Apply(string text)
    {
        string lowered = text.ToLowerInvariant();
        var builder = new StringBuilder(lowered.Length);

        for (int i = 0; i < lowered.Length; i++)
        {
            char c = lowered[i];
            if ((c == '.' || c == ',') && !IsBetweenDigits(lowered, i))
            {
                continue;
            }

            builder.Append(c);
        }

        return builder.ToString();
    }

    // A '.' or ',' is kept only when both neighbours are digits — a decimal point (3.5) or thousands
    // separator (1,000) — so numbers stay readable while sentence punctuation is dropped.
    private static bool IsBetweenDigits(string text, int index) =>
        index > 0
        && index < text.Length - 1
        && char.IsAsciiDigit(text[index - 1])
        && char.IsAsciiDigit(text[index + 1]);
}
