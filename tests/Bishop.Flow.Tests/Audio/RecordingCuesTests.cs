using Bishop.Flow.Audio;
using Bishop.Flow.Tray;

namespace Bishop.Flow.Tests.Audio;

public class RecordingCuesTests
{
    [Fact]
    public void EnteringAndLeavingRecording_PlaysStartThenStop()
    {
        var state = new TrayIconStateMachine();
        var player = new FakeCuePlayer();
        using var cues = new RecordingCues(state, player, () => true);

        state.TransitionTo(TrayIconState.Recording);
        state.TransitionTo(TrayIconState.Processing);
        state.TransitionTo(TrayIconState.Idle);

        player.Played.Should().Equal("start", "stop");
    }

    [Fact]
    public void StatesOtherThanRecording_PlayNothing()
    {
        var state = new TrayIconStateMachine();
        var player = new FakeCuePlayer();
        using var cues = new RecordingCues(state, player, () => true);

        state.TransitionTo(TrayIconState.Downloading);
        state.TransitionTo(TrayIconState.Processing);
        state.TransitionTo(TrayIconState.Idle);

        player.Played.Should().BeEmpty();
    }

    [Fact]
    public void RecordingOverlappingTranscription_PlaysOneStartAndOneStop()
    {
        var state = new TrayIconStateMachine();
        var capture = state.CreateSource();
        var transcription = state.CreateSource();
        var player = new FakeCuePlayer();
        using var cues = new RecordingCues(state, player, () => true);

        transcription.Report(TrayIconState.Processing);
        capture.Report(TrayIconState.Recording);
        transcription.Report(TrayIconState.Idle); // shown state stays Recording: no stop sound
        capture.Report(TrayIconState.Idle);

        player.Played.Should().Equal("start", "stop");
    }

    [Fact]
    public void Disabled_PlaysNothing_AndReEnablingAppliesToTheNextRecording()
    {
        var state = new TrayIconStateMachine();
        var player = new FakeCuePlayer();
        bool enabled = false;
        using var cues = new RecordingCues(state, player, () => enabled);

        state.TransitionTo(TrayIconState.Recording);
        enabled = true; // switched on mid-recording: the stop still plays, matching what's on now
        state.TransitionTo(TrayIconState.Idle);
        state.TransitionTo(TrayIconState.Recording);

        player.Played.Should().Equal("stop", "start");
    }

    [Fact]
    public void Dispose_StopsListeningAndDisposesThePlayer()
    {
        var state = new TrayIconStateMachine();
        var player = new FakeCuePlayer();
        var cues = new RecordingCues(state, player, () => true);

        cues.Dispose();
        state.TransitionTo(TrayIconState.Recording);

        player.Played.Should().BeEmpty();
        player.Disposed.Should().BeTrue();
    }

    private sealed class FakeCuePlayer : ICuePlayer
    {
        public List<string> Played { get; } = [];

        public bool Disposed { get; private set; }

        public void PlayStart() => Played.Add("start");

        public void PlayStop() => Played.Add("stop");

        public void Dispose() => Disposed = true;
    }
}
