using Bishop.Flow.Tray;

namespace Bishop.Flow.Audio;

/// <summary>Plays the recording start/stop sounds. Seamed so <see cref="RecordingCues"/> is testable.</summary>
internal interface ICuePlayer : IDisposable
{
    /// <summary>Plays the "recording started" sound without blocking.</summary>
    void PlayStart();

    /// <summary>Plays the "recording stopped" sound without blocking.</summary>
    void PlayStop();
}

/// <summary>
/// Plays a sound when recording starts and another when it stops, driven by the tray state: entering
/// <see cref="TrayIconState.Recording"/> is the start, leaving it the stop. That state is only reported
/// once the microphone has actually opened, so the start sound means "speak now", and a press that
/// fails to open the mic stays silent.
/// </summary>
/// <remarks>
/// Recording is not delayed for the sound: the start sound plays alongside it. Holding capture back
/// until it finished would clip the first word of anyone who starts talking straight away. Its audible
/// part is ~0.37 s and quiet, so on a headset it never reaches the clip; on speakers the mic may pick
/// it up at the start of the clip. If that ever shows up as stray words, turn the sounds off or delay
/// capture by the audible length.
/// </remarks>
internal sealed class RecordingCues : IDisposable
{
    private readonly TrayIconStateMachine _state;
    private readonly ICuePlayer _player;
    private readonly Func<bool> _enabled;
    private bool _recording;

    /// <param name="enabled">Read on every transition, so the Settings toggle applies live.</param>
    public RecordingCues(TrayIconStateMachine state, ICuePlayer player, Func<bool> enabled)
    {
        _state = state;
        _player = player;
        _enabled = enabled;
        _recording = state.Current == TrayIconState.Recording;
        _state.StateChanged += OnStateChanged;
    }

    // Raised under the state machine's lock, on whichever thread reported (usually capture). Both
    // player calls are asynchronous, so this returns at once.
    private void OnStateChanged(object? sender, TrayIconState state)
    {
        bool recording = state == TrayIconState.Recording;
        if (recording == _recording)
        {
            return;
        }

        _recording = recording;
        if (!_enabled())
        {
            return;
        }

        if (recording)
        {
            _player.PlayStart();
        }
        else
        {
            _player.PlayStop();
        }
    }

    public void Dispose()
    {
        _state.StateChanged -= OnStateChanged;
        _player.Dispose();
    }
}
