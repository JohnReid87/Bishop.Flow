namespace Wafl.Input;

/// <summary>What a push-to-talk hook should do with one keyboard message, as decided by
/// <see cref="EscapeCancelGate.Evaluate"/>.</summary>
internal enum CancelKeyAction
{
    /// <summary>Not Esc, or Esc with no dictation held: leave it for the focused app.</summary>
    PassThrough,

    /// <summary>Esc pressed while dictating: raise <c>PttCancelled</c> and swallow it.</summary>
    Cancel,

    /// <summary>The rest of a cancelling Esc press (its auto-repeats and its key-up): swallow only.</summary>
    Swallow,
}

/// <summary>
/// Turns Esc, pressed while the push-to-talk key or button is held, into a cancel. The whole Esc
/// press is swallowed, down to its key-up, so the app being dictated into never sees it: an Esc that
/// reached it could close a dialog or abandon an edit.
/// </summary>
/// <remarks>
/// Shared by <see cref="PushToTalkHook"/> and <see cref="MousePushToTalkHook"/>, which each pass in
/// whether their own trigger is held. Like <see cref="PttKeyGate"/>, it only decides; the hook raises
/// the event.
/// </remarks>
internal sealed class EscapeCancelGate
{
    internal const int VK_ESCAPE = 0x1B;

    private const int WM_KEYDOWN = 0x0100;
    private const int WM_KEYUP = 0x0101;
    private const int WM_SYSKEYDOWN = 0x0104;
    private const int WM_SYSKEYUP = 0x0105;

    // Esc went down while dictating and hasn't come up yet. Its auto-repeats and key-up are swallowed
    // even if the push-to-talk trigger is released first, so the app never sees half a key press.
    private bool _swallowing;

    /// <param name="message">The keyboard message (<c>WM_KEYDOWN</c> and so on).</param>
    /// <param name="vkCode">The virtual-key code of the key.</param>
    /// <param name="isSelfInjected">Input this app synthesised; always passed through.</param>
    /// <param name="pttHeld">Whether the push-to-talk trigger is held down right now.</param>
    public CancelKeyAction Evaluate(int message, int vkCode, bool isSelfInjected, bool pttHeld)
    {
        if (isSelfInjected || vkCode != VK_ESCAPE)
        {
            return CancelKeyAction.PassThrough;
        }

        switch (message)
        {
            case WM_KEYDOWN:
            case WM_SYSKEYDOWN:
                if (_swallowing)
                {
                    return CancelKeyAction.Swallow;
                }

                if (!pttHeld)
                {
                    return CancelKeyAction.PassThrough;
                }

                _swallowing = true;
                return CancelKeyAction.Cancel;

            case WM_KEYUP:
            case WM_SYSKEYUP:
                if (_swallowing)
                {
                    _swallowing = false;
                    return CancelKeyAction.Swallow;
                }

                return CancelKeyAction.PassThrough;

            default:
                return CancelKeyAction.PassThrough;
        }
    }
}
