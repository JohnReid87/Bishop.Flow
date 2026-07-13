namespace Bishop.Flow.Input;

/// <summary>
/// The push-to-talk trigger contract the dictation pipeline consumes: a press/release event pair plus
/// install and teardown. Implemented by both the keyboard hook (<see cref="PushToTalkHook"/>) and the
/// mouse hook (<see cref="MousePushToTalkHook"/>), so the pipeline attaches to whichever trigger the
/// user configured without knowing which kind of hook backs it.
/// </summary>
internal interface IPushToTalkHook : IDisposable
{
    /// <summary>Raised once when the configured trigger is first pressed (auto-repeat is ignored).</summary>
    event EventHandler? PttPressed;

    /// <summary>Raised once when the configured trigger is released after a press.</summary>
    event EventHandler? PttReleased;

    /// <summary>
    /// Installs the system-wide hook. Must be called on a thread with a running message pump (the WPF
    /// UI thread); low-level hooks are dispatched through that pump.
    /// </summary>
    void Install();
}
