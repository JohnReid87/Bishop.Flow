namespace Wafl.Input;

/// <summary>
/// What the host hook should do with a single keyboard message, as decided by
/// <see cref="PttKeyGate.Evaluate"/>. Splitting the decision from the action keeps the
/// branch-heavy down/up/auto-repeat state machine out of <see cref="PushToTalkHook"/> while
/// leaving event-raising and the defensive PTT-key release on the hook itself.
/// </summary>
internal enum PttKeyAction
{
    /// <summary>Not the PTT key, injected, or an unhandled message: do not swallow.</summary>
    PassThrough,

    /// <summary>First physical key-down: raise <c>PttPressed</c> and swallow.</summary>
    Press,

    /// <summary>Physical key-up ending a held press: raise <c>PttReleased</c>, clear the PTT key, swallow.</summary>
    Release,

    /// <summary>The PTT key with no state change (auto-repeat, or an up with no prior down): swallow only.</summary>
    Swallow,
}

/// <summary>
/// The push-to-talk key state machine: turns a stream of raw key-down/up messages for a single
/// configurable virtual-key into <see cref="PttKeyAction"/> decisions. The first key-down is a
/// <see cref="PttKeyAction.Press"/>, the matching up is a <see cref="PttKeyAction.Release"/>, and
/// auto-repeat downs in between are swallowed without re-pressing. The app's own self-injected events
/// (and other keys) pass through untouched, while foreign injected input matching the PTT key is
/// treated as a real press.
/// </summary>
/// <remarks>
/// Extracted from <see cref="PushToTalkHook"/> so the hold/auto-repeat logic can be reasoned about
/// and tested in isolation, and so the hook itself stays thin. The gate carries no side effects:
/// raising events and releasing keys stays the hook's responsibility.
/// </remarks>
internal sealed class PttKeyGate
{
    private const int WM_KEYDOWN = 0x0100;
    private const int WM_KEYUP = 0x0101;
    private const int WM_SYSKEYDOWN = 0x0104;
    private const int WM_SYSKEYUP = 0x0105;

    // The virtual-key code this gate treats as push-to-talk. Configurable so the user can rebind.
    private readonly int _pttKey;

    private bool _isHeld;

    public PttKeyGate(int pttKey) => _pttKey = pttKey;

    /// <summary>Whether the push-to-talk key is held down right now.</summary>
    public bool IsHeld => _isHeld;

    /// <summary>
    /// Decides what to do with one keyboard message. Mutates the held state so successive calls
    /// implement the press/auto-repeat/release sequence.
    /// </summary>
    /// <param name="isSelfInjected">
    /// <c>true</c> only when the event was synthesised by this app (its <c>dwExtraInfo</c> signature
    /// matched), not merely injected. Self-injected events always <see cref="PttKeyAction.PassThrough"/>
    /// so the app's own <c>SendInput</c> releases reach the OS instead of being swallowed and never
    /// clearing a stuck key. Foreign injected input — e.g. a firmware-remapped mouse button — is not
    /// self-injected, so a foreign event matching the PTT key becomes a real press/release.
    /// </param>
    public PttKeyAction Evaluate(int message, int vkCode, bool isSelfInjected)
    {
        if (isSelfInjected || vkCode != _pttKey)
        {
            return PttKeyAction.PassThrough;
        }

        switch (message)
        {
            case WM_KEYDOWN:
            case WM_SYSKEYDOWN:
                if (!_isHeld)
                {
                    _isHeld = true;
                    return PttKeyAction.Press;
                }

                return PttKeyAction.Swallow;

            case WM_KEYUP:
            case WM_SYSKEYUP:
                if (_isHeld)
                {
                    _isHeld = false;
                    return PttKeyAction.Release;
                }

                return PttKeyAction.Swallow;

            default:
                return PttKeyAction.PassThrough;
        }
    }
}
