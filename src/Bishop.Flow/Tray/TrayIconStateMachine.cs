namespace Bishop.Flow.Tray;

/// <summary>
/// Tracks the current <see cref="TrayIconState"/> and raises <see cref="StateChanged"/>
/// when it changes. Pure state — the WPF tray icon subscribes and renders; this type
/// has no UI dependencies so the transition logic can be exercised in isolation.
/// </summary>
internal sealed class TrayIconStateMachine : IStatusReporter
{
    private readonly object _lock = new();

    /// <summary>The state shown right now. Starts at <see cref="TrayIconState.Idle"/>.</summary>
    public TrayIconState Current { get; private set; } = TrayIconState.Idle;

    /// <summary>Raised with the new state whenever <see cref="Current"/> changes.</summary>
    public event EventHandler<TrayIconState>? StateChanged;

    /// <summary>
    /// Moves to <paramref name="state"/>. A transition to the current state is a no-op
    /// and does not raise <see cref="StateChanged"/>. Safe to call concurrently from the
    /// PTT worker thread and the Whisper background task: the no-op guard, the write to
    /// <see cref="Current"/>, and the <see cref="StateChanged"/> raise happen atomically
    /// so transitions cannot interleave or double-fire.
    /// </summary>
    public void TransitionTo(TrayIconState state)
    {
        lock (_lock)
        {
            if (state == Current)
            {
                return;
            }

            Current = state;
            StateChanged?.Invoke(this, state);
        }
    }

    /// <summary>
    /// <see cref="IStatusReporter"/> entry point — relays a reported status onto
    /// <see cref="TransitionTo"/> so services can drive the tray without naming this type.
    /// </summary>
    public void Report(TrayIconState state) => TransitionTo(state);
}
