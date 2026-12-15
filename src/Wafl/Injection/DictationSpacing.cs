namespace Wafl.Injection;

/// <summary>
/// Decides whether a transcript needs a leading space so it doesn't run into the previous one.
/// Every transcript ends in punctuation and nothing adds a space, so two dictations in a row used to
/// paste as <c>First sentence.Second sentence.</c>.
/// </summary>
/// <remarks>
/// <para>
/// The app can't see the text around the caret, so this is a heuristic. A space is added only when
/// this dictation continues the previous one: it goes to the same foreground window, within
/// <see cref="ContinuationWindow"/>, with no other key or mouse click in between (the push-to-talk
/// hook reports those through <see cref="Reset"/>). Enter, a click into another field, or typing all
/// break the continuation, so a fresh message or paragraph never starts with a stray space.
/// </para>
/// <para>
/// Only the hook for the configured trigger is installed, so with keyboard push-to-talk a mouse click
/// isn't seen (and with mouse push-to-talk a keystroke isn't); the time limit bounds that gap.
/// </para>
/// <para>
/// Called on the UI thread (injection and the hook callbacks both run there), but locked anyway so
/// it stays correct if either moves.
/// </para>
/// </remarks>
internal sealed class DictationSpacing
{
    /// <summary>How long after one dictation the next can still count as continuing it.</summary>
    internal static readonly TimeSpan ContinuationWindow = TimeSpan.FromSeconds(60);

    private readonly object _lock = new();
    private readonly TimeProvider _clock;

    private IntPtr _lastWindow;
    private DateTimeOffset _lastAt;
    private char _lastChar;
    private bool _hasLast;

    public DictationSpacing()
        : this(TimeProvider.System)
    {
    }

    internal DictationSpacing(TimeProvider clock) => _clock = clock;

    /// <summary>
    /// Returns <paramref name="text"/>, with a leading space when it continues the previous dictation
    /// into <paramref name="window"/>, and records it as the new previous dictation. Text that
    /// <paramref name="joinsPrevious"/> (it starts with a joining replacement) never gets the space.
    /// </summary>
    public string Apply(string text, IntPtr window, bool joinsPrevious = false)
    {
        if (text.Length == 0)
        {
            return text;
        }

        lock (_lock)
        {
            DateTimeOffset now = _clock.GetUtcNow();
            bool continues = _hasLast
                && window != IntPtr.Zero
                && window == _lastWindow
                && now - _lastAt <= ContinuationWindow
                && !char.IsWhiteSpace(_lastChar)
                && !char.IsWhiteSpace(text[0])
                && !joinsPrevious
                && !AttachesToPrevious(text[0]);

            string result = continues ? " " + text : text;

            _hasLast = true;
            _lastWindow = window;
            _lastAt = now;
            _lastChar = result[^1];
            return result;
        }
    }

    /// <summary>
    /// Forgets the previous dictation, so the next one is pasted as-is. Called for any key or mouse
    /// click other than push-to-talk, since that may have moved the caret or sent the message.
    /// </summary>
    public void Reset()
    {
        lock (_lock)
        {
            _hasLast = false;
        }
    }

    // Punctuation that belongs against the previous text, never after a space.
    private static bool AttachesToPrevious(char c) => c is '.' or ',' or ';' or ':' or '!' or '?' or ')' or ']' or '}' or '…';
}
