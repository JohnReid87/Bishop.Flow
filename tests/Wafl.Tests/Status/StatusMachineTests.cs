using Wafl.Status;

namespace Wafl.Tests.Status;

public class StatusMachineTests
{
    [Fact]
    public void StartsIdle()
    {
        var machine = new StatusMachine();

        machine.Current.Should().Be(AppStatus.Idle);
    }

    [Fact]
    public void TransitionTo_ChangesCurrentAndRaisesEvent()
    {
        var machine = new StatusMachine();
        var raised = new List<AppStatus>();
        machine.StateChanged += (_, state) => raised.Add(state);

        machine.TransitionTo(AppStatus.Recording);

        machine.Current.Should().Be(AppStatus.Recording);
        raised.Should().Equal(AppStatus.Recording);
    }

    [Fact]
    public void TransitionTo_SameState_IsNoOp()
    {
        var machine = new StatusMachine();
        var raisedCount = 0;
        machine.StateChanged += (_, _) => raisedCount++;

        machine.TransitionTo(AppStatus.Idle);

        machine.Current.Should().Be(AppStatus.Idle);
        raisedCount.Should().Be(0);
    }

    [Fact]
    public void TransitionTo_RaisesOnlyOnActualChange()
    {
        var machine = new StatusMachine();
        var raised = new List<AppStatus>();
        machine.StateChanged += (_, state) => raised.Add(state);

        machine.TransitionTo(AppStatus.Processing);
        machine.TransitionTo(AppStatus.Processing);
        machine.TransitionTo(AppStatus.Downloading);

        raised.Should().Equal(AppStatus.Processing, AppStatus.Downloading);
    }

    [Fact]
    public void TransitionTo_ConcurrentCalls_NeverDoubleFireSameState()
    {
        var machine = new StatusMachine();
        var raised = new List<AppStatus>();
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

        var states = new[] { AppStatus.Recording, AppStatus.Processing };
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
        var machine = new StatusMachine();
        var capture = machine.CreateSource();
        var transcription = machine.CreateSource();

        transcription.Report(AppStatus.Processing);
        capture.Report(AppStatus.Recording);
        transcription.Report(AppStatus.Idle);

        machine.Current.Should().Be(AppStatus.Recording);

        capture.Report(AppStatus.Idle);

        machine.Current.Should().Be(AppStatus.Idle);
    }

    [Fact]
    public void Sources_ShowHighestPriorityState()
    {
        var machine = new StatusMachine();
        var raised = new List<AppStatus>();
        machine.StateChanged += (_, state) => raised.Add(state);
        var capture = machine.CreateSource();
        var transcription = machine.CreateSource();

        transcription.Report(AppStatus.Downloading);
        capture.Report(AppStatus.Recording);
        capture.Report(AppStatus.Idle);
        transcription.Report(AppStatus.Processing);
        transcription.Report(AppStatus.Idle);

        raised.Should().Equal(
            AppStatus.Downloading,
            AppStatus.Recording,
            AppStatus.Downloading,
            AppStatus.Processing,
            AppStatus.Idle);
    }

    [Fact]
    public void Sources_ReportThatDoesNotChangeShownState_DoesNotRaise()
    {
        var machine = new StatusMachine();
        var raisedCount = 0;
        var capture = machine.CreateSource();
        var transcription = machine.CreateSource();
        capture.Report(AppStatus.Recording);
        machine.StateChanged += (_, _) => raisedCount++;

        transcription.Report(AppStatus.Processing);
        transcription.Report(AppStatus.Idle);

        raisedCount.Should().Be(0);
        machine.Current.Should().Be(AppStatus.Recording);
    }
}
