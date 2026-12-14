using Bishop.Flow.Tray;

namespace Bishop.Flow.Tests.Tray;

public class TrayIconStateMachineTests
{
    [Fact]
    public void StartsIdle()
    {
        var machine = new TrayIconStateMachine();

        machine.Current.Should().Be(TrayIconState.Idle);
    }

    [Fact]
    public void TransitionTo_ChangesCurrentAndRaisesEvent()
    {
        var machine = new TrayIconStateMachine();
        var raised = new List<TrayIconState>();
        machine.StateChanged += (_, state) => raised.Add(state);

        machine.TransitionTo(TrayIconState.Recording);

        machine.Current.Should().Be(TrayIconState.Recording);
        raised.Should().Equal(TrayIconState.Recording);
    }

    [Fact]
    public void TransitionTo_SameState_IsNoOp()
    {
        var machine = new TrayIconStateMachine();
        var raisedCount = 0;
        machine.StateChanged += (_, _) => raisedCount++;

        machine.TransitionTo(TrayIconState.Idle);

        machine.Current.Should().Be(TrayIconState.Idle);
        raisedCount.Should().Be(0);
    }

    [Fact]
    public void TransitionTo_RaisesOnlyOnActualChange()
    {
        var machine = new TrayIconStateMachine();
        var raised = new List<TrayIconState>();
        machine.StateChanged += (_, state) => raised.Add(state);

        machine.TransitionTo(TrayIconState.Processing);
        machine.TransitionTo(TrayIconState.Processing);
        machine.TransitionTo(TrayIconState.Downloading);

        raised.Should().Equal(TrayIconState.Processing, TrayIconState.Downloading);
    }

    [Fact]
    public void TransitionTo_ConcurrentCalls_NeverDoubleFireSameState()
    {
        var machine = new TrayIconStateMachine();
        var raised = new List<TrayIconState>();
        var raisedLock = new object();
        machine.StateChanged += (_, state) =>
        {
            // Serialise the handler itself so the assertion below sees a clean
            // sequence; the race under test is inside TransitionTo, not here.
            lock (raisedLock)
            {
                raised.Add(state);
            }
        };

        var states = new[] { TrayIconState.Recording, TrayIconState.Processing };
        Parallel.For(0, 1000, i => machine.TransitionTo(states[i % states.Length]));

        // A stale read in the no-op guard would let two callers both pass through
        // for the same target state, raising it twice in a row. Under the lock,
        // every raise reflects an actual change, so no two consecutive states match.
        for (var i = 1; i < raised.Count; i++)
        {
            raised[i].Should().NotBe(raised[i - 1]);
        }
    }

    [Fact]
    public void Sources_RecordingStartedDuringTranscription_SurvivesTranscriptionGoingIdle()
    {
        var machine = new TrayIconStateMachine();
        var capture = machine.CreateSource();
        var transcription = machine.CreateSource();

        transcription.Report(TrayIconState.Processing);
        capture.Report(TrayIconState.Recording);
        transcription.Report(TrayIconState.Idle);

        machine.Current.Should().Be(TrayIconState.Recording);

        capture.Report(TrayIconState.Idle);

        machine.Current.Should().Be(TrayIconState.Idle);
    }

    [Fact]
    public void Sources_ShowHighestPriorityState()
    {
        var machine = new TrayIconStateMachine();
        var raised = new List<TrayIconState>();
        machine.StateChanged += (_, state) => raised.Add(state);
        var capture = machine.CreateSource();
        var transcription = machine.CreateSource();

        transcription.Report(TrayIconState.Downloading);
        capture.Report(TrayIconState.Recording);
        capture.Report(TrayIconState.Idle);
        transcription.Report(TrayIconState.Processing);
        transcription.Report(TrayIconState.Idle);

        raised.Should().Equal(
            TrayIconState.Downloading,
            TrayIconState.Recording,
            TrayIconState.Downloading,
            TrayIconState.Processing,
            TrayIconState.Idle);
    }

    [Fact]
    public void Sources_ReportThatDoesNotChangeShownState_DoesNotRaise()
    {
        var machine = new TrayIconStateMachine();
        var raisedCount = 0;
        var capture = machine.CreateSource();
        var transcription = machine.CreateSource();
        capture.Report(TrayIconState.Recording);
        machine.StateChanged += (_, _) => raisedCount++;

        transcription.Report(TrayIconState.Processing);
        transcription.Report(TrayIconState.Idle);

        raisedCount.Should().Be(0);
        machine.Current.Should().Be(TrayIconState.Recording);
    }
}
