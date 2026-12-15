namespace Wafl.Input;

/// <summary>
/// The push-to-talk mouse-button state machine: the counterpart to <see cref="PttKeyGate"/> for a
/// configured <see cref="PttMouseButton"/>. Turns a stream of raw button-down/up messages into
/// <see cref="PttKeyAction"/> decisions — the first down is a <see cref="PttKeyAction.Press"/>, the
/// matching up a <see cref="PttKeyAction.Release"/>, and any repeat in between is swallowed without
/// re-pressing. Every message for the bound button is swallowed so its default action (browser-back
/// on MB4) can't fire while it is held for dictation; other buttons and other messages pass through.
/// </summary>
/// <remarks>
/// Reuses <see cref="PttKeyAction"/> so the host mouse hook acts on the same press/release/swallow
/// vocabulary as the keyboard hook. The gate carries no side effects: raising events stays the hook's
/// responsibility. Unlike the keyboard gate there is no self-injected escape hatch — the app never
/// synthesises mouse input, so there is nothing of its own to ignore.
/// </remarks>
internal sealed class MouseButtonGate
{
    // The mouse button this gate treats as push-to-talk. Configurable so the user can rebind.
    private readonly PttMouseButton _button;

    private bool _isHeld;

    public MouseButtonGate(PttMouseButton button) => _button = button;

    /// <summary>Whether the push-to-talk button is held down right now.</summary>
    public bool IsHeld => _isHeld;

    /// <summary>
    /// Decides what to do with one mouse message. Mutates the held state so successive calls implement
    /// the press/repeat/release sequence.
    /// </summary>
    /// <param name="mouseData">
    /// The <c>MSLLHOOKSTRUCT.mouseData</c> field. Its high word carries the <c>XBUTTON</c> discriminator
    /// that tells the two thumb buttons apart, since both share the <c>WM_XBUTTON*</c> message pair.
    /// </param>
    public PttKeyAction Evaluate(int message, int mouseData)
    {
        bool isDown = message == _button.DownMessage;
        bool isUp = message == _button.UpMessage;
        if (!isDown && !isUp)
        {
            return PttKeyAction.PassThrough;
        }

        // Both thumb buttons share the WM_XBUTTON* messages, so a non-zero discriminator must match the
        // high word of mouseData; otherwise this is the other thumb button and passes through untouched.
        // The middle button carries a zero discriminator and needs no such check.
        if (_button.XButton != 0 && HighWord(mouseData) != _button.XButton)
        {
            return PttKeyAction.PassThrough;
        }

        if (isDown)
        {
            if (!_isHeld)
            {
                _isHeld = true;
                return PttKeyAction.Press;
            }

            return PttKeyAction.Swallow;
        }

        if (_isHeld)
        {
            _isHeld = false;
            return PttKeyAction.Release;
        }

        return PttKeyAction.Swallow;
    }

    private static int HighWord(int value) => (value >> 16) & 0xFFFF;
}
