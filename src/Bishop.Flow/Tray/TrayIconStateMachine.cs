namespace Bishop.Flow.Tray;

/// <summary>
/// Tracks the current <see cref="TrayIconState"/> and raises <see cref="StateChanged"/>
/// when it changes. Pure state — the WPF tray icon subscribes and renders; this type
/// has no UI dependencies so the transition logic can be exercised in isolation.
/// </summary>
public sealed class TrayIconStateMachine
{
    /// <summary>The state shown right now. Starts at <see cref="TrayIconState.Idle"/>.</summary>
    public TrayIconState Current { get; private set; } = TrayIconState.Idle;

    /// <summary>Raised with the new state whenever <see cref="Current"/> changes.</summary>
    public event EventHandler<TrayIconState>? StateChanged;

    /// <summary>
    /// Moves to <paramref name="state"/>. A transition to the current state is a no-op
    /// and does not raise <see cref="StateChanged"/>.
    /// </summary>
    public void TransitionTo(TrayIconState state)
    {
        if (state == Current)
        {
            return;
        }

        Current = state;
        StateChanged?.Invoke(this, state);
    }
}
