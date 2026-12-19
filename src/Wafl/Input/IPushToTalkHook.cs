namespace Wafl.Input;

/// <summary>
/// The push-to-talk trigger contract the dictation pipeline consumes: a press/release event pair plus
/// install and teardown. Implemented by both the keyboard hook (<see cref="PushToTalkHook"/>) and the
/// mouse hook (<see cref="MousePushToTalkHook"/>), so the pipeline attaches to whichever trigger the
/// user configured without knowing which kind of hook backs it.
/// </summary>
internal interface IPushToTalkHook : IDisposable
{
    /// <summary>Override physical hold state for Esc when a recording spans two presses.</summary>
    Func<bool>? CanCancel { get; set; }

    /// <summary>Raised once when the configured trigger is first pressed (auto-repeat is ignored).</summary>
    event EventHandler? PttPressed;

    /// <summary>Raised once when the configured trigger is released after a press.</summary>
    event EventHandler? PttReleased;

    /// <summary>
    /// Raised when Esc is pressed during dictation: the dictation should be thrown away. The
    /// trigger's release still follows, raising <see cref="PttReleased"/> as usual. Esc is swallowed.
    /// </summary>
    event EventHandler? PttCancelled;

    /// <summary>
    /// Raised for any other physical key-down (keyboard hook) or mouse-button press (mouse hook) the
    /// hook sees: input that may have moved the caret or sent a message, so the next dictation no
    /// longer continues the last one (see <see cref="Injection.DictationSpacing"/>). The app's own
    /// synthesised keystrokes never raise it. Fires inside the hook callback, so handlers must be trivial.
    /// </summary>
    event EventHandler? OtherInput;

    /// <summary>
    /// Installs the system-wide hook. Must be called on a thread with a running message pump (the WPF
    /// UI thread); low-level hooks are dispatched through that pump.
    /// </summary>
    void Install();
}
