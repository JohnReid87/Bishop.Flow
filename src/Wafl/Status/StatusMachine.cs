namespace Wafl.Status;

/// <summary>
/// Tracks the current <see cref="AppStatus"/> and raises <see cref="StateChanged"/>
/// when it changes. Pure state — the tray icon, the recording indicator and the sounds subscribe;
/// this type has no UI dependencies so the transition logic can be exercised in isolation.
/// </summary>
/// <remarks>
/// More than one service reports status at once: capture reports Recording/Idle and the
/// transcription service reports Downloading/Processing/Idle. With a single last-writer-wins slot, a
/// new recording started while the previous clip is still transcribing would be overwritten by the
/// transcription's closing Idle, leaving the tray and the recording indicator showing idle while the user
/// is still speaking. So each service reports through its own source (<see cref="CreateSource"/>) and
/// the shown state is the highest-priority state any source holds: Recording, then Processing, then
/// Downloading, then Idle. <see cref="TransitionTo"/> drives one built-in source of its own.
/// </remarks>
internal sealed class StatusMachine : IStatusReporter
{
    private readonly object _lock = new();
    private readonly List<Source> _sources = [];
    private readonly Source _ownSource;

    public StatusMachine() => _ownSource = AddSource();

    /// <summary>The state shown right now. Starts at <see cref="AppStatus.Idle"/>.</summary>
    public AppStatus Current { get; private set; } = AppStatus.Idle;

    /// <summary>Raised with the new state whenever <see cref="Current"/> changes.</summary>
    public event EventHandler<AppStatus>? StateChanged;

    /// <summary>
    /// Creates an independent status source. Each service that reports status should get its own, so
    /// one service going Idle can't hide another's Recording or Processing.
    /// </summary>
    public IStatusReporter CreateSource()
    {
        lock (_lock)
        {
            return AddSource();
        }
    }

    /// <summary>
    /// Sets this machine's own source to <paramref name="state"/>. The shown state changes, and
    /// <see cref="StateChanged"/> fires, only when the highest-priority state across every source
    /// changes. Safe to call concurrently from the PTT worker thread and the transcription task: the
    /// update, the recompute and the raise happen atomically so transitions cannot interleave or
    /// double-fire.
    /// </summary>
    public void TransitionTo(AppStatus state) => Set(_ownSource, state);

    /// <summary>
    /// <see cref="IStatusReporter"/> entry point — relays a reported status onto
    /// <see cref="TransitionTo"/> so services can report status without naming this type.
    /// </summary>
    public void Report(AppStatus state) => TransitionTo(state);

    /// <summary>How strongly a state claims the icon: the highest held by any source is shown.</summary>
    internal static int Priority(AppStatus state) => state switch
    {
        AppStatus.Recording => 3,
        AppStatus.Processing => 2,
        AppStatus.Downloading => 1,
        _ => 0,
    };

    private Source AddSource()
    {
        var source = new Source(this);
        _sources.Add(source);
        return source;
    }

    private void Set(Source source, AppStatus state)
    {
        lock (_lock)
        {
            source.State = state;

            AppStatus shown = AppStatus.Idle;
            foreach (Source s in _sources)
            {
                if (Priority(s.State) > Priority(shown))
                {
                    shown = s.State;
                }
            }

            if (shown == Current)
            {
                return;
            }

            Current = shown;
            StateChanged?.Invoke(this, shown);
        }
    }

    private sealed class Source(StatusMachine owner) : IStatusReporter
    {
        public AppStatus State { get; set; } = AppStatus.Idle;

        public void Report(AppStatus state) => owner.Set(this, state);
    }
}
