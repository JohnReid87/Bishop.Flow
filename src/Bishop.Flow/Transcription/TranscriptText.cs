namespace Bishop.Flow.Transcription;

/// <summary>
/// Engine-independent clean-up applied to every raw transcript before it reaches the pipeline, so
/// Whisper and Parakeet output is tidied the same way.
/// </summary>
internal static class TranscriptText
{
    /// <summary>Trims the transcript and strips stray leading punctuation (see <see cref="StripLeadingSentencePunctuation"/>).</summary>
    public static string Clean(string transcript) => StripLeadingSentencePunctuation(transcript.Trim());

    /// <summary>
    /// Appends a full stop when the transcript ends in a letter or digit. Parakeet Unified often leaves
    /// the final sentence unterminated (in the spike only ~45% of clips ended in <c>.?!</c>); Whisper
    /// rarely does, so for it this is almost always a no-op. A transcript ending in any punctuation,
    /// quote or bracket is left alone, as is an empty one.
    /// </summary>
    public static string EnsureTerminalPunctuation(string transcript) =>
        transcript.Length > 0 && char.IsLetterOrDigit(transcript[^1]) ? transcript + "." : transcript;

    /// <summary>
    /// Drops a leading run of whitespace, full stops, commas, ellipses and dialogue dashes from a
    /// transcript while leaving an intentional leading letter, digit, currency symbol, quote or bracket
    /// untouched. A transcript that is nothing but such punctuation collapses to an empty string.
    /// </summary>
    /// <remarks>
    /// The dash case comes from Whisper's subtitle training data, where a line opening with "- " marks
    /// a speaker turn: an unprompted clip often comes back as "- Hello…". A dash is only stripped when
    /// whitespace (or the end of the text) follows it, so a dictated negative number ("-5 degrees")
    /// survives.
    /// </remarks>
    internal static string StripLeadingSentencePunctuation(string transcript)
    {
        int start = 0;
        while (start < transcript.Length && IsLeadingStrippable(transcript, start))
        {
            start++;
        }

        // Stryker disable once all : transcript[0..] is value-identical to transcript (equivalent mutant)
        return start == 0 ? transcript : transcript[start..];
    }

    private static bool IsLeadingStrippable(string transcript, int index)
    {
        char c = transcript[index];
        if (char.IsWhiteSpace(c) || c is '.' or ',' or '…')
        {
            return true;
        }

        return IsDash(c) && (index + 1 == transcript.Length || char.IsWhiteSpace(transcript[index + 1]));
    }

    private static bool IsDash(char c) => c is '-' or '–' or '—';
}
